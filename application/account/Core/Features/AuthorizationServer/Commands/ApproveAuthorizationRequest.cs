using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using Account.Features.Tenants.Domain;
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
    AiClientProviderCatalog providerCatalog,
    ITenantRepository tenantRepository,
    IExecutionContext executionContext,
    ITelemetryEventsCollector events
) : IRequestHandler<ApproveAuthorizationRequestCommand, Result<AuthorizationDecisionResponse>>
{
    private const string ExpiredMessage = "The authorization request has expired. Start connecting the client again.";

    public async Task<Result<AuthorizationDecisionResponse>> Handle(ApproveAuthorizationRequestCommand command, CancellationToken cancellationToken)
    {
        var request = requestProtector.UnprotectConsent(command.Request);
        if (request?.ClientId is null)
        {
            return Result<AuthorizationDecisionResponse>.BadRequest(ExpiredMessage);
        }

        var provider = providerCatalog.Identify(request.ClientId);
        var tenant = await tenantRepository.GetCurrentTenantAsync(cancellationToken);
        if (tenant?.Allows(provider) != true)
        {
            return Result<AuthorizationDecisionResponse>.Forbidden($"This account does not allow {provider.Name} to connect.");
        }

        var userId = executionContext.UserInfo.Id!;
        if (!await authorizationGrants.CreateAsync(userId, request.ClientId, cancellationToken))
        {
            return Result<AuthorizationDecisionResponse>.BadRequest(ExpiredMessage);
        }

        events.CollectEvent(new AuthorizationConsentGiven());
        var approved = requestProtector.ProtectApproved(request, userId);
        return new AuthorizationDecisionResponse($"{TenantUserAuthorizationServer.AuthorizePath}?{AuthorizationRequestProtector.ApprovedParameter}={approved}");
    }
}
