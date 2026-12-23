using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.ExecutionContext;
using SharedKernel.Telemetry;

namespace Account.Features.AuthorizationServer.Commands;

[PublicAPI]
public sealed record RevokeClientConnectionCommand : ICommand, IRequest<Result>
{
    [JsonIgnore]
    public string Id { get; init; } = null!;
}

public sealed class RevokeClientConnectionHandler(
    ClientConnections clientConnections,
    AiClientProviderCatalog providerCatalog,
    IExecutionContext executionContext,
    ITelemetryEventsCollector events
) : IRequestHandler<RevokeClientConnectionCommand, Result>
{
    public async Task<Result> Handle(RevokeClientConnectionCommand command, CancellationToken cancellationToken)
    {
        // Another user's connection is answered like one that does not exist, so its id says nothing.
        var connection = await clientConnections.RevokeAsync(executionContext.UserInfo.Id!, command.Id, cancellationToken);
        if (connection is null) return Result.NotFound($"Connection with id '{command.Id}' not found.");

        events.CollectEvent(new AuthorizationConnectionRevoked(providerCatalog.Identify(connection.ClientId, connection.RedirectUris).Key));

        return Result.Success();
    }
}
