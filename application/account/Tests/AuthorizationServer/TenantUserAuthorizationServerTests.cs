using System.Collections.Specialized;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Account.Database;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.AuthorizationServer;

public sealed class TenantUserAuthorizationServerTests(AuthorizationServerWebApplicationFactory factory)
    : EndpointBaseTest<AccountDbContext>(factory), IClassFixture<AuthorizationServerWebApplicationFactory>
{
    private const string PublicUrl = "https://localhost";
    private const string McpResource = $"{PublicUrl}/mcp";
    private const string RedirectUri = "https://client.example.com/callback";
    private const string CodeVerifier = "a-code-verifier-that-is-long-enough-to-be-accepted-0123456789";

    [Fact]
    public async Task Metadata_WhenRequested_ShouldDescribeTheServerTheWayMcpClientsExpect()
    {
        // Act
        var response = await CreateClient().GetAsync("/.well-known/oauth-authorization-server");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var metadata = await response.Content.ReadFromJsonAsync<JsonElement>();
        metadata.GetProperty("issuer").GetString()!.TrimEnd('/').Should().Be(PublicUrl);
        metadata.GetProperty("authorization_endpoint").GetString().Should().Be($"{PublicUrl}/oauth/authorize");
        metadata.GetProperty("token_endpoint").GetString().Should().Be($"{PublicUrl}/oauth/token");
        Strings(metadata, "code_challenge_methods_supported").Should().BeEquivalentTo("S256");
        Strings(metadata, "grant_types_supported").Should().BeEquivalentTo("authorization_code", "refresh_token");
        Strings(metadata, "token_endpoint_auth_methods_supported").Should().BeEquivalentTo("none");
        Strings(metadata, "scopes_supported").Should().Contain("mcp");
        metadata.GetProperty("client_id_metadata_document_supported").GetBoolean().Should().BeTrue();
        metadata.GetProperty("authorization_response_iss_parameter_supported").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Authorize_WhenNotSignedIn_ShouldSendTheBrowserToTheSignInWithTheRequest()
    {
        // Arrange
        var clientId = PublishClient("not-signed-in");
        var authorizeUrl = AuthorizeUrl(clientId);

        // Act
        var response = await CreateClient().GetAsync(authorizeUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith("/login?returnPath=");
        Uri.UnescapeDataString(location["/login?returnPath=".Length..]).Should().Be(authorizeUrl);
    }

    [Fact]
    public async Task Authorize_WhenNotSignedIn_ShouldNotFetchTheClientMetadataDocument()
    {
        // Arrange
        var authorizeUrl = AuthorizeUrl("https://client.example.com/never-published.json");

        // Act
        var response = await CreateClient().GetAsync(authorizeUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/login?returnPath=");
    }

    [Fact]
    public async Task CodeFlow_WhenClientDoesNotAskForOfflineAccess_ShouldStillIssueARefreshToken()
    {
        // Arrange
        var clientId = PublishClient("no-offline-access");

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId, scope: "mcp"));
        var response = await ExchangeCode(clientId, redirect["code"]!);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        tokens.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CodeFlow_WhenClientIsAMetadataDocument_ShouldIssueTokensForTheUserTenantAndMcpEndpoint()
    {
        // Arrange
        var clientId = PublishClient("code-flow");

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var response = await ExchangeCode(clientId, redirect["code"]!);

        // Assert
        redirect["iss"]!.TrimEnd('/').Should().Be(PublicUrl);
        redirect["state"].Should().Be("state-1");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        tokens.GetProperty("token_type").GetString().Should().Be("Bearer");
        tokens.GetProperty("expires_in").GetInt32().Should().BeInRange(1, 300);
        tokens.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();
        var accessToken = ReadJwtPayload(tokens.GetProperty("access_token").GetString()!);
        accessToken.GetProperty("sub").GetString().Should().Be(DatabaseSeeder.Tenant1Owner.Id.ToString());
        accessToken.GetProperty("tenant_id").GetString().Should().Be(DatabaseSeeder.Tenant1.Id.ToString());
        accessToken.GetProperty("role").GetString().Should().Be("Owner");
        accessToken.GetProperty("aud").GetString().Should().Be(McpResource);
        accessToken.GetProperty("iss").GetString()!.TrimEnd('/').Should().Be(PublicUrl);
        accessToken.GetProperty("client_id").GetString().Should().Be(clientId);
    }

    [Fact]
    public async Task Authorize_WhenClientChangesItsRedirectUris_ShouldFollowTheDocument()
    {
        // Arrange
        var clientId = PublishClient("changing");
        await Authorize(AuthorizeUrl(clientId));
        WebApplicationServices.GetRequiredService<IMemoryCache>().Remove($"client-id-metadata-document:{clientId}");
        PublishClient("changing", "https://client.example.com/new-callback");

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId, "https://client.example.com/new-callback"));
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        redirect["code"].Should().NotBeNullOrEmpty();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CodeFlow_WhenNativeClientRedirectsToAnotherLocalPort_ShouldAcceptTheRedirect()
    {
        // Arrange
        var clientId = PublishClient("native", "http://127.0.0.1/callback");

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId, "http://127.0.0.1:53124/callback"));
        var response = await ExchangeCode(clientId, redirect["code"]!, redirectUri: "http://127.0.0.1:53124/callback");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Authorize_WhenRedirectUriIsNotInTheDocument_ShouldRefuseWithoutRedirecting()
    {
        // Arrange
        var clientId = PublishClient("other-redirect");

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId, "https://attacker.example.com/callback"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_request");
    }

    [Fact]
    public async Task Authorize_WhenDocumentClaimsAnotherClientId_ShouldRefuseTheClient()
    {
        // Arrange
        var clientId = "https://client.example.com/impersonator.json";
        WebApplicationServices.GetRequiredService<PublishedClientMetadataDocuments>()[clientId] = Document("https://client.example.com/the-real-client.json", [RedirectUri]);

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_client");
    }

    [Fact]
    public async Task Authorize_WhenDocumentCannotBeFetched_ShouldRefuseTheClient()
    {
        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl("https://client.example.com/missing.json"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_client");
    }

    [Fact]
    public async Task Authorize_WhenClientIdIsNotAMetadataDocumentUrl_ShouldRefuseTheClient()
    {
        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl("some-unregistered-client"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_request");
    }

    [Fact]
    public async Task Authorize_WhenResourceIsNotTheMcpEndpoint_ShouldRefuseWithInvalidTarget()
    {
        // Arrange
        var clientId = PublishClient("wrong-resource");

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId, resource: "https://localhost/api"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_target");
    }

    [Fact]
    public async Task Authorize_WhenCodeChallengeIsMissing_ShouldRefuseTheRequest()
    {
        // Arrange
        var clientId = PublishClient("no-pkce");

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId, codeChallenge: null));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("code_challenge");
    }

    [Fact]
    public async Task ExchangeCode_WhenCodeVerifierIsWrong_ShouldRefuseTheExchange()
    {
        // Arrange
        var clientId = PublishClient("wrong-verifier");
        var redirect = await Authorize(AuthorizeUrl(clientId));

        // Act
        var response = await ExchangeCode(clientId, redirect["code"]!, "another-code-verifier-that-is-long-enough-to-be-accepted-0123456");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_WhenCodeVerifierIsMissing_ShouldRefuseTheExchange()
    {
        // Arrange
        var clientId = PublishClient("missing-verifier");
        var redirect = await Authorize(AuthorizeUrl(clientId));

        // Act
        var response = await ExchangeCode(clientId, redirect["code"]!, null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_request");
    }

    [Fact]
    public async Task Refresh_WhenRefreshTokenIsUsed_ShouldRotateItAndRefuseTheOldOne()
    {
        // Arrange
        var clientId = PublishClient("refresh");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        var refreshToken = tokens.GetProperty("refresh_token").GetString()!;

        // Act
        var refreshed = await Refresh(clientId, refreshToken);
        var reused = await Refresh(clientId, refreshToken);

        // Assert
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedTokens = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        refreshedTokens.GetProperty("refresh_token").GetString().Should().NotBe(refreshToken);
        ReadJwtPayload(refreshedTokens.GetProperty("access_token").GetString()!).GetProperty("aud").GetString().Should().Be(McpResource);
        reused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await reused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Refresh_WhenUserRoleHasChanged_ShouldIssueAnAccessTokenWithTheNewRole()
    {
        // Arrange
        var clientId = PublishClient("role-change");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        Connection.Update("users", "id", DatabaseSeeder.Tenant1Owner.Id.ToString(), [("role", "Member")]);

        // Act
        var response = await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedTokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        ReadJwtPayload(refreshedTokens.GetProperty("access_token").GetString()!).GetProperty("role").GetString().Should().Be("Member");
    }

    [Fact]
    public async Task Refresh_WhenUserIsDeleted_ShouldRefuseNewTokens()
    {
        // Arrange
        var clientId = PublishClient("deleted-user");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        Connection.Update("users", "id", DatabaseSeeder.Tenant1Owner.Id.ToString(), [("deleted_at", TimeProvider.GetUtcNow())]);

        // Act
        var response = await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task RegularApi_WhenCalledWithAnMcpAccessToken_ShouldRejectIt()
    {
        // Arrange
        var clientId = PublishClient("regular-api");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());

        // Act
        var response = await client.GetAsync("/api/account/users/me");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private string PublishClient(string name, params string[] redirectUris)
    {
        var clientId = $"https://client.example.com/{name}.json";
        WebApplicationServices.GetRequiredService<PublishedClientMetadataDocuments>()[clientId] = Document(clientId, redirectUris.Length == 0 ? [RedirectUri] : redirectUris);
        return clientId;
    }

    private static string Document(string clientId, string[] redirectUris)
    {
        return JsonSerializer.Serialize(new { client_id = clientId, client_name = "Example AI Client", redirect_uris = redirectUris, token_endpoint_auth_method = "none" });
    }

    private static string AuthorizeUrl(string clientId, string redirectUri = RedirectUri, string? resource = McpResource, string? codeChallenge = "", string scope = "mcp offline_access")
    {
        var challenge = codeChallenge == "" ? Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(CodeVerifier))) : codeChallenge;
        var url = $"/oauth/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                  $"&scope={Uri.EscapeDataString(scope)}&state=state-1";
        if (challenge is not null) url += $"&code_challenge={challenge}&code_challenge_method=S256";
        if (resource is not null) url += $"&resource={Uri.EscapeDataString(resource)}";
        return url;
    }

    private async Task<NameValueCollection> Authorize(string authorizeUrl)
    {
        var response = await CreateSignedInClient().GetAsync(authorizeUrl);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        var query = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        query["error"].Should().BeNull(query["error_description"]);
        return query;
    }

    private Task<HttpResponseMessage> ExchangeCode(string clientId, string code, string? codeVerifier = CodeVerifier, string redirectUri = RedirectUri)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["redirect_uri"] = redirectUri, ["resource"] = McpResource
        };
        if (codeVerifier is not null) form["code_verifier"] = codeVerifier;
        return CreateClient().PostAsync("/oauth/token", new FormUrlEncodedContent(form));
    }

    private Task<HttpResponseMessage> Refresh(string clientId, string refreshToken)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = refreshToken, ["resource"] = McpResource
        };
        return CreateClient().PostAsync("/oauth/token", new FormUrlEncodedContent(form));
    }

    private HttpClient CreateClient()
    {
        return CreateHttpClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(PublicUrl), AllowAutoRedirect = false, HandleCookies = false });
    }

    private HttpClient CreateSignedInClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = AuthenticatedOwnerHttpClient.DefaultRequestHeaders.Authorization;
        return client;
    }

    private static string[] Strings(JsonElement element, string propertyName)
    {
        return element.GetProperty(propertyName).EnumerateArray().Select(value => value.GetString()!).ToArray();
    }

    private static JsonElement ReadJwtPayload(string jwt)
    {
        return JsonSerializer.Deserialize<JsonElement>(Base64UrlEncoder.DecodeBytes(jwt.Split('.')[1]));
    }
}
