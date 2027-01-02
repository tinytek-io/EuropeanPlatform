using System.Collections.Specialized;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Account.Database;
using Account.Features.AuthorizationServer.Domain;
using Account.Features.Subscriptions.Domain;
using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SharedKernel.Domain;
using SharedKernel.Tests.Persistence;

namespace Account.Tests.AuthorizationServer;

/// <summary>
///     What the tests of the authorization server and of the MCP endpoint share: a published client, and the steps a
///     client and the user's browser take to get tokens.
/// </summary>
public abstract class AuthorizationServerTest : EndpointBaseTest<AccountDbContext>
{
    protected const string PublicUrl = "https://localhost";
    protected const string McpResource = $"{PublicUrl}/mcp";
    protected const string RedirectUri = "https://client.example.com/callback";
    protected const string CodeVerifier = "a-code-verifier-that-is-long-enough-to-be-accepted-0123456789";

    /// <summary>The owner's account allows every provider of the test catalog, unless a test says otherwise.</summary>
    protected AuthorizationServerTest(AuthorizationServerWebApplicationFactory factory) : base(factory)
    {
        AllowProviders(DatabaseSeeder.Tenant1.Id, AllProviderKeys);
    }

    protected static string[] AllProviderKeys =>
    [
        AuthorizationServerWebApplicationFactory.Assistant.Key, AuthorizationServerWebApplicationFactory.DeveloperTool.Key, AiClientProviderCatalog.Other.Key
    ];

    protected void AllowProviders(TenantId tenantId, params string[] providerKeys)
    {
        Connection.Update("tenants", "id", tenantId.Value, [("allowed_ai_client_providers", JsonSerializer.Serialize(providerKeys))]);
    }

    /// <summary>A client of the catalog's assistant: its approval is remembered.</summary>
    protected string PublishClient(string name, params string[] redirectUris)
    {
        return PublishClient(AuthorizationServerWebApplicationFactory.AssistantDocumentUrls, name, redirectUris);
    }

    /// <summary>A client of the catalog's developer tool: the user is asked every time.</summary>
    protected string PublishDeveloperTool(string name, params string[] redirectUris)
    {
        return PublishClient(AuthorizationServerWebApplicationFactory.DeveloperToolDocumentUrls, name, redirectUris);
    }

    private string PublishClient(DocumentUrls providerDocumentUrls, string name, string[] redirectUris)
    {
        var clientId = $"https://client.example.com/{name}.json";
        providerDocumentUrls.Add(clientId);
        WebApplicationServices.GetRequiredService<PublishedClientMetadataDocuments>()[clientId] = Document(clientId, redirectUris.Length == 0 ? [RedirectUri] : redirectUris);
        return clientId;
    }

    /// <summary>
    ///     A client without a metadata document, which registers itself: it has proven nothing, so it counts as one of
    ///     the other AI clients unless it can redirect nowhere but to a provider's own callback.
    /// </summary>
    protected async Task<string> RegisterClient(params string[] redirectUris)
    {
        var response = await Register(new { client_name = "Registered AI Client", redirect_uris = redirectUris.Length == 0 ? [RedirectUri] : redirectUris });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("client_id").GetString()!;
    }

    protected Task<HttpResponseMessage> Register(object clientMetadata)
    {
        return CreateClient().PostAsJsonAsync("/oauth/register", clientMetadata);
    }

    protected static string Document(string clientId, string[] redirectUris)
    {
        return JsonSerializer.Serialize(new { client_id = clientId, client_name = "Example AI Client", redirect_uris = redirectUris, token_endpoint_auth_method = "none" });
    }

