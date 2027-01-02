using System.Net;
using System.Text.Json;
using System.Web;
using Account.Features.AuthorizationServer.Domain;
using Account.Features.Tenants.Domain;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel.Tests;
using SharedKernel.Tests.Persistence;
using SharedKernel.Validation;
using Xunit;

namespace Account.Tests.AuthorizationServer;

/// <summary>
///     Which AI clients may connect is the account owner's choice: a catalog of providers, none allowed until chosen.
/// </summary>
public sealed class AiClientProviderTests(AuthorizationServerWebApplicationFactory factory)
    : AuthorizationServerTest(factory), IClassFixture<AuthorizationServerWebApplicationFactory>
{
    private const string ProvidersUrl = "/api/account/authorization-server/providers";
    private const string ApproveUrl = "/api/account/authorization-server/consent/approve";

    private static string AssistantKey => AuthorizationServerWebApplicationFactory.Assistant.Key;

    private static string DeveloperToolKey => AuthorizationServerWebApplicationFactory.DeveloperTool.Key;

    [Fact]
    public async Task Authorize_WhenClientIdIsADocumentUrlOutsideTheCatalog_ShouldRefuseTheClientWithoutFetchingTheDocument()
    {
        // Arrange
        const string clientId = "https://unlisted.example.com/client.json";
        var documents = WebApplicationServices.GetRequiredService<PublishedClientMetadataDocuments>();
        documents[clientId] = Document(clientId, [RedirectUri]);

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_client");
        documents.RequestedUrls.Should().NotContain(clientId);
    }

    [Fact]
    public async Task Authorize_WhenAccountAllowsNoProviders_ShouldNotLetTheUserAllowTheClient()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id);
        var clientId = PublishClient("nothing-allowed");

        // Act
        var request = await GetConsentRequest(AuthorizeUrl(clientId));
        var consent = await (await AuthenticatedOwnerHttpClient.GetAsync($"/api/account/authorization-server/consent?Request={request}")).Content.ReadFromJsonAsync<JsonElement>();
        var approval = await AuthenticatedOwnerHttpClient.PostAsJsonAsync(ApproveUrl, new { request });

        // Assert
        consent.GetProperty("isAllowed").GetBoolean().Should().BeFalse();
        consent.GetProperty("allowingTenantIds").GetArrayLength().Should().Be(0);
        await approval.ShouldHaveErrorStatusCode(HttpStatusCode.Forbidden, "This account does not allow Example Assistant to connect.");
        CountOwnerGrants().Should().Be(0);
    }

    [Fact]
    public async Task GetConsent_WhenOnlyAnotherAccountOfTheUserAllowsTheProvider_ShouldListThatAccount()
    {
        // Arrange
        var (tenant2Id, _) = InsertSecondTenantForOwner();
        AllowProviders(DatabaseSeeder.Tenant1.Id, DeveloperToolKey);
        AllowProviders(tenant2Id, AssistantKey);
        var clientId = PublishClient("allowed-elsewhere");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync($"/api/account/authorization-server/consent?Request={request}");

        // Assert
        var consent = await response.Content.ReadFromJsonAsync<JsonElement>();
        consent.GetProperty("isAllowed").GetBoolean().Should().BeFalse();
        Strings(consent, "allowingTenantIds").Should().BeEquivalentTo(tenant2Id.ToString());
    }

    [Fact]
    public async Task Authorize_WhenProviderIsNoLongerAllowed_ShouldNotIssueOnTheRememberedApproval()
    {
        // Arrange
        var clientId = PublishClient("disallowed-later");
        await Authorize(AuthorizeUrl(clientId));
        AllowProviders(DatabaseSeeder.Tenant1.Id, DeveloperToolKey);

        // Act
        var response = await CreateSignedInClient().GetAsync(AuthorizeUrl(clientId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
    }

    [Fact]
    public async Task Refresh_WhenProviderIsNoLongerAllowed_ShouldRefuseNewTokens()
    {
        // Arrange
        var clientId = PublishClient("refresh-disallowed");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        AllowProviders(DatabaseSeeder.Tenant1.Id, DeveloperToolKey);

        // Act
        var response = await Refresh(clientId, tokens.GetProperty("refresh_token").GetString()!);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_WhenProviderIsDisallowedBeforeTheCodeIsExchanged_ShouldRefuseTheExchange()
    {
        // Arrange
        var clientId = PublishClient("exchange-disallowed");
        var redirect = await Authorize(AuthorizeUrl(clientId));
        AllowProviders(DatabaseSeeder.Tenant1.Id);

        // Act
        var response = await ExchangeCode(clientId, redirect["code"]!);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Authorize_WhenClientIsADeveloperToolTheUserAllowedBefore_ShouldAskAgain()
    {
        // Arrange
        var clientId = PublishDeveloperTool("developer-tool", "http://127.0.0.1/callback");
        var authorizeUrl = AuthorizeUrl(clientId, "http://127.0.0.1:53124/callback");
        var firstRedirect = await Authorize(authorizeUrl);

        // Act
        var response = await CreateSignedInClient().GetAsync(authorizeUrl);

        // Assert
        firstRedirect["code"].Should().NotBeNullOrEmpty();
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
        CountOwnerGrants().Should().Be(1);
    }

    [Fact]
    public async Task Authorize_WhenApprovalWasGivenByAnotherUser_ShouldStillAskThisUser()
    {
        // Arrange
        var clientId = PublishDeveloperTool("approved-by-another", "http://127.0.0.1/callback");
        var authorizeUrl = AuthorizeUrl(clientId, "http://127.0.0.1:53124/callback");
        var memberClient = CreateClient();
        memberClient.DefaultRequestHeaders.Authorization = AuthenticatedMemberHttpClient.DefaultRequestHeaders.Authorization;
        await Authorize(authorizeUrl, memberClient);
        var request = await GetConsentRequest(authorizeUrl);
        var ownerApproval = await AuthenticatedOwnerHttpClient.PostAsJsonAsync(ApproveUrl, new { request });
        var approvedUrl = (await ownerApproval.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;

        // Act
        var response = await memberClient.GetAsync(approvedUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith("/consent?request=");
    }

    [Fact]
    public async Task Authorize_WhenApprovedValueIsNotOurs_ShouldRefuseTheRequest()
    {
        // Act
        var response = await CreateSignedInClient().GetAsync("/oauth/authorize?approved=not-a-protected-value");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_request");
    }

    [Fact]
    public async Task Authorize_WhenResumeValueIsUsedAsAnApproval_ShouldRefuseTheRequest()
    {
        // Arrange
        var clientId = PublishDeveloperTool("resume-as-approval", "http://127.0.0.1/callback");
        var signInRedirect = await CreateClient().GetAsync(AuthorizeUrl(clientId, "http://127.0.0.1:53124/callback"));
        var returnPath = HttpUtility.ParseQueryString(new Uri(new Uri(PublicUrl), signInRedirect.Headers.Location!).Query)["returnPath"]!;
        var resume = HttpUtility.ParseQueryString(returnPath[(returnPath.IndexOf('?') + 1)..])["resume"]!;

        // Act
        var response = await CreateSignedInClient().GetAsync($"/oauth/authorize?approved={Uri.EscapeDataString(resume)}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("invalid_request");
    }

    [Fact]
    public async Task GetAiClientProviders_WhenAccountHasChosen_ShouldListTheOfferedProvidersAndWhichAreAllowed()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id, AssistantKey);

        // Act
        var response = await AuthenticatedOwnerHttpClient.GetAsync(ProvidersUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var providers = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("providers").EnumerateArray().ToArray();
        providers.Select(provider => provider.GetProperty("key").GetString()).Should().Equal(AssistantKey, DeveloperToolKey, "other");
        providers.Select(provider => provider.GetProperty("group").GetString()).Should().Equal("Assistant", "DeveloperTool", "Other");
        providers.Select(provider => provider.GetProperty("isAllowed").GetBoolean()).Should().Equal(true, false, false);
        providers[0].GetProperty("name").GetString().Should().Be("Example Assistant");
    }

    [Fact]
    public async Task UpdateAllowedAiClientProviders_WhenOwner_ShouldStoreTheChoice()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id);
        TelemetryEventsCollectorSpy.Reset();

        // Act
        var response = await AuthenticatedOwnerHttpClient.PutAsJsonAsync(ProvidersUrl, new { allowedProviders = new[] { AssistantKey, "other" } });

        // Assert
        response.ShouldHaveEmptyHeaderAndLocationOnSuccess();
        var stored = Connection.ExecuteScalar<string>("SELECT allowed_ai_client_providers FROM tenants WHERE id = @id", [new { id = DatabaseSeeder.Tenant1.Id.Value }]);
        JsonSerializer.Deserialize<string[]>(stored).Should().Equal(AssistantKey, "other");
        TelemetryEventsCollectorSpy.CollectedEvents.Should().ContainSingle().Which.GetType().Name.Should().Be("AllowedAiClientProvidersUpdated");
        TelemetryEventsCollectorSpy.AreAllEventsDispatched.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateAllowedAiClientProviders_WhenMember_ShouldReturnForbidden()
    {
        // Act
        var response = await AuthenticatedMemberHttpClient.PutAsJsonAsync(ProvidersUrl, new { allowedProviders = new[] { AssistantKey } });

        // Assert
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.Forbidden, "Only owners can choose which AI clients may connect.");
        TelemetryEventsCollectorSpy.AreAllEventsDispatched.Should().BeFalse();
    }

    [Theory]
    [InlineData("example-assistant", "unknown-provider")]
    [InlineData("example-assistant", "example-assistant")]
    public async Task UpdateAllowedAiClientProviders_WhenProvidersAreUnknownOrRepeated_ShouldReturnBadRequest(params string[] allowedProviders)
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.PutAsJsonAsync(ProvidersUrl, new { allowedProviders });

        // Assert
        var expectedErrors = new[] { new ErrorDetail("allowedProviders", "Allowed providers must be distinct, known AI client providers.") };
        await response.ShouldHaveErrorStatusCode(HttpStatusCode.BadRequest, expectedErrors);
    }

    [Fact]
    public async Task UpdateAllowedAiClientProviders_WhenTheListIsMissing_ShouldReturnBadRequest()
    {
        // Act
        var response = await AuthenticatedOwnerHttpClient.PutAsJsonAsync(ProvidersUrl, new { });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Authorize_WhenOwnerAllowsTheProviderAfterTheUserWasTurnedAway_ShouldLetTheUserAllowTheClient()
    {
        // Arrange
        AllowProviders(DatabaseSeeder.Tenant1.Id);
        var clientId = PublishClient("allowed-after");
        var request = await GetConsentRequest(AuthorizeUrl(clientId));
        var refused = await AuthenticatedOwnerHttpClient.PostAsJsonAsync(ApproveUrl, new { request });

        // Act
        await AuthenticatedOwnerHttpClient.PutAsJsonAsync(ProvidersUrl, new { allowedProviders = new[] { AssistantKey } });
        var redirect = await Authorize(AuthorizeUrl(clientId));

        // Assert
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        redirect["code"].Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Tenant_WhenCreated_ShouldAllowNoProviders()
    {
        // Act
        var tenant = Tenant.Create("owner@example.com", 0);

        // Assert
        tenant.AllowedAiClientProviders.Should().BeEmpty();
        tenant.Allows(AiClientProviderCatalog.Claude).Should().BeFalse();
    }

    [Fact]
    public void Catalog_WhenRunningInTheCloud_ShouldNotOfferDeveloperToolsAndCountTheirClientsAsOther()
    {
        // Arrange
        var catalog = AiClientProviderCatalog.ForEnvironment(true);
        var claudeCodeDocumentUrl = AiClientProviderCatalog.ClaudeCode.MetadataDocumentUrls.Single();

        // Act
        var provider = catalog.Identify(claudeCodeDocumentUrl, []);

        // Assert
        catalog.Offered.Should().Equal(AiClientProviderCatalog.Claude, AiClientProviderCatalog.ChatGpt, AiClientProviderCatalog.Other);
        catalog.IsListed(claudeCodeDocumentUrl).Should().BeTrue();
        provider.Should().Be(AiClientProviderCatalog.Other);
        provider.IsVerified.Should().BeFalse();
        provider.CanReuseApproval.Should().BeFalse();
    }

    [Fact]
    public void Catalog_WhenRunningLocally_ShouldOfferDeveloperToolsAndAskAboutThemEveryTime()
    {
        // Arrange
        var catalog = AiClientProviderCatalog.ForEnvironment(false);

        // Act
        var claude = catalog.Identify(AiClientProviderCatalog.Claude.MetadataDocumentUrls.Single(), []);
        var claudeCode = catalog.Identify(AiClientProviderCatalog.ClaudeCode.MetadataDocumentUrls.Single(), []);

        // Assert
        catalog.Offered.Should().Contain([AiClientProviderCatalog.ClaudeCode, AiClientProviderCatalog.Codex, AiClientProviderCatalog.VisualStudioCode]);
        claude.CanReuseApproval.Should().BeTrue();
        claudeCode.Should().Be(AiClientProviderCatalog.ClaudeCode);
        claudeCode.IsVerified.Should().BeTrue();
        claudeCode.CanReuseApproval.Should().BeFalse();
        catalog.IsListed("https://unlisted.example.com/client.json").Should().BeFalse();
    }
}
