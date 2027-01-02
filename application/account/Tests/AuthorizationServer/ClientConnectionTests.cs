using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Account.Features.AuthorizationServer.Shared;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel.Domain;
using SharedKernel.Tests;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.AuthorizationServer;

public sealed class ClientConnectionTests(AuthorizationServerWebApplicationFactory factory)
    : AuthorizationServerTest(factory), IClassFixture<AuthorizationServerWebApplicationFactory>
{
    private const string ConnectionsUrl = "/api/account/authorization-server/connections";
    private const string ListToolsRequest = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Fact]
    public async Task GetConnections_WhenUserHasConnectedAClient_ShouldDescribeTheConnection()
    {
        // Arrange
        await Connect("described");

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var connection = (await GetConnections(response)).Should().ContainSingle().Subject;
        connection.GetProperty("id").GetString().Should().NotBeNullOrEmpty();
        connection.GetProperty("clientName").GetString().Should().Be("Example AI Client");
        connection.GetProperty("providerName").GetString().Should().Be(AuthorizationServerWebApplicationFactory.Assistant.Name);
        connection.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        Strings(connection, "redirectHostnames").Should().BeEquivalentTo("client.example.com");
        Strings(connection, "scopes").Should().BeEquivalentTo("mcp", "offline_access");
        var connectedAt = connection.GetProperty("connectedAt").GetDateTimeOffset();
        connectedAt.Should().NotBe(default);
        connection.GetProperty("lastUsedAt").GetDateTimeOffset().Should().BeOnOrAfter(connectedAt);
    }

    [Fact]
    public async Task GetConnections_WhenUserHasConnectedNothing_ShouldReturnNoConnections()
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetConnections(response)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetConnections_WhenAClientHasTwoGrants_ShouldListItOnce()
    {
        // Arrange
        var (clientId, _) = await Connect("two-grants-listed");
        InsertSecondGrant(clientId, DatabaseSeeder.Tenant1Owner.Id);

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl);

        // Assert
        CountValidGrants(DatabaseSeeder.Tenant1Owner.Id).Should().Be(2);
        (await GetConnections(response)).Should().ContainSingle();
    }

    [Fact]
    public async Task GetConnections_WhenAnotherUserHasConnectedAClient_ShouldNotListIt()
    {
        // Arrange
        await Connect("another-users", CreateSignedInMemberClient());

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl);

        // Assert
        (await GetConnections(response)).Should().BeEmpty();
        (await GetConnections(await AuthenticatedMemberHttpClient.GetAsync(ConnectionsUrl))).Should().ContainSingle();
    }

    [Fact]
    public async Task RevokeConnection_WhenClientIsConnected_ShouldRefuseItsAccessTokenAndItsRefreshToken()
    {
        // Arrange
        var (clientId, tokens) = await Connect("revoked");
        var accessToken = tokens.GetProperty("access_token").GetString()!;
        var beforeRevoking = await PostToMcp(accessToken);
        var connectionId = await GetOnlyConnectionId(AuthenticatedOwnerHttpClient);
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AuthenticatedOwnerHttpClient.DeleteAsync($"{ConnectionsUrl}/{connectionId}");

        // Assert
        response.ShouldHaveEmptyHeaderAndLocationOnSuccess();
        beforeRevoking.StatusCode.Should().Be(HttpStatusCode.OK);
        (await PostToMcp(accessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var refresh = await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!);
        refresh.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
        (await GetConnections(await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl))).Should().BeEmpty();
        TelemetryEventsCollectorSpy.CollectedEvents.Should().ContainSingle().Which.GetType().Name.Should().Be("AuthorizationConnectionRevoked");
        TelemetryEventsCollectorSpy.AreAllEventsDispatched.Should().BeTrue();
    }

    [Fact]
    public async Task CallMcp_WhenTheGrantWasRevokedByAnotherReplica_ShouldRefuseTheAccessToken()
    {
        // Arrange
        var (_, tokens) = await Connect("revoked-elsewhere");
        var accessToken = tokens.GetProperty("access_token").GetString()!;
        var acceptedBefore = (await PostToMcp(accessToken)).StatusCode;

        // Act: another replica revokes the grant, so this one only learns of it from the database.
        Connection.ExecuteScalar<long>("UPDATE openiddict_authorizations SET status = 'revoked' WHERE subject = @subject RETURNING 1", [new { subject = DatabaseSeeder.Tenant1Owner.Id.ToString() }]);
        var response = await PostToMcp(accessToken);

        // Assert
        acceptedBefore.Should().Be(HttpStatusCode.OK);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RevokeConnection_WhenAClientHasTwoGrants_ShouldRevokeBoth()
    {
        // Arrange
        var (clientId, _) = await Connect("two-grants-revoked");
        InsertSecondGrant(clientId, DatabaseSeeder.Tenant1Owner.Id);
        var connectionId = await GetOnlyConnectionId(AuthenticatedOwnerHttpClient);

        // Act
        var response = await AuthenticatedOwnerHttpClient.DeleteAsync($"{ConnectionsUrl}/{connectionId}");

        // Assert
        response.ShouldHaveEmptyHeaderAndLocationOnSuccess();
        CountValidGrants(DatabaseSeeder.Tenant1Owner.Id).Should().Be(0);
    }

    [Fact]
    public async Task RevokeConnection_WhenConnectionBelongsToAnotherUser_ShouldReturnNotFoundAndKeepIt()
    {
        // Arrange
        var (_, tokens) = await Connect("not-yours", CreateSignedInMemberClient());
        var connectionId = await GetOnlyConnectionId(AuthenticatedMemberHttpClient);

        // Act
        var response = await AuthenticatedOwnerHttpClient.DeleteAsync($"{ConnectionsUrl}/{connectionId}");

        // Assert
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.NotFound, $"Connection with id '{connectionId}' not found.");
        (await PostToMcp(tokens.GetProperty("access_token").GetString()!)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RevokeConnection_WhenConnectionDoesNotExist_ShouldReturnNotFound()
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.DeleteAsync($"{ConnectionsUrl}/unknown");

        // Assert
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.NotFound, "Connection with id 'unknown' not found.");
    }

    [Fact]
    public async Task DeleteUser_WhenUserHasConnectedAClient_ShouldRevokeTheConnection()
    {
        // Arrange
        var (clientId, tokens) = await Connect("deleted-user", CreateSignedInMemberClient());
        var accessToken = tokens.GetProperty("access_token").GetString()!;
        var beforeDeleting = await PostToMcp(accessToken);

        // Act
        var response = await AuthenticatedOwnerHttpClient.DeleteAsync($"/api/account/users/{DatabaseSeeder.Tenant1Member.Id}");

        // Assert
        response.ShouldHaveEmptyHeaderAndLocationOnSuccess();
        beforeDeleting.StatusCode.Should().Be(HttpStatusCode.OK);
        CountValidGrants(DatabaseSeeder.Tenant1Member.Id).Should().Be(0);
        (await PostToMcp(accessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BulkDeleteUsers_WhenAUserHasConnectedAClient_ShouldRevokeTheConnection()
    {
        // Arrange
        await Connect("bulk-deleted-user", CreateSignedInMemberClient());

        // Act
        var response = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/users/bulk-delete", new { userIds = new[] { DatabaseSeeder.Tenant1Member.Id } });

        // Assert
        response.ShouldHaveEmptyHeaderAndLocationOnSuccess();
        CountValidGrants(DatabaseSeeder.Tenant1Member.Id).Should().Be(0);
    }

    [Fact]
    public async Task Prune_WhenRecordsAreStale_ShouldRemoveRevokedGrantsAndUsedTokensAndKeepTheConnection()
    {
        // Arrange
        var (clientId, tokens) = await Connect("pruned");
        (await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!)).StatusCode.Should().Be(HttpStatusCode.OK);
        var revokedGrantId = InsertSecondGrant(clientId, DatabaseSeeder.Tenant1Owner.Id, "revoked");
        var longAgo = TimeProvider.GetUtcNow().AddDays(-60).UtcDateTime;
        Connection.ExecuteScalar<long>("UPDATE openiddict_tokens SET creation_date = @longAgo WHERE status <> 'valid' RETURNING 1", [new { longAgo }]);
        Connection.ExecuteScalar<long>("UPDATE openiddict_authorizations SET creation_date = @longAgo WHERE id = @revokedGrantId RETURNING 1", [new { longAgo, revokedGrantId }]);
        var tokensBefore = Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_tokens WHERE status <> 'valid'", []);

        // Act
        await RemoveStaleRecords();

        // Assert
        tokensBefore.Should().BePositive();
        Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_tokens WHERE status <> 'valid'", []).Should().Be(0);
        CountGrants(revokedGrantId).Should().Be(0);
        (await GetConnections(await AuthenticatedOwnerHttpClient.GetAsync(ConnectionsUrl))).Should().ContainSingle();
    }

    [Fact]
    public async Task Prune_WhenAnOldGrantStillHasRecentTokens_ShouldKeepItUntilItsTokensAreStale()
    {
        // Arrange
        var (clientId, tokens) = await Connect("recently-disconnected");
        (await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!)).StatusCode.Should().Be(HttpStatusCode.OK);
        var connectionId = await GetOnlyConnectionId(AuthenticatedOwnerHttpClient);
        (await AuthenticatedOwnerHttpClient.DeleteAsync($"{ConnectionsUrl}/{connectionId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var longAgo = TimeProvider.GetUtcNow().AddDays(-60).UtcDateTime;
        Connection.ExecuteScalar<long>("UPDATE openiddict_authorizations SET creation_date = @longAgo WHERE id = @connectionId RETURNING 1", [new { longAgo, connectionId }]);

        // Act
        await RemoveStaleRecords();
        var grantsWhileTokensAreRecent = CountGrants(connectionId);
        Connection.ExecuteScalar<long>("UPDATE openiddict_tokens SET creation_date = @longAgo WHERE authorization_id = @connectionId RETURNING 1", [new { longAgo, connectionId }]);
        await RemoveStaleRecords();

        // Assert
        grantsWhileTokensAreRecent.Should().Be(1);
        CountGrants(connectionId).Should().Be(0);
        Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_tokens WHERE authorization_id = @connectionId", [new { connectionId }]).Should().Be(0);
    }

    private async Task RemoveStaleRecords()
    {
        using var scope = WebApplicationServices.CreateScope();
        await scope.ServiceProvider.GetRequiredService<StaleAuthorizationRecords>().RemoveAsync(CancellationToken.None);
    }

    private long CountGrants(string grantId)
    {
        return Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_authorizations WHERE id = @grantId", [new { grantId }]);
    }

    /// <summary>A client the user has allowed, with the tokens it holds.</summary>
    private async Task<(string ClientId, JsonElement Tokens)> Connect(string clientName, HttpClient? signedInClient = null)
    {
        var clientId = PublishClient(clientName);
        var redirect = await Authorize(AuthorizeUrl(clientId), signedInClient);
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        return (clientId, tokens);
    }

    private HttpClient CreateSignedInMemberClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = AuthenticatedMemberHttpClient.DefaultRequestHeaders.Authorization;
        return client;
    }

    private static async Task<JsonElement[]> GetConnections(HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("connections").EnumerateArray().ToArray();
    }

    private static async Task<string> GetOnlyConnectionId(HttpClient signedInClient)
    {
        return (await GetConnections(await signedInClient.GetAsync(ConnectionsUrl))).Single().GetProperty("id").GetString()!;
    }

    /// <summary>
    ///     Two approvals arriving at the same instant can each store a grant, since nothing makes one unique per user
    ///     and client.
    /// </summary>
    private string InsertSecondGrant(string clientId, UserId userId, string status = "valid")
    {
        var grantId = Guid.NewGuid().ToString();
        var applicationId = Connection.ExecuteScalar<string>("SELECT id FROM openiddict_applications WHERE client_id = @clientId", [new { clientId }]);
        Connection.Insert("openiddict_authorizations", [
                ("id", grantId),
                ("application_id", applicationId),
                ("concurrency_token", Guid.NewGuid().ToString()),
                ("creation_date", TimeProvider.GetUtcNow().UtcDateTime),
                ("properties", null),
                ("scopes", """["mcp","offline_access"]"""),
                ("status", status),
                ("subject", userId.ToString()),
                ("type", "permanent")
            ]
        );
        return grantId;
    }

    private long CountValidGrants(UserId userId)
    {
        return Connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM openiddict_authorizations WHERE subject = @subject AND status = 'valid'", [new { subject = userId.ToString() }]
        );
    }

    private Task<HttpResponseMessage> PostToMcp(string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(ListToolsRequest, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return CreateClient().SendAsync(request);
    }
}
