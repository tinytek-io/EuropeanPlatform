using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.Domain;
using SharedKernel.ExecutionContext;

namespace Account.Features.AuthorizationServer.Queries;

[PublicAPI]
public sealed record GetAuthorizationConsentQuery(string Request) : IRequest<Result<AuthorizationConsentResponse>>;

/// <summary>
///     What the consent page shows about the client that asks for access. The redirect hostname is where the client
///     receives its access, so it tells the user who is really asking, whatever the client calls itself. A client is
///     verified when it belongs to a provider known by its own published document. The account the user is in may not
///     allow the client's provider; the accounts of the user that do are listed, so the user can choose one of them.
/// </summary>
[PublicAPI]
public sealed record AuthorizationConsentResponse(
    string ClientName,
    string ProviderName,
    bool IsVerified,
    bool IsAllowed,
    TenantId[] AllowingTenantIds,
    string RedirectHostname,
    bool IsLocalRedirect,
    string[] Scopes
);

public sealed class GetAuthorizationConsentHandler(
    AuthorizationRequestProtector requestProtector,
    AuthorizationGrants authorizationGrants,
    AiClientProviderLookup providerLookup,
    IUserRepository userRepository,
    ITenantRepository tenantRepository,
    IExecutionContext executionContext
) : IRequestHandler<GetAuthorizationConsentQuery, Result<AuthorizationConsentResponse>>
{
    public async Task<Result<AuthorizationConsentResponse>> Handle(GetAuthorizationConsentQuery query, CancellationToken cancellationToken)
    {
        var request = requestProtector.UnprotectConsent(query.Request);
        var clientName = request?.ClientId is null ? null : await authorizationGrants.GetClientNameAsync(request.ClientId, cancellationToken);
        if (request is null || clientName is null || !Uri.TryCreate(request.RedirectUri, UriKind.Absolute, out var redirectUri))
        {
            return Result<AuthorizationConsentResponse>.BadRequest("The authorization request has expired. Start connecting the client again.");
        }

        var provider = await providerLookup.IdentifyAsync(request.ClientId!, cancellationToken);
        var users = await userRepository.GetUsersByEmailUnfilteredAsync(executionContext.UserInfo.Email!, cancellationToken);
        var tenants = await tenantRepository.GetByIdsAsync(users.Select(user => user.TenantId).ToArray(), cancellationToken);
        var allowingTenantIds = tenants.Where(tenant => tenant.Allows(provider)).Select(tenant => tenant.Id).OrderBy(tenantId => tenantId).ToArray();

        // A client that registered itself chose its own name. When it is a provider's client, the provider's name is
        // the one that is known to be true, so the name it chose is never shown next to "verified".
        var isSelfNamed = RegisteredClientId.TryParse(request.ClientId, out _);

        return new AuthorizationConsentResponse(
            provider.IsVerified && isSelfNamed ? provider.Name : clientName,
            provider.Name,
            provider.IsVerified,
            allowingTenantIds.Contains(executionContext.TenantId),
            allowingTenantIds,
            redirectUri.Host,
            redirectUri.IsLoopback,
            [.. AuthorizationGrants.Scopes]
        );
    }
}
