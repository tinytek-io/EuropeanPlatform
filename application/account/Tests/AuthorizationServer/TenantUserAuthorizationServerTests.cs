using System.Collections.Specialized;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Account.Database;
using Account.Features.Subscriptions.Domain;
using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SharedKernel.Authentication;
using SharedKernel.Authentication.TokenGeneration;
using SharedKernel.Domain;
using SharedKernel.OpenIdConnect;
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
        var returnPath = Uri.UnescapeDataString(location["/login?returnPath=".Length..]);
        returnPath.Should().StartWith("/oauth/authorize?resume=");
        ReturnPathHelper.IsValidRelativePath(returnPath).Should().BeTrue();
    }

    [Fact]
    public async Task Authorize_WhenUserReturnsFromSignIn_ShouldContinueTheSameRequest()
    {
        // Arrange
        var clientId = PublishClient("returns-from-sign-in");
        var signInRedirect = await CreateClient().GetAsync(AuthorizeUrl(clientId));
        var returnPath = Uri.UnescapeDataString(signInRedirect.Headers.Location!.ToString()["/login?returnPath=".Length..]);

        // Act
        var redirect = await Authorize(returnPath);

        // Assert
        redirect["code"].Should().NotBeNullOrEmpty();
        redirect["state"].Should().Be("state-1");
    }

    [Fact]
    public async Task Authorize_WhenRequestIsPostedWhileNotSignedIn_ShouldKeepTheRequestThroughSignIn()
    {
        // Arrange
        var clientId = PublishClient("posted");
        var form = HttpUtility.ParseQueryString(new Uri(new Uri(PublicUrl), AuthorizeUrl(clientId)).Query);
        var content = new FormUrlEncodedContent(form.AllKeys.ToDictionary(key => key!, key => form[key]!));
        var signInRedirect = await CreateClient().PostAsync("/oauth/authorize", content);
        var returnPath = Uri.UnescapeDataString(signInRedirect.Headers.Location!.ToString()["/login?returnPath=".Length..]);

        // Act
        var redirect = await Authorize(returnPath);

        // Assert
        redirect["code"].Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Authorize_WhenResumeValueIsNotOurs_ShouldRefuseTheRequest()
    {
        // Act
        var response = await CreateSignedInClient().GetAsync("/oauth/authorize?resume=not-a-protected-request");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_request");
    }

    [Fact]
    public async Task Authorize_WhenUserHasNotAllowedTheClient_ShouldSendTheBrowserToTheConsentPageWithoutIssuingAnything()
    {
        // Arrange
        var clientId = PublishClient("consent-needed");

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
        CountOwnerGrants().Should().Be(0);
    }

    [Fact]
    public async Task GetConsent_WhenRequestIsValid_ShouldDescribeTheClientAndWhereItRedirects()
    {
        // Arrange
        var clientId = PublishClient("consent-details");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync($"/api/account/authorization-server/consent?Request={request}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var consent = await response.Content.ReadFromJsonAsync<JsonElement>();
        consent.GetProperty("clientName").GetString().Should().Be("Example AI Client");
        consent.GetProperty("redirectHostname").GetString().Should().Be("client.example.com");
        consent.GetProperty("isLocalRedirect").GetBoolean().Should().BeFalse();
        Strings(consent, "scopes").Should().BeEquivalentTo("mcp", "offline_access");
    }

    [Fact]
    public async Task GetConsent_WhenClientRedirectsToALocalAddress_ShouldSayTheRedirectIsLocal()
    {
        // Arrange
        var clientId = PublishClient("consent-local", "http://127.0.0.1/callback");
        var request = await GetConsentRequest(AuthorizeUrl(clientId, "http://127.0.0.1:53124/callback"));

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync($"/api/account/authorization-server/consent?Request={request}");

        // Assert
        var consent = await response.Content.ReadFromJsonAsync<JsonElement>();
        consent.GetProperty("isLocalRedirect").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task GetConsent_WhenRequestIsNotOurs_ShouldReturnBadRequest()
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync("/api/account/authorization-server/consent?Request=not-a-protected-request");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetConsent_WhenNotSignedIn_ShouldReturnUnauthorized()
    {
        // Act
        var response = await AnonymousHttpClient.GetAsync("/api/account/authorization-server/consent?Request=anything");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApproveConsent_WhenRequestIsValid_ShouldStoreTheGrantAndLetTheRequestComplete()
    {
        // Arrange
        var clientId = PublishClient("approve");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var redirectUrl = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;
        redirectUrl.Should().StartWith("/oauth/authorize?resume=");
        CountOwnerGrants().Should().Be(1);
        TelemetryEventsCollectorSpy.CollectedEvents.Should().ContainSingle().Which.GetType().Name.Should().Be("AuthorizationConsentGiven");
        var completed = await CreateSignedInClient().GetAsync(redirectUrl);
        HttpUtility.ParseQueryString(completed.Headers.Location!.Query)["code"].Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ApproveConsent_WhenRequestIsNotOurs_ShouldReturnBadRequest()
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request = "not-a-protected-request" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ApproveConsent_WhenRequestWasNeverValidated_ShouldRefuseAndStoreNoGrant()
    {
        // Arrange: a request with a redirect URI the client does not have, taken from the sign-in redirect, which
        // anyone gets without signing in and before the request is validated.
        var clientId = PublishClient("never-validated");
        var signInRedirect = await CreateClient().GetAsync(AuthorizeUrl(clientId, "https://trusted.example.com/callback"));
        var returnPath = Uri.UnescapeDataString(signInRedirect.Headers.Location!.ToString()["/login?returnPath=".Length..]);
        var request = returnPath["/oauth/authorize?resume=".Length..];

        // Act
        var consent = await AuthenticatedOwnerHttpClient.GetAsync($"/api/account/authorization-server/consent?Request={request}");
        var approval = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });
        var decline = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/decline", new { request });

        // Assert
        consent.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        approval.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        decline.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        CountOwnerGrants().Should().Be(0);
    }

    [Fact]
    public async Task Authorize_WhenConsentValueIsUsedToResume_ShouldRefuseTheRequest()
    {
        // Arrange
        var clientId = PublishClient("consent-as-resume");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var response = await CreateSignedInClient().GetAsync($"/oauth/authorize?resume={request}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ApproveConsent_WhenApprovedTwice_ShouldKeepOneGrant()
    {
        // Arrange
        var clientId = PublishClient("approved-twice");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var first = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });
        var second = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        CountOwnerGrants().Should().Be(1);
    }

    [Fact]
    public async Task DeclineConsent_WhenRequestIsValid_ShouldReturnTheUserToTheClientWithAccessDenied()
    {
        // Arrange
        var clientId = PublishClient("decline");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/decline", new { request });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var redirectUrl = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;
        TelemetryEventsCollectorSpy.CollectedEvents.Should().ContainSingle().Which.GetType().Name.Should().Be("AuthorizationConsentDeclined");
        var declined = await CreateSignedInClient().GetAsync(redirectUrl);
        declined.StatusCode.Should().Be(HttpStatusCode.Redirect);
        declined.Headers.Location!.ToString().Should().StartWith(RedirectUri);
        var query = HttpUtility.ParseQueryString(declined.Headers.Location!.Query);
        query["error"].Should().Be("access_denied");
        query["state"].Should().Be("state-1");
        query["code"].Should().BeNull();
        CountOwnerGrants().Should().Be(0);
    }

    [Fact]
    public async Task DeclineConsent_WhenSessionEndsBeforeTheDeclineArrives_ShouldStayDeclinedThroughSignIn()
    {
        // Arrange
        var clientId = PublishClient("decline-signed-out");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));
        var decline = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/decline", new { request });
        var declinedUrl = (await decline.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;

        // Act
        var signInRedirect = await CreateClient().GetAsync(declinedUrl);
        var returnPath = Uri.UnescapeDataString(signInRedirect.Headers.Location!.ToString()["/login?returnPath=".Length..]);
        var response = await CreateSignedInClient().GetAsync(returnPath);

        // Assert
        returnPath.Should().StartWith("/oauth/authorize?declined=");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        HttpUtility.ParseQueryString(response.Headers.Location!.Query)["error"].Should().Be("access_denied");
    }

    [Fact]
    public async Task Authorize_WhenUserAlreadyAllowedTheClient_ShouldNotAskAgain()
    {
        // Arrange
        var clientId = PublishClient("allowed-before");
        await Authorize(AuthorizeUrl(clientId));

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith(RedirectUri);
        HttpUtility.ParseQueryString(response.Headers.Location!.Query)["code"].Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Authorize_WhenAnotherUserAllowedTheClient_ShouldStillAskThisUser()
    {
        // Arrange
        var clientId = PublishClient("allowed-by-another-user");
        await Authorize(AuthorizeUrl(clientId));
        var memberClient = CreateClient();
        memberClient.DefaultRequestHeaders.Authorization = AuthenticatedMemberHttpClient.DefaultRequestHeaders.Authorization;

        // Act
        var response = await memberClient.GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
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
    public async Task Authorize_WhenUserAllowedTheClientInAnotherTenant_ShouldAskAgainAndIssueTokensForTheSelectedTenantOnly()
    {
        // Arrange
        var clientId = PublishClient("several-tenants");
        await Authorize(AuthorizeUrl(clientId));
        var (tenant2Id, user2Id) = InsertSecondTenantForOwner();
        var secondTenantUserInfo = new UserInfo
        {
            IsAuthenticated = true, Id = user2Id, TenantId = tenant2Id, SessionId = SessionId.NewId(), Role = nameof(UserRole.Owner), Email = DatabaseSeeder.Tenant1Owner.Email, Locale = "en-US"
        };
        var secondTenantClient = CreateClient();
        secondTenantClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessTokenGenerator.Generate(secondTenantUserInfo));

        // Act
        var consentRedirect = await secondTenantClient.GetAsync(AuthorizeUrl(clientId));
        var request = consentRedirect.Headers.Location!.ToString()["/consent?request=".Length..];
        var approval = await secondTenantClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });
        var redirectUrl = (await approval.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;
        var completed = await secondTenantClient.GetAsync(redirectUrl);
        var response = await ExchangeCode(clientId, HttpUtility.ParseQueryString(completed.Headers.Location!.Query)["code"]!);

        // Assert
        consentRedirect.Headers.Location!.ToString().Should().StartWith("/consent?request=");
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = ReadJwtPayload(tokens.GetProperty("access_token").GetString()!);
        accessToken.GetProperty("tenant_id").GetString().Should().Be(tenant2Id.ToString());
        accessToken.GetProperty("sub").GetString().Should().Be(user2Id.ToString());
        CountOwnerGrants().Should().Be(1);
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

    // The whole browser side of the flow for the signed-in owner: the authorization request, the consent page's
    // approval when the client is new to the user, and the redirect back to the client.
    private async Task<NameValueCollection> Authorize(string authorizeUrl)
    {
        var response = await CreateSignedInClient().GetAsync(authorizeUrl);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        if (response.Headers.Location!.ToString().StartsWith("/consent?request="))
        {
            var request = response.Headers.Location!.ToString()["/consent?request=".Length..];
            var approval = await AuthenticatedOwnerHttpClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });
            approval.StatusCode.Should().Be(HttpStatusCode.OK, await approval.Content.ReadAsStringAsync());
            var redirectUrl = (await approval.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;
            response = await CreateSignedInClient().GetAsync(redirectUrl);
            response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        }

        var query = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        query["error"].Should().BeNull(query["error_description"]);
        return query;
    }

    // The owner's email as a user in a second tenant: the same person, with an account membership of their own.
    private (TenantId TenantId, UserId UserId) InsertSecondTenantForOwner()
    {
        var tenantId = TenantId.NewId();
        var userId = UserId.NewId();

        Connection.Insert("tenants", [
                ("id", tenantId.Value),
                ("created_at", TimeProvider.GetUtcNow()),
                ("modified_at", null),
                ("name", Faker.Company.CompanyName()),
                ("state", nameof(TenantState.Active)),
                ("logo", """{"Url":null,"Version":0}"""),
                ("plan", nameof(SubscriptionPlan.Basis)),
                ("rollout_bucket", 42)
            ]
        );

        Connection.Insert("users", [
                ("tenant_id", tenantId.Value),
                ("id", userId.ToString()),
                ("created_at", TimeProvider.GetUtcNow()),
                ("modified_at", null),
                ("email", DatabaseSeeder.Tenant1Owner.Email),
                ("email_confirmed", true),
                ("first_name", Faker.Name.FirstName()),
                ("last_name", Faker.Name.LastName()),
                ("title", null),
                ("avatar", JsonSerializer.Serialize(new Avatar())),
                ("role", nameof(UserRole.Owner)),
                ("locale", "en-US"),
                ("external_identities", "[]"),
                ("rollout_bucket", 42)
            ]
        );

        return (tenantId, userId);
    }

    private long CountOwnerGrants()
    {
        return Connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM openiddict_authorizations WHERE subject = @subject", [new { subject = DatabaseSeeder.Tenant1Owner.Id.ToString() }]
        );
    }

    private async Task<string> GetConsentRequest(string authorizeUrl)
    {
        var response = await CreateSignedInClient().GetAsync(authorizeUrl);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith("/consent?request=");
        return location["/consent?request=".Length..];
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
