using System.Net;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharedKernel.OpenIdConnect;

namespace BackOffice.Authentication.MockSignIn;

public sealed class MockStaffIdentityMiddleware(RequestDelegate next)
{
    private const string MockLoginPath = "/login";

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var method = context.Request.Method;

        if (HttpMethods.IsGet(method) && path.Equals(BackOfficeIdentityDefaults.LoginPath, StringComparison.OrdinalIgnoreCase))
        {
            RedirectToMockLoginPage(context);
            return;
        }

        if (HttpMethods.IsGet(method) && path.Equals(BackOfficeIdentityDefaults.CallbackPath, StringComparison.OrdinalIgnoreCase))
        {
            HandleCallback(context);
            return;
        }

        if (HttpMethods.IsGet(method) && path.Equals(BackOfficeIdentityDefaults.LogoutPath, StringComparison.OrdinalIgnoreCase))
        {
            HandleLogout(context);
            return;
        }

        AttachCookieIdentity(context);
        await next(context);
    }

    private static void AttachCookieIdentity(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(MockStaffIdentityCookie.CookieName, out var identityId)) return;
        var identity = MockStaffIdentities.Find(identityId);
        if (identity is null) return;

        MockStaffIdentities.Attach(context, identity);
    }

    private static void RedirectToMockLoginPage(HttpContext context)
    {
        var redirect = context.Request.Query["post_login_redirect_uri"].ToString();
        if (string.IsNullOrEmpty(redirect) || !ReturnPathHelper.IsValidRelativePath(redirect)) redirect = "/";

        // Belt-and-suspenders: if the post-login target is itself the picker, send the user home after
        // sign-in to prevent a feedback loop if some upstream component starts gating the picker again.
        if (redirect.Equals(MockLoginPath, StringComparison.OrdinalIgnoreCase) ||
            redirect.StartsWith($"{MockLoginPath}?", StringComparison.OrdinalIgnoreCase) ||
            redirect.StartsWith($"{MockLoginPath}/", StringComparison.OrdinalIgnoreCase))
        {
            redirect = "/";
        }

        context.Response.Redirect($"{MockLoginPath}?returnPath={UrlEncoder.Default.Encode(redirect)}");
    }

    private static void HandleCallback(HttpContext context)
    {
        var identityId = context.Request.Query["identity"].ToString();
        var redirect = SafeRelativeRedirect(context.Request.Query["post_login_redirect_uri"].ToString());

        var identity = MockStaffIdentities.Find(identityId);
        if (identity is null)
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
            return;
        }

        context.Response.Cookies.Append(MockStaffIdentityCookie.CookieName, identity.Id, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        }
        );
        context.Response.Redirect(redirect);
    }

    private static void HandleLogout(HttpContext context)
    {
        context.Response.Cookies.Delete(MockStaffIdentityCookie.CookieName, new CookieOptions { Secure = true, Path = "/" });
        var redirect = SafeRelativeRedirect(context.Request.Query["post_logout_redirect_uri"].ToString());
        context.Response.Redirect(redirect);
    }

    /// <summary>
    ///     Returns a guaranteed safe in-app redirect target. Anything that is not a single-leading-slash relative path
    ///     (rejecting protocol-relative "//", schemes, traversal, backslashes, etc.) falls back to "/", so the redirect
    ///     callers below cannot send the browser to an attacker-controlled URL.
    /// </summary>
    private static string SafeRelativeRedirect(string candidate)
    {
        if (string.IsNullOrEmpty(candidate)) return "/";
        if (!candidate.StartsWith('/')) return "/";
        if (candidate.StartsWith("//", StringComparison.Ordinal)) return "/";
        if (!ReturnPathHelper.IsValidRelativePath(candidate)) return "/";
        return candidate;
    }
}

public static class MockStaffIdentityMiddlewareExtensions
{
    /// <summary>
    ///     The single decision for whether the mock identity selector is active. The real staff sign-in (a configured
    ///     staff identity file) always wins: the mock would otherwise intercept the login path, offering a bypass
    ///     around the real sign-in. Otherwise it is on during local development, and MockStaffIdentity:Enabled turns it
    ///     on explicitly for other environments; it must NEVER be enabled in production.
    /// </summary>
    public static bool IsMockStaffIdentityEnabled(IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration.IsStaffSignInEnabled()) return false;
        return environment.IsDevelopment() || configuration.GetSection("MockStaffIdentity:Enabled").Get<bool>();
    }

    extension(IApplicationBuilder app)
    {
        public IApplicationBuilder UseMockStaffIdentityWhenEnabled()
        {
            var configuration = app.ApplicationServices.GetRequiredService<IConfiguration>();
            var environment = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>();
            return IsMockStaffIdentityEnabled(configuration, environment) ? app.UseMiddleware<MockStaffIdentityMiddleware>() : app;
        }
    }
}
