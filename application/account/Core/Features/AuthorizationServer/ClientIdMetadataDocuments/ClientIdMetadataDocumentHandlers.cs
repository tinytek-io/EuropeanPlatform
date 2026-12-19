using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Account.Features.AuthorizationServer.ClientIdMetadataDocuments;

/// <summary>
///     OpenIddict only knows clients in its store. When an authorization request names a metadata document URL as its
///     client, the document is fetched and stored as a public client just before OpenIddict looks the client up, so
///     everything after (redirect URI, PKCE, permissions, and later the token request) is OpenIddict's own validation.
///     The stored client is replaced on every authorization request that fetches the document again, so a client that
///     changes its redirect URIs is followed once the cached document expires.
/// </summary>
public sealed class RegisterClientFromMetadataDocument(ClientIdMetadataDocumentClient metadataDocumentClient, IOpenIddictApplicationManager applicationManager)
    : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<ValidateAuthorizationRequestContext>()
        .UseScopedHandler<RegisterClientFromMetadataDocument>()
        .SetOrder(OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order - 500)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        // Any other client id is left to OpenIddict, which refuses a client it does not know.
        if (!ClientIdMetadataDocumentClient.IsMetadataDocumentUrl(context.ClientId)) return;

        var document = await metadataDocumentClient.GetAsync(context.ClientId!, context.CancellationToken);
        if (document is null)
        {
            context.Reject(Errors.InvalidClient, "The client metadata document could not be retrieved or is not valid.");
            return;
        }

        var descriptor = CreateDescriptor(document, context.Options.Resources);
        var application = await applicationManager.FindByClientIdAsync(document.ClientId, context.CancellationToken);
        if (application is null)
        {
            await applicationManager.CreateAsync(descriptor, context.CancellationToken);
        }
        else
        {
            await applicationManager.UpdateAsync(application, descriptor, context.CancellationToken);
        }
    }

    private static OpenIddictApplicationDescriptor CreateDescriptor(ClientIdMetadataDocument document, IEnumerable<Uri> resources)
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
        descriptor.Permissions.UnionWith(resources.Select(resource => Permissions.Prefixes.Resource + resource.AbsoluteUri));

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
