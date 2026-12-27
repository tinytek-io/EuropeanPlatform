using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.ExecutionContext;

namespace Account.Features.AuthorizationServer.Queries;

[PublicAPI]
public sealed record GetClientConnectionsQuery : IRequest<Result<ClientConnectionsResponse>>;

[PublicAPI]
public sealed record ClientConnectionsResponse(ClientConnectionInfo[] Connections);

/// <summary>
///     An AI client the signed-in user has connected to the account they are in. The redirect hostnames are where the
///     client can receive its access, so they tell the user who it really is, whatever it calls itself.
/// </summary>
[PublicAPI]
public sealed record ClientConnectionInfo(
    string Id,
    string ClientName,
    string ProviderName,
    bool IsVerified,
    string[] RedirectHostnames,
    string[] Scopes,
    DateTimeOffset ConnectedAt,
    DateTimeOffset LastUsedAt
);

public sealed class GetClientConnectionsHandler(ClientConnections clientConnections, AiClientProviderCatalog providerCatalog, IExecutionContext executionContext)
    : IRequestHandler<GetClientConnectionsQuery, Result<ClientConnectionsResponse>>
{
    public async Task<Result<ClientConnectionsResponse>> Handle(GetClientConnectionsQuery query, CancellationToken cancellationToken)
    {
        var connections = await clientConnections.GetAsync(executionContext.UserInfo.Id!, cancellationToken);

        var connectionInfos = connections.Select(connection =>
            {
                var provider = providerCatalog.Identify(connection.ClientId, connection.RedirectUris);
                var redirectHostnames = connection.RedirectUris.Select(redirectUri => new Uri(redirectUri).Host).Distinct().ToArray();
                return new ClientConnectionInfo(
                    connection.Id, provider.GetDisplayName(connection.ClientId, connection.ClientName), provider.Name, provider.IsVerified, redirectHostnames, connection.Scopes, connection.ConnectedAt, connection.LastUsedAt
                );
            }
        ).ToArray();

        return new ClientConnectionsResponse(connectionInfos);
    }
}
