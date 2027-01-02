using System.Net;
using Account.Database;
using FluentAssertions;
using Xunit;

namespace Account.Tests.ArchitectureTests;

/// <summary>
///     The /internal-api/account/feature-flags/* routes and the /internal-api/account/tenants GET must not exist:
///     unauthenticated and not pinned to a host, they would expose cross-tenant data. The architecture test
///     InternalApiEndpoints_ShouldEitherRequireAuthorizationOrBeOnAllowlist covers the general invariant; this
///     Theory names the specific routes.
/// </summary>
public sealed class InternalApiRoutesRemovedTests(AccountWebApplicationFactory factory) : EndpointBaseTest<AccountDbContext>(factory), IClassFixture<AccountWebApplicationFactory>
{
    [Theory]
    [InlineData("GET", "/internal-api/account/feature-flags")]
    [InlineData("GET", "/internal-api/account/feature-flags/beta-features/tenants")]
    [InlineData("GET", "/internal-api/account/feature-flags/beta-features/users")]
    [InlineData("PUT", "/internal-api/account/feature-flags/beta-features/activate")]
    [InlineData("PUT", "/internal-api/account/feature-flags/beta-features/deactivate")]
    [InlineData("PUT", "/internal-api/account/feature-flags/beta-features/tenant-override")]
    [InlineData("PUT", "/internal-api/account/feature-flags/beta-features/rollout-percentage")]
    [InlineData("DELETE", "/internal-api/account/feature-flags/beta-features/tenant-override")]
    [InlineData("PUT", "/internal-api/account/feature-flags/beta-features/user-override")]
    [InlineData("DELETE", "/internal-api/account/feature-flags/beta-features/user-override")]
    [InlineData("GET", "/internal-api/account/tenants")]
    public async Task DeletedInternalApiRoute_ShouldReturnNotFound(string method, string path)
    {
        // Act - anonymous client because these routes were anonymous when they existed; if the route
        // were silently re-registered with auth, an anonymous caller would see 401 not 404 and the
        // test would still fail loudly.
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "PUT" or "POST") request.Content = JsonContent.Create(new { });
        var response = await AnonymousHttpClient.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"the {method} {path} route was deleted by PP-1251 and must not be re-introduced");
    }
}
