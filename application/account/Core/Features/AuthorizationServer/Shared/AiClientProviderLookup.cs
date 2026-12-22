using Account.Features.AuthorizationServer.Domain;
using OpenIddict.Abstractions;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>
///     The provider of a stored client, worked out from the client each time: by its metadata document URL, or by the
///     redirect URIs it registered with. Nothing about the provider is stored with the client, so a change to the
///     catalog applies to every client at once.
/// </summary>
public sealed class AiClientProviderLookup(IOpenIddictApplicationManager applicationManager, AiClientProviderCatalog providerCatalog)
{
    public async Task<AiClientProvider> IdentifyAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
        var redirectUris = application is null ? [] : await applicationManager.GetRedirectUrisAsync(application, cancellationToken);
        return providerCatalog.Identify(clientId, redirectUris);
    }
}
