using System.Collections.Immutable;
using System.Security.Claims;
using OpenIddict.Abstractions;
using SharedKernel.Domain;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>
///     What a user has allowed: one grant per user and client, stored as an OpenIddict authorization. A user belongs to
///     exactly one tenant, so a grant for the user is a grant for that tenant only. Tokens are issued under the grant,
///     so they stop working when it is revoked.
/// </summary>
public sealed class AuthorizationGrants(IOpenIddictApplicationManager applicationManager, IOpenIddictAuthorizationManager authorizationManager)
{
    public static readonly ImmutableArray<string> Scopes = [TenantUserAuthorizationServer.McpScope, OpenIddictConstants.Scopes.OfflineAccess];

    public async Task<string?> FindIdAsync(UserId userId, string clientId, CancellationToken cancellationToken)
    {
        var applicationId = await GetApplicationIdAsync(clientId, cancellationToken);
        if (applicationId is null) return null;

        // A user has a handful of grants at most, so they are read and matched here.
        await foreach (var authorization in authorizationManager.FindBySubjectAsync(userId.ToString(), cancellationToken))
        {
            if (await IsValidGrantForAsync(authorization, applicationId, cancellationToken))
            {
                return await authorizationManager.GetIdAsync(authorization, cancellationToken);
            }
        }

        return null;
    }

    public async Task<bool> IsValidAsync(string authorizationId, CancellationToken cancellationToken)
    {
        var authorization = await authorizationManager.FindByIdAsync(authorizationId, cancellationToken);
        return authorization is not null && await authorizationManager.HasStatusAsync(authorization, Statuses.Valid, cancellationToken);
    }

    /// <summary>Allowing a client the user already allowed keeps the one grant, so revoking it later revokes everything.</summary>
    public async Task<bool> CreateAsync(UserId userId, string clientId, CancellationToken cancellationToken)
    {
        var applicationId = await GetApplicationIdAsync(clientId, cancellationToken);
        if (applicationId is null) return false;
        if (await FindIdAsync(userId, clientId, cancellationToken) is not null) return true;

        await authorizationManager.CreateAsync(new ClaimsIdentity(), userId.ToString(), applicationId, AuthorizationTypes.Permanent, Scopes, cancellationToken);
        return true;
    }

    public async Task<string?> GetClientNameAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
        return application is null ? null : await applicationManager.GetDisplayNameAsync(application, cancellationToken);
    }

    private async Task<bool> IsValidGrantForAsync(object authorization, string applicationId, CancellationToken cancellationToken)
    {
        return await authorizationManager.GetApplicationIdAsync(authorization, cancellationToken) == applicationId
               && await authorizationManager.HasStatusAsync(authorization, Statuses.Valid, cancellationToken)
               && await authorizationManager.HasTypeAsync(authorization, AuthorizationTypes.Permanent, cancellationToken)
               && await authorizationManager.HasScopesAsync(authorization, Scopes, cancellationToken);
    }

    private async Task<string?> GetApplicationIdAsync(string clientId, CancellationToken cancellationToken)
    {
        var application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
        return application is null ? null : await applicationManager.GetIdAsync(application, cancellationToken);
    }
}
