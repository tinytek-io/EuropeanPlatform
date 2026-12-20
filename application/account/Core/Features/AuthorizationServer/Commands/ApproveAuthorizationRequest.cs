using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.ExecutionContext;
using SharedKernel.Telemetry;

namespace Account.Features.AuthorizationServer.Commands;

[PublicAPI]
public sealed record ApproveAuthorizationRequestCommand(string Request) : ICommand, IRequest<Result<AuthorizationDecisionResponse>>;

/// <summary>Where the browser goes next: back to the authorization endpoint, which completes or refuses the request.</summary>
[PublicAPI]
public sealed record AuthorizationDecisionResponse(string RedirectUrl);

public sealed class ApproveAuthorizationRequestHandler(
    AuthorizationRequestProtector requestProtector,
    AuthorizationGrants authorizationGrants,
    IExecutionContext executionContext,
    ITelemetryEventsCollector events
) : IRequestHandler<ApproveAuthorizationRequestCommand, Result<AuthorizationDecisionResponse>>
{
    public async Task<Result<AuthorizationDecisionResponse>> Handle(ApproveAuthorizationRequestCommand command, CancellationToken cancellationToken)
    {
        var request = requestProtector.UnprotectConsent(command.Request);
        if (request?.ClientId is null || !await authorizationGrants.CreateAsync(executionContext.UserInfo.Id!, request.ClientId, cancellationToken))
        {
            return Result<AuthorizationDecisionResponse>.BadRequest("The authorization request has expired. Start connecting the client again.");
        }

        events.CollectEvent(new AuthorizationConsentGiven());
        return new AuthorizationDecisionResponse($"{TenantUserAuthorizationServer.AuthorizePath}?{AuthorizationRequestProtector.ResumeParameter}={requestProtector.Protect(request)}");
    }
}