    protected static string AuthorizeUrl(string clientId, string redirectUri = RedirectUri, string? resource = McpResource, string? codeChallenge = "", string scope = "mcp offline_access")
    {
        var challenge = codeChallenge == "" ? Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(CodeVerifier))) : codeChallenge;
        var url = $"/oauth/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                  $"&scope={Uri.EscapeDataString(scope)}&state=state-1";
        if (challenge is not null) url += $"&code_challenge={challenge}&code_challenge_method=S256";
        if (resource is not null) url += $"&resource={Uri.EscapeDataString(resource)}";
        return url;
    }

    /// <summary>
    ///     The whole browser side of the flow for the signed-in owner: the authorization request, the consent page's
    ///     approval when the client is new to the user, and the redirect back to the client.
    /// </summary>
    protected async Task<NameValueCollection> Authorize(string authorizeUrl, HttpClient? signedInClient = null)
    {
        signedInClient ??= CreateSignedInClient();
        var response = await signedInClient.GetAsync(authorizeUrl);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        if (response.Headers.Location!.ToString().StartsWith("/consent?request="))
        {
            var request = response.Headers.Location!.ToString()["/consent?request=".Length..];
            var approval = await signedInClient.PostAsJsonAsync("/api/account/authorization-server/consent/approve", new { request });
            approval.StatusCode.Should().Be(HttpStatusCode.OK, await approval.Content.ReadAsStringAsync());
            var redirectUrl = (await approval.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirectUrl").GetString()!;
            response = await signedInClient.GetAsync(redirectUrl);
            response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
        }

        var query = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        query["error"].Should().BeNull(query["error_description"]);
        return query;
    }

    /// <summary>The access token a client holds once the user has allowed it.</summary>
    protected async Task<string> GetAccessToken(string clientName, HttpClient? signedInClient = null)
    {
        var clientId = PublishClient(clientName);
        var redirect = await Authorize(AuthorizeUrl(clientId), signedInClient);
        var tokens = await (await ExchangeCode(clientId, redirect["code"]!)).Content.ReadFromJsonAsync<JsonElement>();
        return tokens.GetProperty("access_token").GetString()!;
    }

    /// <summary>
    ///     The owner's email as a user in a second tenant: the same person, with an account membership of their own.
    /// </summary>
    protected (TenantId TenantId, UserId UserId) InsertSecondTenantForOwner()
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
                ("rollout_bucket", 42),
                ("allowed_ai_client_providers", JsonSerializer.Serialize(AllProviderKeys))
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

    protected long CountOwnerGrants()
    {
        return Connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM openiddict_authorizations WHERE subject = @subject", [new { subject = DatabaseSeeder.Tenant1Owner.Id.ToString() }]
        );
    }

    protected async Task<string> GetConsentRequest(string authorizeUrl)
    {
        var response = await CreateSignedInClient().GetAsync(authorizeUrl);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith("/consent?request=");
        return location["/consent?request=".Length..];
    }

    protected Task<HttpResponseMessage> ExchangeCode(string clientId, string code, string? codeVerifier = CodeVerifier, string redirectUri = RedirectUri)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["redirect_uri"] = redirectUri, ["resource"] = McpResource
        };
        if (codeVerifier is not null) form["code_verifier"] = codeVerifier;
        return CreateClient().PostAsync("/oauth/token", new FormUrlEncodedContent(form));
    }

    protected Task<HttpResponseMessage> Refresh(string clientId, string refreshToken)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = refreshToken, ["resource"] = McpResource
        };
        return CreateClient().PostAsync("/oauth/token", new FormUrlEncodedContent(form));
    }

    protected HttpClient CreateClient()
    {
        return CreateHttpClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(PublicUrl), AllowAutoRedirect = false, HandleCookies = false });
    }

    protected HttpClient CreateSignedInClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = AuthenticatedOwnerHttpClient.DefaultRequestHeaders.Authorization;
        return client;
    }

    protected static string[] Strings(JsonElement element, string propertyName)
    {
        return element.GetProperty(propertyName).EnumerateArray().Select(value => value.GetString()!).ToArray();
    }

    protected static JsonElement ReadJwtPayload(string jwt)
    {
        return JsonSerializer.Deserialize<JsonElement>(Base64UrlEncoder.DecodeBytes(jwt.Split('.')[1]));
    }
}
