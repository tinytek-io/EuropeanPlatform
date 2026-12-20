using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using SharedKernel.Cqrs;

namespace Account.Features.AuthorizationServer.Queries;

[PublicAPI]
public sealed record GetAuthorizationConsentQuery(string Request) : IRequest<Result<AuthorizationConsentResponse>>;

/// <summary>
///     What the consent page shows about the client that asks for access. The redirect hostname is where the client
///     receives its access, so it tells the user who is really asking, whatever the client calls itself.
/// </summary>
[PublicAPI]
public sealed record AuthorizationConsentResponse(string ClientName, string RedirectHostname, bool IsLocalRedirect, string[] Scopes);

public sealed class GetAuthorizationConsentHandler(AuthorizationRequestProtector requestProtector, AuthorizationGrants authorizationGrants)
    : IRequestHandler<GetAuthorizationConsentQuery, Result<AuthorizationConsentResponse>>
{
    public async Task<Result<AuthorizationConsentResponse>> Handle(GetAuthorizationConsentQuery query, CancellationToken cancellationToken)
    {
        var request = requestProtector.UnprotectConsent(query.Request);
        var clientName = request?.ClientId is null ? null : await authorizationGrants.GetClientNameAsync(request.ClientId, cancellationToken);
        if (request is null || clientName is null || !Uri.TryCreate(request.RedirectUri, UriKind.Absolute, out var redirectUri))
        {
            return Result<AuthorizationConsentResponse>.BadRequest("The authorization request has expired. Start connecting the client again.");
        }

        return new AuthorizationConsentResponse(clientName, redirectUri.Host, redirectUri.IsLoopback, [.. AuthorizationGrants.Scopes]);
    }
}
