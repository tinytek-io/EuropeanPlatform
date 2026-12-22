using Account.Features.AuthorizationServer.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Account.Features.AuthorizationServer.ClientIdMetadataDocuments;

/// <summary>
///     OpenIddict only knows clients in its store. When an authorization request names a metadata document URL from
///     the provider catalog as its client, the document is fetched and stored as a public client just before OpenIddict
///     looks the client up, so
///     everything after (redirect URI, PKCE, permissions, and later the token request) is OpenIddict's own validation.
///     The stored client follows the document: when a client changes its name or redirect URIs, the stored client is
///     updated on the first authorization request after the cached document expires.
///     The client is stored in a service scope of its own, so when two requests store the same new client at once,
///     the one that loses leaves nothing behind in the request's own database context.
/// </summary>
public sealed class RegisterClientFromMetadataDocument(
    ClientIdMetadataDocumentClient metadataDocumentClient,
    AiClientProviderCatalog providerCatalog,
    IServiceScopeFactory serviceScopeFactory
) : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<ValidateAuthorizationRequestContext>()
        .UseSingletonHandler<RegisterClientFromMetadataDocument>()
        .SetOrder(OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order - 500)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        // Any other client id is left to OpenIddict, which refuses a client it does not know.
        if (!ClientIdMetadataDocumentClient.IsMetadataDocumentUrl(context.ClientId)) return;

        // A document is fetched only from a provider's listed URL, never from an address the request chose.
        if (!providerCatalog.IsListed(context.ClientId!))
        {
            context.Reject(Errors.InvalidClient, "The client is not one of the AI clients that can connect.");
            return;
        }

        var document = await metadataDocumentClient.GetAsync(context.ClientId!, context.CancellationToken);
        if (document is null)
        {
            context.Reject(Errors.InvalidClient, "The client metadata document could not be retrieved or is not valid.");
            return;
        }

        await using var serviceScope = serviceScopeFactory.CreateAsyncScope();
        var applicationManager = serviceScope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var descriptor = CreateDescriptor(document);

        try
        {
            var application = await applicationManager.FindByClientIdAsync(document.ClientId, context.CancellationToken);
            if (application is null)
            {
                await applicationManager.CreateAsync(descriptor, context.CancellationToken);
            }
            else if (await HasChangedAsync(applicationManager, application, descriptor, context.CancellationToken))
            {
                await applicationManager.UpdateAsync(application, descriptor, context.CancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or OpenIddictExceptions.ValidationException or OpenIddictExceptions.ConcurrencyException)
        {
            // Another request stored the same client a moment earlier, from the same document: OpenIddict refused a
            // second client with that id, or the database did. The client lookup that follows finds the stored one.
        }
    }

    private static async Task<bool> HasChangedAsync(IOpenIddictApplicationManager applicationManager, object application, OpenIddictApplicationDescriptor descriptor, CancellationToken cancellationToken)
    {
        var displayName = await applicationManager.GetDisplayNameAsync(application, cancellationToken);
        var applicationType = await applicationManager.GetApplicationTypeAsync(application, cancellationToken);
        var redirectUris = await applicationManager.GetRedirectUrisAsync(application, cancellationToken);
        return displayName != descriptor.DisplayName
               || applicationType != descriptor.ApplicationType
               || !redirectUris.ToHashSet().SetEquals(descriptor.RedirectUris.Select(redirectUri => redirectUri.OriginalString));
    }

    private static OpenIddictApplicationDescriptor CreateDescriptor(ClientIdMetadataDocument document)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = document.ClientId,
            ClientType = ClientTypes.Public,
            // A native client may redirect to any port on the user's own machine, when its document lists the
            // address without one; every other redirect URI must match exactly.
            ApplicationType = document.RedirectUris.Any(redirectUri => redirectUri.IsLoopback) ? ApplicationTypes.Native : ApplicationTypes.Web,
            ConsentType = ConsentTypes.Explicit,
            DisplayName = document.ClientName
        };

        descriptor.RedirectUris.UnionWith(document.RedirectUris);
        descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        descriptor.Permissions.UnionWith([
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + TenantUserAuthorizationServer.McpScope
            ]
        );

        return descriptor;
    }
}

/// <summary>
///     Tells clients, in the server metadata, that a metadata document URL is accepted as a client id, and that
///     clients authenticate with nothing but PKCE: every client here is public.
/// </summary>
public sealed class AdvertiseClientIdMetadataDocumentSupport : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<HandleConfigurationRequestContext>()
        .UseSingletonHandler<AdvertiseClientIdMetadataDocumentSupport>()
        .SetOrder(OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 500)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        context.Metadata["client_id_metadata_document_supported"] = true;
        context.TokenEndpointAuthenticationMethods.Clear();
        context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);
        return ValueTask.CompletedTask;
    }
}
