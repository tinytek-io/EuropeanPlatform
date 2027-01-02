using System.Text.Json;
using Account.Database;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using SharedKernel.Domain;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.AuthorizationServer.Shared;

/// <summary>A client a user has connected, as the user's settings show it.</summary>
public sealed record ClientConnection(
    string Id,
    string ClientId,
    string ClientName,
    string[] RedirectUris,
    string[] Scopes,
    DateTimeOffset ConnectedAt,
    DateTimeOffset LastUsedAt
);

/// <summary>
///     The clients a user has connected. A connection is a user and a client with at least one valid grant. Nothing in
///     the database makes a grant unique per user and client, and two approvals arriving at the same instant can each
///     store one, so a connection is listed once however many grants it has, and disconnecting revokes all of them.
/// </summary>
/// <remarks>
///     A connection is named by the id of its oldest grant.
/// </remarks>
public sealed class ClientConnections(AccountDbContext dbContext, IOpenIddictAuthorizationManager authorizationManager, IOpenIddictTokenManager tokenManager)
{
    public async Task<ClientConnection[]> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        var grants = await ValidGrants([userId])
            .Select(grant => new
            {
                grant.Id,
                ApplicationId = grant.Application!.Id,
                grant.Application.ClientId,
                grant.Application.DisplayName,
                grant.Application.RedirectUris,
                grant.Scopes,
                grant.CreationDate,
                // A token is stored each time the client gets new ones, so the newest one tells when it was last used.
                LastTokenCreationDate = grant.Tokens.Max(token => token.CreationDate)
            }
            )
            .ToArrayAsync(cancellationToken);

        return grants
            .GroupBy(grant => grant.ApplicationId)
            .Select(connection =>
                {
                    var oldest = connection.OrderBy(grant => grant.CreationDate).First();
                    var connectedAt = ToUtc(oldest.CreationDate);
                    // A token's time is stored in whole seconds, so the first one can read as earlier than its grant.
                    var lastTokenAt = ToUtc(connection.Max(grant => grant.LastTokenCreationDate));
                    var lastUsedAt = lastTokenAt > connectedAt ? lastTokenAt : connectedAt;
                    return new ClientConnection(oldest.Id!, oldest.ClientId!, oldest.DisplayName ?? oldest.ClientId!, ReadList(oldest.RedirectUris), ReadList(oldest.Scopes), connectedAt, lastUsedAt);
                }
            )
            .OrderByDescending(connection => connection.LastUsedAt)
            .ToArray();
    }

    /// <summary>
    ///     Disconnects the client of one of the user's connections, and returns it. Null when the user has no such
    ///     connection.
    /// </summary>
    public async Task<ClientConnection?> RevokeAsync(UserId userId, string connectionId, CancellationToken cancellationToken)
    {
        var connection = (await GetAsync(userId, cancellationToken)).SingleOrDefault(connection => connection.Id == connectionId);
        if (connection is null) return null;

        var grantIds = await ValidGrants([userId]).Where(grant => grant.Application!.ClientId == connection.ClientId).Select(grant => grant.Id!).ToArrayAsync(cancellationToken);
        await RevokeGrantsAsync(grantIds, cancellationToken);
        return connection;
    }

    /// <summary>Disconnects every client of users who can no longer sign in.</summary>
    public async Task RevokeAllAsync(UserId[] userIds, CancellationToken cancellationToken)
    {
        var grantIds = await ValidGrants(userIds).Select(grant => grant.Id!).ToArrayAsync(cancellationToken);
        await RevokeGrantsAsync(grantIds, cancellationToken);
    }

    private IQueryable<OpenIddictEntityFrameworkCoreAuthorization> ValidGrants(UserId[] userIds)
    {
        var subjects = userIds.Select(userId => userId.ToString()).ToArray();
        return dbContext.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .Where(grant => subjects.Contains(grant.Subject) && grant.Status == Statuses.Valid && grant.Type == AuthorizationTypes.Permanent);
    }

    /// <summary>
    ///     The MCP endpoint and the token endpoint both refuse a token whose grant is revoked. The tokens are revoked
    ///     as well, so nothing about a disconnected client is left valid.
    /// </summary>
    private async Task RevokeGrantsAsync(string[] grantIds, CancellationToken cancellationToken)
    {
        foreach (var grantId in grantIds)
        {
            await tokenManager.RevokeByAuthorizationIdAsync(grantId, cancellationToken);

            // The MCP endpoint goes by the grant, so a grant that could not be revoked is never reported as disconnected.
            var grant = await authorizationManager.FindByIdAsync(grantId, cancellationToken);
            if (grant is not null && !await authorizationManager.TryRevokeAsync(grant, cancellationToken))
            {
                throw new InvalidOperationException($"The grant '{grantId}' could not be revoked.");
            }
        }
    }

    private static string[] ReadList(string? json)
    {
        return json is null ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
    }

    private static DateTimeOffset ToUtc(DateTime? storedDate)
    {
        return new DateTimeOffset(DateTime.SpecifyKind(storedDate ?? default, DateTimeKind.Utc));
    }
}
