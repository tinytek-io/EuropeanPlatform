using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Account.Features.AuthorizationServer.ClientRegistrations;
using Account.Features.AuthorizationServer.Domain;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.AuthorizationServer;

public sealed class ClientRegistrationTests(AuthorizationServerWebApplicationFactory factory)
    : AuthorizationServerTest(factory), IClassFixture<AuthorizationServerWebApplicationFactory>
{
    private const string ConsentUrl = "/api/account/authorization-server/consent";

    [Fact]
    public async Task Metadata_WhenRequested_ShouldTellClientsWhereToRegister()
    {
        // Act
        var metadata = await CreateClient().GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server");

        // Assert
        metadata.GetProperty("registration_endpoint").GetString().Should().Be($"{PublicUrl}/oauth/register");
    }

    [Fact]
    public async Task Register_WhenClientIsPublic_ShouldReturnAClientIdAndWhatWasRegistered()
    {
        // Arrange
        var earliestIssuedAt = TimeProvider.GetUtcNow().ToUnixTimeSeconds();

        // Act
        var response = await Register(new
        {
            client_name = "  My AI Tool  ",
            redirect_uris = new[] { RedirectUri },
            token_endpoint_auth_method = "none",
            grant_types = new[] { "authorization_code", "refresh_token" },
            response_types = new[] { "code" },
            scope = "mcp",
            logo_uri = "https://client.example.com/logo.png"
        }
        );

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var client = await response.Content.ReadFromJsonAsync<JsonElement>();
        RegisteredClientId.TryParse(client.GetProperty("client_id").GetString(), out _).Should().BeTrue();
        client.GetProperty("client_id_issued_at").GetInt64().Should().BeInRange(earliestIssuedAt, TimeProvider.GetUtcNow().ToUnixTimeSeconds());
        client.GetProperty("client_name").GetString().Should().Be("My AI Tool");
        Strings(client, "redirect_uris").Should().Equal(RedirectUri);
        Strings(client, "grant_types").Should().Equal("authorization_code", "refresh_token");
        Strings(client, "response_types").Should().Equal("code");
        client.GetProperty("token_endpoint_auth_method").GetString().Should().Be("none");
        client.GetProperty("scope").GetString().Should().Be("mcp offline_access");
        client.TryGetProperty("client_secret", out _).Should().BeFalse();
        client.TryGetProperty("logo_uri", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Register_WhenClientHasNoName_ShouldNameItAfterWhereItRedirects()
    {
        // Act
        var response = await Register(new { redirect_uris = new[] { "http://127.0.0.1/callback" } });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("client_name").GetString().Should().Be("127.0.0.1");
    }

    [Theory]
    [InlineData("http://client.example.com/callback")]
    [InlineData("https://client.example.com/callback#fragment")]
    [InlineData("cursor://callback")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/callback")]
    [InlineData("")]
    public async Task Register_WhenARedirectUriIsNotAllowed_ShouldRefuseWithInvalidRedirectUri(string redirectUri)
    {
        // Act
        var response = await Register(new { client_name = "Client", redirect_uris = new[] { RedirectUri, redirectUri } });

        // Assert
        await ShouldBeRefused(response, "invalid_redirect_uri");
    }

    [Fact]
    public async Task Register_WhenThereAreNoRedirectUris_ShouldRefuseWithInvalidRedirectUri()
    {
        // Act
        var withoutAny = await Register(new { client_name = "Client" });
        var withAnEmptyList = await Register(new { client_name = "Client", redirect_uris = Array.Empty<string>() });

        // Assert
        await ShouldBeRefused(withoutAny, "invalid_redirect_uri");
        await ShouldBeRefused(withAnEmptyList, "invalid_redirect_uri");
    }

    [Fact]
    public async Task Register_WhenThereAreTooManyOrTooLongRedirectUris_ShouldRefuseWithInvalidRedirectUri()
    {
        // Arrange
        var elevenRedirectUris = Enumerable.Range(1, 11).Select(number => $"https://client.example.com/callback/{number}").ToArray();
        var tooLongRedirectUri = $"https://client.example.com/{new string('a', 2000)}";

        // Act
        var tooMany = await Register(new { client_name = "Client", redirect_uris = elevenRedirectUris });
        var tooLong = await Register(new { client_name = "Client", redirect_uris = new[] { tooLongRedirectUri } });

        // Assert
        await ShouldBeRefused(tooMany, "invalid_redirect_uri");
        await ShouldBeRefused(tooLong, "invalid_redirect_uri");
    }

    [Theory]
    [InlineData("client_secret_basic")]
    [InlineData("client_secret_post")]
    [InlineData("private_key_jwt")]
    public async Task Register_WhenClientWantsToAuthenticateWithASecretOrKey_ShouldRefuseWithInvalidClientMetadata(string authenticationMethod)
    {
        // Act
        var response = await Register(new { client_name = "Client", redirect_uris = new[] { RedirectUri }, token_endpoint_auth_method = authenticationMethod });

        // Assert
        await ShouldBeRefused(response, "invalid_client_metadata");
    }

    [Theory]
    [InlineData("client_credentials")]
    [InlineData("refresh_token")]
    [InlineData("authorization_code", "client_credentials")]
    [InlineData("authorization_code", "urn:ietf:params:oauth:grant-type:jwt-bearer")]
    public async Task Register_WhenGrantTypesAreNotOffered_ShouldRefuseWithInvalidClientMetadata(params string[] grantTypes)
    {
        // Act
        var response = await Register(new { client_name = "Client", redirect_uris = new[] { RedirectUri }, grant_types = grantTypes });

        // Assert
        await ShouldBeRefused(response, "invalid_client_metadata");
    }

    [Fact]
    public async Task Register_WhenResponseTypeScopeOrNameIsNotAccepted_ShouldRefuseWithInvalidClientMetadata()
    {
        // Act
        var implicitFlow = await Register(new { client_name = "Client", redirect_uris = new[] { RedirectUri }, response_types = new[] { "code", "token" } });
        var unknownScope = await Register(new { client_name = "Client", redirect_uris = new[] { RedirectUri }, scope = "mcp admin" });
        var longName = await Register(new { client_name = new string('n', 101), redirect_uris = new[] { RedirectUri } });

        // Assert
        await ShouldBeRefused(implicitFlow, "invalid_client_metadata");
        await ShouldBeRefused(unknownScope, "invalid_client_metadata");
        await ShouldBeRefused(longName, "invalid_client_metadata");
    }

    [Theory]
    [InlineData("not json", "application/json")]
    [InlineData("""{"redirect_uris":"https://client.example.com/callback"}""", "application/json")]
    [InlineData("null", "application/json")]
    [InlineData("""{"redirect_uris":["https://client.example.com/callback"]}""", "text/plain")]
    public async Task Register_WhenBodyIsNotClientMetadata_ShouldRefuseWithInvalidClientMetadata(string body, string contentType)
    {
        // Act
        var response = await CreateClient().PostAsync("/oauth/register", new StringContent(body, Encoding.UTF8, contentType));

        // Assert
        await ShouldBeRefused(response, "invalid_client_metadata");
    }

    [Fact]
    public async Task CodeFlow_WhenClientRegisteredItself_ShouldIssueTokensThatCallTheMcpEndpoint()
    {
        // Arrange
        var clientId = await RegisterClient();

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        var refreshed = await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!);
        var mcpResponse = await PostToMcp(tokens.GetProperty("access_token").GetString()!);

        // Assert
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        mcpResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await mcpResponse.Content.ReadAsStringAsync()).Should().Contain("who_am_i");
    }

    [Fact]
    public async Task CodeFlow_WhenRegisteredClientRedirectsToAnotherLocalPort_ShouldAcceptTheRedirect()
    {
        // Arrange
        var clientId = await RegisterClient("http://127.0.0.1/callback");
        const string redirectUri = "http://127.0.0.1:51234/callback";

        // Act
        var redirect = await Authorize(AuthorizeUrl(clientId, redirectUri));
        var tokenResponse = await ExchangeCode(clientId, redirect["code"]!, redirectUri: redirectUri);

        // Assert
        tokenResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetConsent_WhenClientRegisteredItself_ShouldSayItIsNotVerifiedAndWhereItRedirects()
    {
        // Arrange
        var clientId = await RegisterClient();
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var consent = await AuthenticatedOwnerHttpClient.GetFromJsonAsync<JsonElement>($"{ConsentUrl}?request={request}");

        // Assert
        consent.GetProperty("clientName").GetString().Should().Be("Registered AI Client");
        consent.GetProperty("providerName").GetString().Should().Be(AiClientProviderCatalog.Other.Name);
        consent.GetProperty("isVerified").GetBoolean().Should().BeFalse();
        consent.GetProperty("isAllowed").GetBoolean().Should().BeTrue();
        consent.GetProperty("redirectHostname").GetString().Should().Be("client.example.com");
    }

    [Fact]
    public async Task Authorize_WhenUserAlreadyAllowedARegisteredClient_ShouldAskAgain()
    {
        // Arrange
        var clientId = await RegisterClient();
        await Authorize(AuthorizeUrl(clientId));

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
    }

    [Fact]
    public async Task Authorize_WhenAccountDoesNotAllowOtherClients_ShouldNotLetARegisteredClientConnect()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id, AuthorizationServerWebApplicationFactory.Assistant.Key);
        var clientId = await RegisterClient();
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var consent = await AuthenticatedOwnerHttpClient.GetFromJsonAsync<JsonElement>($"{ConsentUrl}?request={request}");
        var approval = await AuthenticatedOwnerHttpClient.PostAsJsonAsync($"{ConsentUrl}/approve", new { request });

        // Assert
        consent.GetProperty("isAllowed").GetBoolean().Should().BeFalse();
        approval.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        CountOwnerGrants().Should().Be(0);
    }

    [Fact]
    public async Task Authorize_WhenRegisteredClientRedirectsOnlyToAProvidersCallback_ShouldTreatItAsThatProvider()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id, AuthorizationServerWebApplicationFactory.Assistant.Key);
        const string callback = AuthorizationServerWebApplicationFactory.AssistantCallback;
        var clientId = await RegisterClient(callback);
        var request = await GetConsentRequest(AuthorizeUrl(clientId, callback));

        // Act
        var consent = await AuthenticatedOwnerHttpClient.GetFromJsonAsync<JsonElement>($"{ConsentUrl}?request={request}");
        await Authorize(AuthorizeUrl(clientId, callback));
        var secondTime = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId, callback));

        // Assert
        consent.GetProperty("clientName").GetString().Should().Be(AuthorizationServerWebApplicationFactory.Assistant.Name);
        consent.GetProperty("providerName").GetString().Should().Be(AuthorizationServerWebApplicationFactory.Assistant.Name);
        consent.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        consent.GetProperty("isAllowed").GetBoolean().Should().BeTrue();
        secondTime.Headers.Location!.ToString().Should().StartWith(callback);
    }

    [Theory]
    [InlineData(AuthorizationServerWebApplicationFactory.AssistantCallback, RedirectUri)]
    [InlineData(AuthorizationServerWebApplicationFactory.AssistantCallback + "?next=1")]
    [InlineData(AuthorizationServerWebApplicationFactory.AssistantCallback + "/other")]
    [InlineData("https://assistant.example.com.evil.example/oauth/callback")]
    [InlineData("https://assistant.example.com:8443/oauth/callback")]
    public async Task GetConsent_WhenRegisteredClientCanRedirectAnywhereElse_ShouldNotTreatItAsTheProvider(params string[] redirectUris)
    {
        // Arrange
        var clientId = await RegisterClient(redirectUris);
        var request = await GetConsentRequest(AuthorizeUrl(clientId, redirectUris[0]));

        // Act
        var consent = await AuthenticatedOwnerHttpClient.GetFromJsonAsync<JsonElement>($"{ConsentUrl}?request={request}");

        // Assert
        consent.GetProperty("providerName").GetString().Should().Be(AiClientProviderCatalog.Other.Name);
        consent.GetProperty("isVerified").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task ExchangeCode_WhenRegistrationNoLongerExists_ShouldRefuseWithInvalidClient()
    {
        // Arrange
        var clientId = await RegisterClient();
        var redirect = await Authorize(AuthorizeUrl(clientId));
        Connection.ExecuteScalar<long>("DELETE FROM openiddict_tokens; DELETE FROM openiddict_authorizations; DELETE FROM openiddict_applications; SELECT 0", []);

        // Act
        var tokenResponse = await ExchangeCode(clientId, redirect["code"]!);
        var authorizeResponse = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        tokenResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_client");
        authorizeResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RemoveUnusedRegistrations_WhenRegistrationIsOldAndWasNeverAllowed_ShouldRemoveOnlyThatRegistration()
    {
        // Arrange
        var documentClientId = PublishClient("never-removed");
        await Authorize(AuthorizeUrl(documentClientId));
        var recentClientId = await RegisterClient();
        var oldUnusedClientId = MakeOlder(await RegisterClient(), TimeSpan.FromDays(31));
        var almostOldClientId = MakeOlder(await RegisterClient(), TimeSpan.FromDays(29));
        var oldAllowedClientId = await RegisterClient();
        await Authorize(AuthorizeUrl(oldAllowedClientId));
        oldAllowedClientId = MakeOlder(oldAllowedClientId, TimeSpan.FromDays(31));

        // Act
        using var scope = WebApplicationServices.CreateScope();
        var removed = await scope.ServiceProvider.GetRequiredService<UnusedClientRegistrations>().RemoveAsync(CancellationToken.None);

        // Assert
        removed.Should().Be(1);
        ClientExists(oldUnusedClientId).Should().BeFalse();
        ClientExists(recentClientId).Should().BeTrue();
        ClientExists(almostOldClientId).Should().BeTrue();
        ClientExists(oldAllowedClientId).Should().BeTrue();
        ClientExists(documentClientId).Should().BeTrue();
    }

    [Fact]
    public void Catalog_WhenClientIdIsNotARegisteredClient_ShouldNotRecogniseItByItsRedirectUris()
    {
        // Arrange
        var catalog = AiClientProviderCatalog.ForEnvironment(true);
        var claudeCallbacks = AiClientProviderCatalog.Claude.RedirectUris;
        claudeCallbacks.Should().HaveCount(2);

        // Act
        var registered = catalog.Identify(RegisteredClientId.NewId().Value, claudeCallbacks);
        var chatGpt = catalog.Identify(RegisteredClientId.NewId().Value, AiClientProviderCatalog.ChatGpt.RedirectUris);
        var unlistedDocument = catalog.Identify("https://unlisted.example.com/client.json", claudeCallbacks);
        var withoutRedirectUris = catalog.Identify(RegisteredClientId.NewId().Value, []);

        // Assert
        registered.Should().Be(AiClientProviderCatalog.Claude);
        chatGpt.Should().Be(AiClientProviderCatalog.ChatGpt);
        unlistedDocument.Should().Be(AiClientProviderCatalog.Other);
        withoutRedirectUris.Should().Be(AiClientProviderCatalog.Other);
    }

    /// <summary>
    ///     A registration's age is in its id, so an older registration is the same client under an earlier id.
    /// </summary>
    private string MakeOlder(string clientId, TimeSpan age)
    {
        var olderClientId = RegisteredClientId.EarliestAt(TimeProvider.GetUtcNow() - age).Value[..^8] + clientId[^8..];
        Connection.ExecuteScalar<long>("UPDATE openiddict_applications SET client_id = @olderClientId WHERE client_id = @clientId; SELECT 0", [new { olderClientId, clientId }]);
        return olderClientId;
    }

    private bool ClientExists(string clientId)
    {
        return Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_applications WHERE client_id = @clientId", [new { clientId }]) == 1;
    }

    private Task<HttpResponseMessage> PostToMcp(string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", new MediaTypeHeaderValue("application/json"))
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return CreateClient().SendAsync(request);
    }

    private static async Task ShouldBeRefused(HttpResponseMessage response, string error)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("error").GetString().Should().Be(error);
        body.GetProperty("error_description").GetString().Should().NotBeNullOrWhiteSpace();
    }
}
