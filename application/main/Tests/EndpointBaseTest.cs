using System.Net.Http.Headers;
using Bogus;
using JetBrains.Annotations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel.Authentication.TokenGeneration;
using SharedKernel.ExecutionContext;
using SharedKernel.Integrations.Email;
using SharedKernel.Telemetry;
using SharedKernel.Tests.Integrations.Email;
using SharedKernel.Tests.Telemetry;

namespace Main.Tests;

/// <summary>
///     Base class for Main API endpoint tests. Each derived class declares
///     IClassFixture&lt;MainWebApplicationFactory&gt; (or a subclass) to share a single host across its tests; per-test
///     isolation is preserved by the MainTestContext routed through the fixture's AsyncLocal slot.
/// </summary>
public abstract class EndpointBaseTest<TContext> : IDisposable where TContext : DbContext
{
    protected readonly AccessTokenGenerator AccessTokenGenerator;
    protected readonly IEmailClient EmailClient;
    protected readonly Faker Faker = new();
    protected readonly ServiceCollection Services;
    [UsedImplicitly] protected readonly TimeProvider TimeProvider;
    private readonly MainWebApplicationFactory _factory;
    private readonly IDisposable _testScope;

    protected EndpointBaseTest(MainWebApplicationFactory factory)
    {
        _factory = factory;
        TimeProvider = TimeProvider.System;

        // Create connection using shared cache mode so isolated connections can access the same in-memory database
        Connection = new SqliteConnection($"Data Source=TestDb_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        Connection.Open();

        // Configure SQLite to behave more like PostgreSQL
        using (var command = Connection.CreateCommand())
        {
            // Enable foreign key constraints (PostgreSQL has this by default)
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();

            // Enable recursive triggers (PostgreSQL supports nested triggers)
            command.CommandText = "PRAGMA recursive_triggers = ON;";
            command.ExecuteNonQuery();

            // Enforce CHECK constraints (PostgreSQL enforces these by default)
            command.CommandText = "PRAGMA ignore_check_constraints = OFF;";
            command.ExecuteNonQuery();

            // Use more strict query parsing
            command.CommandText = "PRAGMA trusted_schema = OFF;";
            command.ExecuteNonQuery();
        }

        TelemetryEventsCollectorSpy = new TelemetryEventsCollectorSpy(new TelemetryEventsCollector());
        EmailClient = EmailClientSubstitute.Create();

        // BeginTest must run before any service resolution on the shared host so per-request DI lookups
        // see the per-test state.
        _testScope = factory.BeginTest(new MainTestContext
        {
            Connection = Connection,
            TelemetryCollector = TelemetryEventsCollectorSpy,
            EmailClient = EmailClient
        }
        );

        // The local Services collection is unit-test scaffolding (not part of the WAF). Tests can
        // resolve handlers and repositories directly via Provider without going through HTTP.
        Services = new ServiceCollection();
        Services.AddLogging();
        Services.AddTransient<DatabaseSeeder>();
        Services.AddDbContext<TContext>(options => options.UseSqlite(Connection).UseSnakeCaseNamingConvention());
        Services.AddMainServices();
        Services.AddScoped<ITelemetryEventsCollector>(_ => TelemetryEventsCollectorSpy);
        Services.AddScoped<IEmailClient>(_ => EmailClient);
        Services.AddScoped<IExecutionContext, HttpExecutionContext>();

        // Fill this test's database from the seeded template with a fast binary copy instead of
        // recreating the schema and reseeding per test. The shared seeder's entity references match the
        // rows copied into this connection.
        DatabaseSeeder = SeededDatabaseTemplate.EnsureSeeded();
        SeededDatabaseTemplate.RestoreInto(Connection);

        using var serviceScope = Provider.CreateScope();
        AccessTokenGenerator = serviceScope.ServiceProvider.GetRequiredService<AccessTokenGenerator>();

        AnonymousHttpClient = factory.CreateClient();

        var ownerAccessToken = AccessTokenGenerator.Generate(DatabaseSeeder.Tenant1Owner);
        AuthenticatedOwnerHttpClient = factory.CreateClient();
        AuthenticatedOwnerHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerAccessToken);

        var memberAccessToken = AccessTokenGenerator.Generate(DatabaseSeeder.Tenant1Member);
        AuthenticatedMemberHttpClient = factory.CreateClient();
        AuthenticatedMemberHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", memberAccessToken);
    }

    protected SqliteConnection Connection { get; }

    protected DatabaseSeeder DatabaseSeeder { get; }

    protected TelemetryEventsCollectorSpy TelemetryEventsCollectorSpy { get; }

    protected ServiceProvider Provider =>
        // ServiceProvider is created on first access to allow Tests to configure services in the constructor
        // before the ServiceProvider is created
        field ??= Services.BuildServiceProvider();

    protected HttpClient AnonymousHttpClient { get; }

    protected HttpClient AuthenticatedOwnerHttpClient { get; }

    protected HttpClient AuthenticatedMemberHttpClient { get; }

    protected IServiceProvider WebApplicationServices => _factory.Services;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     SonarLint complains if the virtual keyword is missing, as it is required to correctly implement the dispose
    ///     pattern.
    /// </summary>
    [UsedImplicitly]
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing) return;
        Provider.Dispose();
        Connection.Close();
        _testScope.Dispose();
    }
}
