using OpenIddict.Abstractions;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>
///     Every refresh stores a new token and leaves the used one behind, and a disconnected client leaves its revoked
///     grant. Nothing reads them once they are no longer valid, except to notice a used refresh token being presented
///     again, which only matters while it is recent. The ones older than the retention period are removed.
/// </summary>
/// <remarks>
///     Valid grants and valid tokens are never touched.
/// </remarks>
public sealed class StaleAuthorizationRecords(IOpenIddictAuthorizationManager authorizationManager, IOpenIddictTokenManager tokenManager, TimeProvider timeProvider)
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    public async Task<(long Tokens, long Grants)> RemoveAsync(CancellationToken cancellationToken)
    {
        var createdBefore = timeProvider.GetUtcNow() - Retention;

        // Tokens first: a grant is only removed once no token refers to it.
        var tokens = await tokenManager.PruneAsync(createdBefore, cancellationToken);
        var grants = await authorizationManager.PruneAsync(createdBefore, cancellationToken);
        return (tokens, grants);
    }
}
