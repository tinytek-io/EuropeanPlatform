using Account.Features.AuthorizationServer.Commands;
using Account.Features.AuthorizationServer.Queries;
using SharedKernel.ApiResults;
using SharedKernel.Endpoints;
using SharedKernel.OpenApi;

namespace Account.Api.Endpoints;

public sealed class AuthorizationServerEndpoints : IEndpoints
{
    private const string RoutesPrefix = "/api/account/authorization-server";

    public void MapEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(RoutesPrefix).WithTags("AuthorizationServer").WithGroupName(OpenApiDocumentNames.Account).RequireAuthorization().ProducesValidationProblem();

        group.MapGet("/providers", async Task<ApiResult<AiClientProvidersResponse>> (IMediator mediator)
            => await mediator.Send(new GetAiClientProvidersQuery())
        ).Produces<AiClientProvidersResponse>();

        group.MapPut("/providers", async Task<ApiResult> (UpdateAllowedAiClientProvidersCommand command, IMediator mediator)
            => await mediator.Send(command)
        );

        group.MapGet("/connections", async Task<ApiResult<ClientConnectionsResponse>> (IMediator mediator)
            => await mediator.Send(new GetClientConnectionsQuery())
        ).Produces<ClientConnectionsResponse>();

        group.MapDelete("/connections/{id}", async Task<ApiResult> (string id, IMediator mediator)
            => await mediator.Send(new RevokeClientConnectionCommand { Id = id })
        );

        group.MapGet("/consent", async Task<ApiResult<AuthorizationConsentResponse>> ([AsParameters] GetAuthorizationConsentQuery query, IMediator mediator)
            => await mediator.Send(query)
        ).Produces<AuthorizationConsentResponse>();

        group.MapPost("/consent/approve", async Task<ApiResult<AuthorizationDecisionResponse>> (ApproveAuthorizationRequestCommand command, IMediator mediator)
            => await mediator.Send(command)
        ).Produces<AuthorizationDecisionResponse>();

        group.MapPost("/consent/decline", async Task<ApiResult<AuthorizationDecisionResponse>> (DeclineAuthorizationRequestCommand command, IMediator mediator)
            => await mediator.Send(command)
        ).Produces<AuthorizationDecisionResponse>();
    }
}
