using System.Net.Http.Headers;
using System.Security.Claims;
using Account.Integrations.Stripe;
using Bogus;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SharedKernel.Authentication;
using SharedKernel.Authentication.TokenSigning;
using SharedKernel.Telemetry;
using SharedKernel.Tests.Authentication;
using SharedKernel.Tests.Telemetry;

namespace Account.Tests.BackOffice;

/// <summary>
///     Base class for the internal back-office API tests. Each derived class declares
///     IClassFixture&lt;BackOfficeWebApplicationFactory&gt; (or a subclass) to share a single host across its tests;
///     per-test isolation is preserved by the BackOfficeTestContext routed through the fixture's AsyncLocal slot.
/// </summary>
/// <remarks>
///     The routes under test are the INTERNAL API the back-office BFF consumes: every request authenticates with a
///     short-lived delegation token minted from a staff principal (the same mechanism the BFF's delegation handler
///     uses), not with the staff session the back-office's own routes authenticate with.
/// </remarks>
public abstract class BackOfficeEndpointBaseTest : IDisposable
{
    protected const string BackOfficeHost = BackOfficeWebApplicationFactory.BackOfficeHost;

    protected readonly Faker Faker = new();
    private readonly BackOfficeWebApplicationFactory _factory;
    private readonly IDisposable _testScope;

    protected BackOfficeEndpointBaseTest(BackOfficeWebApplicationFactory factory)
    {
        _factory = factory;

        Connection = new SqliteConnection($"Data Source=TestDb_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        Connection.Open();

        TelemetryEventsCollectorSpy = new TelemetryEventsCollectorSpy(new TelemetryEventsCollector());
        StripeState = new MockStripeState();

        // BeginTest must run before any service resolution so the host's startup hosted services
        // (PlatformCurrencyStartupResolver) see the per-test state.
        _testScope = factory.BeginTest(new BackOfficeTestContext
        {
            Connection = Connection,
            TelemetryCollector = TelemetryEventsCollectorSpy,
            StripeState = StripeState
        }
        );

        // Fill this test's database from the seeded template with a fast binary copy instead of
        // recreating the schema and reseeding per test. The shared seeder's entity references match the
        // rows copied into this connection.
        DatabaseSeeder = SeededDatabaseTemplate.EnsureSeeded();
        SeededDatabaseTemplate.RestoreInto(Connection);
    }

    protected SqliteConnection Connection { get; }

    protected DatabaseSeeder DatabaseSeeder { get; }

    protected TelemetryEventsCollectorSpy TelemetryEventsCollectorSpy { get; }

    protected MockStripeState StripeState { get; }

    protected IServiceProvider Services => _factory.Services;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     The internal API authenticates the back-office BFF's delegation token. Tests mint the same token from a
    ///     fixed staff principal (identical to what the BFF sends): the claims are rebuilt exactly like the
    ///     back-office's staff identity does for a signed-in staff member.
    /// </summary>
    protected HttpClient CreateBackOfficeClient()
    {
        return CreateClientWithoutIdentity();
    }

    protected HttpClient CreateBackOfficeClientForIdentity(TestStaffIdentity identity)
    {
        var client = CreateClientWithoutIdentity();
        AddDelegationToken(client, BuildStaffPrincipal(identity));
        return client;
    }

    protected HttpClient CreateClientForHost(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{host}"),
            AllowAutoRedirect = false
        }
        );
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private HttpClient CreateClientWithoutIdentity()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{BackOfficeHost}"),
            AllowAutoRedirect = false
        }
        );
        client.DefaultRequestHeaders.Host = BackOfficeHost;
        return client;
    }

    private void AddDelegationToken(HttpClient client, ClaimsPrincipal principal)
    {
        var signingConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(BackOfficeDelegationDefaults.SigningKeyConfigurationKey, TestBackOfficeDelegationKeys.SigningKeyPem)])
            .Build();
        var tokenGenerator = new BackOfficeDelegationTokenGenerator(signingConfiguration, _factory.Services.GetRequiredService<TimeProvider>());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenGenerator.Generate(principal));
    }

    /// <summary>
    ///     A client carrying a token signed with the platform's HMAC key (the key every application token uses) that
    ///     otherwise looks like a delegation token: same issuer, audience, and admin groups. The internal API must
    ///     reject it — only the back-office's delegation key is trusted.
    /// </summary>
    protected HttpClient CreateClientWithPlatformSignedToken(TestStaffIdentity identity)
    {
        var client = CreateClientWithoutIdentity();
        var now = _factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(BuildStaffPrincipal(identity).Claims),
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(2).UtcDateTime,
            Issuer = BackOfficeDelegationDefaults.DelegationIssuer,
            Audience = BackOfficeDelegationDefaults.DelegationAudience,
            SigningCredentials = _factory.Services.GetRequiredService<ITokenSigningClient>().GetSigningCredentials()
        }
        );
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>
    ///     Rebuilds the staff principal from a fixed test identity, mirroring the claims the back-office's staff
    ///     identity produces for a signed-in staff member (and its delegation handler forwards): the delegation
    ///     contract's 'name' and 'groups' claim types plus the .NET email and name identifier claims.
    /// </summary>
    private static ClaimsPrincipal BuildStaffPrincipal(TestStaffIdentity identity)
    {
        Claim[] claims =
        [
            new(BackOfficeDelegationDefaults.NameClaimType, identity.Name),
            new(ClaimTypes.Email, identity.Email),
            new(ClaimTypes.NameIdentifier, identity.SubjectId),
            .. identity.Groups.Select(group => new Claim(BackOfficeDelegationDefaults.GroupsClaimType, group))
        ];

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestStaffIdentity"));
    }

    [UsedImplicitly]
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing) return;
        Connection.Close();
        _testScope.Dispose();
    }
}
