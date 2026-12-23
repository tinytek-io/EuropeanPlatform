using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Account.Features.McpServer;
using Account.Features.Users.Domain;
using Account.Tests.AuthorizationServer;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharedKernel.Authentication;
using SharedKernel.Authentication.TokenGeneration;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.McpServer;

public sealed class McpEndpointTests(AuthorizationServerWebApplicationFactory factory)
    : AuthorizationServerTest(factory), IClassFixture<AuthorizationServerWebApplicationFactory>
{
    private const string ResourceMetadataUrl = $"{PublicUrl}/.well-known/oauth-protected-resource/mcp";
    private const string OwnerFirstName = "Olivia";
    private const string OwnerLastName = "Owner";
    private const string TenantName = "First Tenant";
    private const string ListToolsRequest = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Fact]
    public async Task ProtectedResourceMetadata_WhenRequested_ShouldNameTheResourceAndItsAuthorizationServer()
    {
        // Act
        var response = await CreateClient().GetAsync("/.well-known/oauth-protected-resource/mcp");
        var authorizationServer = await CreateClient().GetAsync("/.well-known/oauth-authorization-server");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var metadata = await response.Content.ReadFromJsonAsync<JsonElement>();
        var issuer = (await authorizationServer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("issuer").GetString();
        metadata.GetProperty("resource").GetString().Should().Be(McpResource);
        Strings(metadata, "authorization_servers").Should().BeEquivalentTo(issuer);
        Strings(metadata, "scopes_supported").Should().BeEquivalentTo("mcp");
        Strings(metadata, "bearer_methods_supported").Should().BeEquivalentTo("header");
    }

    [Fact]
    public async Task Mcp_WhenNoTokenIsSent_ShouldChallengeWithTheResourceMetadataAndScope()
    {
        // Act
        var response = await PostToMcp(null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var challenge = response.Headers.WwwAuthenticate.Single();
        challenge.Scheme.Should().Be("Bearer");
        challenge.Parameter.Should().Be($"resource_metadata=\"{ResourceMetadataUrl}\", scope=\"mcp\"");
    }

    [Fact]
    public async Task Mcp_WhenTokenIsNotAToken_ShouldChallengeWithInvalidToken()
    {
        // Act
        var response = await PostToMcp("not-a-token");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var challenge = response.Headers.WwwAuthenticate.Single().Parameter;
        challenge.Should().Contain($"resource_metadata=\"{ResourceMetadataUrl}\"");
        challenge.Should().Contain("error=\"invalid_token\"");
    }

    [Fact]
    public async Task Mcp_WhenTokenIsValid_ShouldAnswer()
    {
        // Arrange
        var accessToken = await GetAccessToken("valid-token");

        // Act
        var response = await PostToMcp(accessToken);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsStringAsync()).Should().Contain("who_am_i");
    }

    [Fact]
    public async Task Mcp_WhenTokenIsForAnotherAudience_ShouldBeRefused()
    {
        // Arrange
        var accessToken = await GetAccessToken("wrong-audience");
        var forAnotherAudience = IssueToken(accessToken, audience: $"{PublicUrl}/api");

        // Act
        var response = await PostToMcp(forAnotherAudience);

        // Assert
        (await PostToMcp(IssueToken(accessToken))).StatusCode.Should().Be(HttpStatusCode.OK);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Single().Parameter.Should().Contain("error=\"invalid_token\"");
    }

    [Fact]
    public async Task Mcp_WhenTokenHasExpired_ShouldBeRefused()
    {
        // Arrange
        var accessToken = await GetAccessToken("expired");
        var expired = IssueToken(accessToken, expires: DateTime.UtcNow.AddMinutes(-1));

        // Act
        var response = await PostToMcp(expired);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Single().Parameter.Should().Contain("error=\"invalid_token\"");
    }

    [Fact]
    public async Task Mcp_WhenTokenIsFromAnotherIssuer_ShouldBeRefused()
    {
        // Arrange
        var accessToken = await GetAccessToken("wrong-issuer");
        var fromAnotherIssuer = IssueToken(accessToken, "https://issuer.example.com/");

        // Act
        var response = await PostToMcp(fromAnotherIssuer);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Mcp_WhenTokenLacksTheScope_ShouldBeRefusedWithInsufficientScope()
    {
        // Arrange
        var accessToken = await GetAccessToken("no-scope");
        var withoutScope = IssueToken(accessToken, scope: "offline_access");

        // Act
        var response = await PostToMcp(withoutScope);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var challenge = response.Headers.WwwAuthenticate.Single().Parameter;
        challenge.Should().Contain("error=\"insufficient_scope\"");
        challenge.Should().Contain("scope=\"mcp\"");
        challenge.Should().Contain($"resource_metadata=\"{ResourceMetadataUrl}\"");
    }

    [Fact]
    public async Task Mcp_WhenTokenIsARegularApplicationToken_ShouldBeRefused()
    {
        // Arrange
        var applicationToken = AuthenticatedOwnerHttpClient.DefaultRequestHeaders.Authorization!.Parameter;

        // Act
        var response = await PostToMcp(applicationToken);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Mcp_WhenTheGrantIsRevoked_ShouldRefuseTheTokenAtOnce()
    {
        // Arrange
        var accessToken = await GetAccessToken("revoked");
        var beforeRevoking = await PostToMcp(accessToken);
        var authorizationId = ReadJwtPayload(accessToken).GetProperty("oi_au_id").GetString()!;
        using (var scope = WebApplicationServices.CreateScope())
        {
            var authorizationManager = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
            await authorizationManager.TryRevokeAsync((await authorizationManager.FindByIdAsync(authorizationId))!);
        }

        // Act
        var response = await PostToMcp(accessToken);

        // Assert
        beforeRevoking.StatusCode.Should().Be(HttpStatusCode.OK);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task Mcp_WhenMethodIsNotPost_ShouldAnswerMethodNotAllowed(string method)
    {
        // Act
        var response = await CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), "/mcp"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.Should().BeEquivalentTo("POST");
    }

    [Fact]
    public async Task WhoAmI_WhenCalledByAConnectedClient_ShouldReturnTheUserAndTenantOfTheToken()
    {
        // Arrange
        NameTheOwnerAndTenant();
        var accessToken = await GetAccessToken("who-am-i");
        await using var mcpClient = await ConnectAsync(accessToken);

        // Act
        var tools = await mcpClient.ListToolsAsync();
        var result = await mcpClient.CallToolAsync("who_am_i");

        // Assert
        tools.Select(tool => tool.Name).Should().BeEquivalentTo("who_am_i");
        result.IsError.Should().NotBe(true);
        var whoAmI = JsonSerializer.Deserialize<JsonElement>(result.StructuredContent!.Value.GetRawText());
        whoAmI.GetProperty("firstName").GetString().Should().Be(OwnerFirstName);
        whoAmI.GetProperty("lastName").GetString().Should().Be(OwnerLastName);
        whoAmI.GetProperty("role").GetString().Should().Be(nameof(UserRole.Owner));
        whoAmI.GetProperty("tenantName").GetString().Should().Be(TenantName);
    }

    [Fact]
    public async Task ListTools_WhenAValueIsNullable_ShouldPublishOneTypePerSchema()
    {
        // Arrange
        var accessToken = await GetAccessToken("list-tools");
        await using var mcpClient = await ConnectAsync(accessToken);

        // Act
        var tools = await mcpClient.ListToolsAsync();

        // Assert
        var whoAmI = tools.Single(tool => tool.Name == "who_am_i").ProtocolTool;
        whoAmI.InputSchema.GetRawText().Should().NotContain("\"type\":[");
        whoAmI.OutputSchema!.Value.GetRawText().Should().NotContain("\"type\":[");
        var firstName = whoAmI.OutputSchema!.Value.GetProperty("properties").GetProperty("firstName");
        firstName.GetProperty("anyOf").EnumerateArray().Select(branch => branch.GetProperty("type").GetString()).Should().BeEquivalentTo("string", "null");
    }

    [Fact]
    public void WithOneTypePerSchema_WhenASchemaListsTypes_ShouldSplitThemAndKeepDataAndEverythingElse()
    {
        // Arrange
        var schema = JsonSerializer.Deserialize<JsonElement>(
            """{"type":"object","properties":{"note":{"description":"A note.","type":["string","null"]},"count":{"type":"integer"},"tags":{"type":"array","items":{"type":["integer","null"]}},"choice":{"type":["string","null"],"anyOf":[{"const":"a"}]},"anyOf":{"type":["boolean","null"]},"shape":{"type":"object","const":{"type":["a","b"]},"default":{"type":["a","b"]},"enum":[{"type":["a","b"]}],"examples":[{"type":["a","b"]}]}},"$defs":{"name":{"type":["string","null"]}},"required":["count"]}"""
        );

        // Act
        var portable = McpToolSchemas.WithOneTypePerSchema(schema);

        // Assert
        portable.GetRawText().Should().Be(
            """{"type":"object","properties":{"note":{"description":"A note.","anyOf":[{"type":"string"},{"type":"null"}]},"count":{"type":"integer"},"tags":{"type":"array","items":{"anyOf":[{"type":"integer"},{"type":"null"}]}},"choice":{"type":["string","null"],"anyOf":[{"const":"a"}]},"anyOf":{"anyOf":[{"type":"boolean"},{"type":"null"}]},"shape":{"type":"object","const":{"type":["a","b"]},"default":{"type":["a","b"]},"enum":[{"type":["a","b"]}],"examples":[{"type":["a","b"]}]}},"$defs":{"name":{"anyOf":[{"type":"string"},{"type":"null"}]}},"required":["count"]}"""
        );
    }

    [Fact]
    public async Task WhoAmI_WhenTheUserConnectedTheClientInAnotherTenant_ShouldActInThatTenantOnly()
    {
        // Arrange
        NameTheOwnerAndTenant();
        var (tenant2Id, user2Id) = InsertSecondTenantForOwner();
        var secondTenantUserInfo = new UserInfo
        {
            IsAuthenticated = true, Id = user2Id, TenantId = tenant2Id, SessionId = SessionId.NewId(), Role = nameof(UserRole.Owner), Email = DatabaseSeeder.Tenant1Owner.Email, Locale = "en-US"
        };
        var signedInToSecondTenant = CreateClient();
        signedInToSecondTenant.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessTokenGenerator.Generate(secondTenantUserInfo));
        var accessToken = await GetAccessToken("second-tenant", signedInToSecondTenant);
        await using var mcpClient = await ConnectAsync(accessToken);

        // Act
        var result = await mcpClient.CallToolAsync("who_am_i");

        // Assert
        var tenant2Name = Connection.ExecuteScalar<string>("SELECT name FROM tenants WHERE id = @id", [new { id = tenant2Id.Value }]);
        var whoAmI = JsonSerializer.Deserialize<JsonElement>(result.StructuredContent!.Value.GetRawText());
        whoAmI.GetProperty("tenantName").GetString().Should().Be(tenant2Name);
        whoAmI.GetProperty("tenantName").GetString().Should().NotBe(TenantName);
        whoAmI.GetProperty("firstName").GetString().Should().NotBe(OwnerFirstName);
    }

    [Fact]
    public async Task Connect_WhenClientKnowsOnlyTheEndpointUrl_ShouldDiscoverTheAuthorizationServerAndCallTheTool()
    {
        // Arrange: the SDK's own client, given the endpoint and its client metadata document and nothing else. It
        // reads the challenge, the resource metadata and the authorization server metadata, and runs the code flow;
        // the user's browser is played here by a signed-in request that allows the client.
        NameTheOwnerAndTenant();
        var clientId = PublishClient("discovering-client");
        var transportOptions = new HttpClientTransportOptions
        {
            Endpoint = new Uri(McpResource),
            TransportMode = HttpTransportMode.StreamableHttp,
            OAuth = new ClientOAuthOptions
            {
                ClientMetadataDocumentUri = new Uri(clientId),
                RedirectUri = new Uri(RedirectUri),
                AuthorizationCallbackHandler = async (context, _) =>
                {
                    var redirect = await Authorize(context.AuthorizationUri.PathAndQuery);
                    return new AuthorizationResult { Code = redirect["code"], State = redirect["state"], Iss = redirect["iss"] };
                }
            }
        };

        // Act
        await using var mcpClient = await McpClient.CreateAsync(new HttpClientTransport(transportOptions, CreateClient()));
        var result = await mcpClient.CallToolAsync("who_am_i");

        // Assert
        result.IsError.Should().NotBe(true);
        result.StructuredContent!.Value.GetRawText().Should().Contain(TenantName);
    }

    [Fact]
    public void RefuseIdentityParameters_WhenAToolTakesTheTenantOrUserAsAnArgument_ShouldThrow()
    {
        // Arrange
        var takesTenant = McpServerTool.Create((string tenantId) => tenantId, new McpServerToolCreateOptions { Name = "takes_tenant" });
        var takesUser = McpServerTool.Create((string userId) => userId, new McpServerToolCreateOptions { Name = "takes_user" });
        var takesNeither = McpServerTool.Create((string query) => query, new McpServerToolCreateOptions { Name = "takes_neither" });

        // Act
        var refuseTenant = () => McpToolParameters.RefuseIdentityParameters([takesTenant]);
        var refuseUser = () => McpToolParameters.RefuseIdentityParameters([takesUser]);
        var acceptNeither = () => McpToolParameters.RefuseIdentityParameters([takesNeither]);

        // Assert
        refuseTenant.Should().Throw<InvalidOperationException>().WithMessage("*takes_tenant*tenantId*");
        refuseUser.Should().Throw<InvalidOperationException>().WithMessage("*takes_user*userId*");
        acceptNeither.Should().NotThrow();
    }

    // The seeded owner and tenant have no names.
    private void NameTheOwnerAndTenant()
    {
        Connection.Update("users", "id", DatabaseSeeder.Tenant1Owner.Id.ToString(), [("first_name", OwnerFirstName), ("last_name", OwnerLastName)]);
        Connection.Update("tenants", "id", DatabaseSeeder.Tenant1.Id.Value, [("name", TenantName)]);
    }

    private Task<HttpResponseMessage> PostToMcp(string? accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(ListToolsRequest, new MediaTypeHeaderValue("application/json")) };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return CreateClient().SendAsync(request);
    }

    private Task<McpClient> ConnectAsync(string accessToken)
    {
        var httpClient = CreateClient();
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var transportOptions = new HttpClientTransportOptions { Endpoint = new Uri(McpResource), TransportMode = HttpTransportMode.StreamableHttp };
        return McpClient.CreateAsync(new HttpClientTransport(transportOptions, httpClient));
    }

    // A token signed with the authorization server's own key, carrying what a real token carries except for what
    // the test changes: the only way to get a token the server itself would never issue.
    private string IssueToken(string accessToken, string? issuer = null, string? audience = null, string? scope = null, DateTime? expires = null)
    {
        var claims = ReadJwtPayload(accessToken);
        var signingCredentials = WebApplicationServices.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue.SigningCredentials[0];
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(5);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                TokenType = "at+jwt",
                Issuer = issuer ?? claims.GetProperty("iss").GetString(),
                Audience = audience ?? claims.GetProperty("aud").GetString(),
                NotBefore = expiresAt.AddMinutes(-10),
                IssuedAt = expiresAt.AddMinutes(-10),
                Expires = expiresAt,
                SigningCredentials = signingCredentials,
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = claims.GetProperty("sub").GetString()!,
                    ["tenant_id"] = claims.GetProperty("tenant_id").GetString()!,
                    ["role"] = claims.GetProperty("role").GetString()!,
                    ["oi_au_id"] = claims.GetProperty("oi_au_id").GetString()!,
                    ["scope"] = scope ?? claims.GetProperty("scope").GetString()!
                }
            }
        );
    }
}
