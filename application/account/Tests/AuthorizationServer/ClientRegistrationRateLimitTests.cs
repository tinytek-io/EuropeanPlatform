using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel.Tests.Persistence;
using Xunit;

namespace Account.Tests.AuthorizationServer;

/// <summary>
///     The account host with three registrations an hour for each address, and the address of a request taken from a
///     header: a test server has no connection, so every request would otherwise come from the same unknown address.
/// </summary>
public sealed class ClientRegistrationRateLimitWebApplicationFactory : AuthorizationServerWebApplicationFactory
{
    public const string ClientAddressHeader = "X-Test-Client-Address";

    protected override int ClientRegistrationsPerHour => 3;

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        base.ConfigureAdditionalTestServices(services);
        services.AddTransient<IStartupFilter, ClientAddressStartupFilter>();
    }

    private sealed class ClientAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use((context, nextMiddleware) =>
                    {
                        context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers[ClientAddressHeader].ToString());
                        return nextMiddleware(context);
                    }
                );
                next(app);
            };
        }
    }
}

public sealed class ClientRegistrationRateLimitTests(ClientRegistrationRateLimitWebApplicationFactory factory)
    : AuthorizationServerTest(factory), IClassFixture<ClientRegistrationRateLimitWebApplicationFactory>
{
    [Fact]
    public async Task Register_WhenAddressIsOverItsLimit_ShouldReturnTooManyRequestsAndStoreNothingMore()
    {
        // Arrange
        const string address = "203.0.113.10";
        for (var registration = 0; registration < 3; registration++)
        {
            (await RegisterFrom(address)).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Act
        var response = await RegisterFrom(address);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter!.Delta.Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromHours(1));
        Connection.ExecuteScalar<long>("SELECT COUNT(*) FROM openiddict_applications", []).Should().Be(3);
    }

    [Fact]
    public async Task Register_WhenAnotherAddressIsOverItsLimit_ShouldStillRegister()
    {
        // Arrange
        for (var registration = 0; registration < 4; registration++)
        {
            await RegisterFrom("203.0.113.20");
        }

        // Act
        var response = await RegisterFrom("203.0.113.21");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Register_WhenAddressesAreInTheSameIpv6Network_ShouldCountThemTogether()
    {
        // Arrange
        for (var registration = 0; registration < 3; registration++)
        {
            (await RegisterFrom($"2001:db8:1:2::{registration + 1}")).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Act
        var sameNetwork = await RegisterFrom("2001:db8:1:2:ffff::9");
        var anotherNetwork = await RegisterFrom("2001:db8:1:3::1");
        var sameAddressAsIpv4 = await RegisterFrom("::ffff:203.0.113.40");

        // Assert
        sameNetwork.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        anotherNetwork.StatusCode.Should().Be(HttpStatusCode.Created);
        sameAddressAsIpv4.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Register_WhenRequestIsRefused_ShouldStillCountAgainstTheLimit()
    {
        // Arrange
        const string address = "203.0.113.30";
        for (var registration = 0; registration < 3; registration++)
        {
            (await RegisterFrom(address, "http://not-allowed.example.com/callback")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Act
        var response = await RegisterFrom(address);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private Task<HttpResponseMessage> RegisterFrom(string address, string redirectUri = RedirectUri)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(ClientRegistrationRateLimitWebApplicationFactory.ClientAddressHeader, address);
        return client.PostAsJsonAsync("/oauth/register", new { client_name = "Client", redirect_uris = new[] { redirectUri } });
    }
}
