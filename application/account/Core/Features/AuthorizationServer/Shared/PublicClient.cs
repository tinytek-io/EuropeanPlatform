using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>
///     Every client is stored the same way, whether it came from a metadata document or registered itself: public,
///     limited to the authorization code flow with PKCE and refresh tokens, and to the MCP scope.
/// </summary>
public static class PublicClient
{
    /// <summary>A redirect URI is HTTPS, or HTTP on the user's own machine, without a fragment; anything else is not one.</summary>
    public static Uri? ParseRedirectUri(string? redirectUri)
    {
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri) || uri.Fragment.Length > 0) return null;
        if (uri.Scheme == Uri.UriSchemeHttps) return uri;
        return uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback ? uri : null;
    }

    public static OpenIddictApplicationDescriptor CreateDescriptor(string clientId, string clientName, IReadOnlyCollection<Uri> redirectUris)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientType = ClientTypes.Public,
            // A native client may redirect to any port on the user's own machine, when it lists the address without
            // one; every other redirect URI must match exactly.
            ApplicationType = redirectUris.Any(redirectUri => redirectUri.IsLoopback) ? ApplicationTypes.Native : ApplicationTypes.Web,
            ConsentType = ConsentTypes.Explicit,
            DisplayName = clientName
        };

        descriptor.RedirectUris.UnionWith(redirectUris);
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
