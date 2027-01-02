using Account.Database;
using Account.Features.AuthorizationServer.Domain;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;

namespace Account.Features.AuthorizationServer.ClientRegistrations;

/// <summary>
///     Registration is open to anyone, so registrations nobody ever allowed pile up. One that is older than the
///     retention period and has no grant, valid or revoked, is removed; its client registers again if it comes back. A
///     registration's age is in its id.
/// </summary>
/// <remarks>
///     Clients from metadata documents are never removed here.
/// </remarks>
public sealed class UnusedClientRegistrations(AccountDbContext dbContext, TimeProvider timeProvider)
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public async Task<int> RemoveAsync(CancellationToken cancellationToken)
    {
        var earliestKept = RegisteredClientId.EarliestAt(timeProvider.GetUtcNow() - Retention).Value;
        return await dbContext.Set<OpenIddictEntityFrameworkCoreApplication>()
            .Where(application => application.ClientId!.StartsWith("client_") && string.Compare(application.ClientId, earliestKept) < 0)
            .Where(application => !application.Authorizations.Any())
            .ExecuteDeleteAsync(cancellationToken);
    }
}
