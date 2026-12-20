using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.Telemetry;

namespace Account.Features.AuthorizationServer.Commands;

[PublicAPI]
public sealed record DeclineAuthorizationRequestCommand(string Request) : ICommand, IRequest<Result<AuthorizationDecisionResponse>>;

public sealed class DeclineAuthorizationRequestHandler(AuthorizationRequestProtector requestProtector, ITelemetryEventsCollector events)
    : IRequestHandler<DeclineAuthorizationRequestCommand, Result<AuthorizationDecisionResponse>>
{
    public Task<Result<AuthorizationDecisionResponse>> Handle(DeclineAuthorizationRequestCommand command, CancellationToken cancellationToken)
    {
        var request = requestProtector.UnprotectConsent(command.Request);
        if (request is null)
        {
            return Task.FromResult(Result<AuthorizationDecisionResponse>.BadRequest("The authorization request has expired. Start connecting the client again."));
        }

        events.CollectEvent(new AuthorizationConsentDeclined());
        var redirectUrl = $"{TenantUserAuthorizationServer.AuthorizePath}?{AuthorizationRequestProtector.DeclinedParameter}={requestProtector.ProtectDeclined(request)}";
        return Task.FromResult<Result<AuthorizationDecisionResponse>>(new AuthorizationDecisionResponse(redirectUrl));
    }
}
