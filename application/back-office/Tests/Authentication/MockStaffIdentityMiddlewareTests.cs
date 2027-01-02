using System.Net;
using BackOffice.Authentication;
using BackOffice.Authentication.MockSignIn;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BackOffice.Tests.Authentication;

public sealed class MockStaffIdentityMiddlewareTests
{
    [Fact]
    public async Task Invoke_WhenLoginPathRequested_ShouldRedirectToMockLoginPage()
    {
        // Arrange
        var middleware = new MockStaffIdentityMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = BackOfficeIdentityDefaults.LoginPath,
                Method = HttpMethods.Get,
                QueryString = new QueryString("?post_login_redirect_uri=/dashboard")
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Response.StatusCode.Should().Be((int)HttpStatusCode.Redirect);
        context.Response.Headers.Location.ToString().Should().Be("/login?returnPath=%2Fdashboard");
    }

    [Fact]
    public async Task Invoke_WhenLoginPathRedirectTargetIsPickerItself_ShouldRedirectHome()
    {
        // Arrange
        var middleware = new MockStaffIdentityMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = BackOfficeIdentityDefaults.LoginPath,
                Method = HttpMethods.Get,
                QueryString = new QueryString("?post_login_redirect_uri=/login")
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Response.StatusCode.Should().Be((int)HttpStatusCode.Redirect);
        context.Response.Headers.Location.ToString().Should().Be("/login?returnPath=%2F");
    }

    [Fact]
    public async Task Invoke_WhenCallbackHitWithKnownIdentity_ShouldSetCookieAndRedirect()
    {
        // Arrange
        var middleware = new MockStaffIdentityMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = BackOfficeIdentityDefaults.CallbackPath,
                Method = HttpMethods.Get,
                QueryString = new QueryString("?identity=admin&post_login_redirect_uri=/dashboard")
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Response.StatusCode.Should().Be((int)HttpStatusCode.Redirect);
        context.Response.Headers.Location.ToString().Should().Be("/dashboard");
        var setCookie = context.Response.Headers.SetCookie.ToString();
        setCookie.Should().Contain($"{MockStaffIdentityCookie.CookieName}=admin");
    }

    [Fact]
    public async Task Invoke_WhenCallbackHitWithUnknownIdentity_ShouldReturnBadRequest()
    {
        // Arrange
        var middleware = new MockStaffIdentityMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = BackOfficeIdentityDefaults.CallbackPath,
                Method = HttpMethods.Get,
                QueryString = new QueryString("?identity=does-not-exist")
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Response.StatusCode.Should().Be((int)HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Invoke_WhenLogoutHit_ShouldClearCookieAndRedirect()
    {
        // Arrange
        var middleware = new MockStaffIdentityMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = BackOfficeIdentityDefaults.LogoutPath,
                Method = HttpMethods.Get
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Response.StatusCode.Should().Be((int)HttpStatusCode.Redirect);
        context.Response.Headers.SetCookie.ToString().Should().Contain($"{MockStaffIdentityCookie.CookieName}=");
        context.Response.Headers.SetCookie.ToString().Should().Contain("expires=");
    }

    [Fact]
    public async Task Invoke_WhenCookieCarriesKnownIdentity_ShouldAttachIdentity()
    {
        // Arrange
        MockStaffIdentity? observed = null;
        var middleware = new MockStaffIdentityMiddleware(ctx =>
            {
                observed = MockStaffIdentities.GetAttached(ctx);
                return Task.CompletedTask;
            }
        );

        var admin = MockStaffIdentities.Default.Single(i => i.Id == "admin");
        var context = new DefaultHttpContext
        {
            Request =
            {
                Path = "/api/back-office/me",
                Method = HttpMethods.Get,
                Headers = { Cookie = $"{MockStaffIdentityCookie.CookieName}={admin.Id}" }
            }
        };

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        observed.Should().Be(admin);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("does-not-exist")]
    public async Task Invoke_WhenCookieMissingOrUnknown_ShouldNotAttachIdentity(string? cookieValue)
    {
        // Arrange
        MockStaffIdentity? observed = null;
        var middleware = new MockStaffIdentityMiddleware(ctx =>
            {
                observed = MockStaffIdentities.GetAttached(ctx);
                return Task.CompletedTask;
            }
        );
        var context = new DefaultHttpContext { Request = { Path = "/api/back-office/me", Method = HttpMethods.Get } };
        if (cookieValue is not null) context.Request.Headers.Cookie = $"{MockStaffIdentityCookie.CookieName}={cookieValue}";

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        observed.Should().BeNull();
    }

    [Fact]
    public async Task UseMockStaffIdentityWhenEnabled_WhenStaffSignInIsConfigured_ShouldNotRegisterTheMiddleware()
    {
        // Arrange: a configured staff identity file, even in the development environment — the
        // mock would otherwise intercept the login path the real sign-in maps.
        var (pipeline, context) = BuildPipeline(true);

        // Act
        await pipeline(context);

        // Assert: the request fell through to the terminal handler, so the mock selector never
        // redirected the login path to its picker.
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        context.Response.Headers.Location.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task UseMockStaffIdentityWhenEnabled_WhenNoProviderInDevelopment_ShouldRegisterTheMiddleware()
    {
        // Arrange
        var (pipeline, context) = BuildPipeline(false);

        // Act
        await pipeline(context);

        // Assert: the mock selector owns the login path and redirects to its picker.
        context.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        context.Response.Headers.Location.ToString().Should().Be("/login?returnPath=%2F");
    }

    /// <summary>
    ///     A minimal pipeline host — configuration (optionally with a fully configured OIDC provider), a development
    ///     environment, and a terminal handler — invoked on the login path, enough to observe whether
    ///     UseMockStaffIdentityWhenEnabled registered the mock selector.
    /// </summary>
    private static (RequestDelegate Pipeline, HttpContext Context) BuildPipeline(bool staffSignInConfigured)
    {
        var settings = new Dictionary<string, string?>
        {
            ["BackOffice:Host"] = "back-office.test.localhost",
            ["BackOffice:AdminsGroupId"] = "BackOfficeAdmins"
        };
        if (staffSignInConfigured)
        {
            settings["StaffIdentity:File"] = "staff-identity/test.yaml";
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IWebHostEnvironment>(new DevTestWebHostEnvironment());
        var provider = services.BuildServiceProvider();

        var app = new ApplicationBuilder(provider);
        app.UseMockStaffIdentityWhenEnabled();
        app.Run(_ => Task.CompletedTask);

        var context = new DefaultHttpContext
        {
            RequestServices = provider,
            Request = { Path = BackOfficeIdentityDefaults.LoginPath, Method = HttpMethods.Get }
        };

        return (app.Build(), context);
    }

    private sealed class DevTestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "BackOffice.Tests";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = "";

        public string EnvironmentName { get; set; } = Environments.Development;

        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
