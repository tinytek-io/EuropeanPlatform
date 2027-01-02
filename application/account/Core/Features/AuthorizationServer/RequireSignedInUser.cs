using Account.Features.AuthorizationServer.Shared;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Server;
using SharedKernel.Telemetry;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Account.Features.AuthorizationServer;

/// <summary>
///     Sends a visitor who is not signed in to the sign-in page, which returns to the same authorization request once
///     the user has a session. The request travels as a protected value, since the sign-in page only returns to a plain
///     path. Runs before the client is looked up, so an anonymous request never makes the server fetch a client
///     metadata document.
/// </summary>
/// <remarks>
///     OpenIddict handles the request before the authentication middleware has set the user, so the user is
///     authenticated here.
/// </remarks>
public sealed class RequireSignedInUser(AuthorizationRequestProtector requestProtector) : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<ValidateAuthorizationRequestContext>()
        .UseSingletonHandler<RequireSignedInUser>()
        .SetOrder(OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order - 1_000)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        var httpContext = context.Transaction.GetHttpRequest()?.HttpContext ?? throw new InvalidOperationException("The HTTP request cannot be retrieved.");
        if ((await httpContext.AuthenticateAsync()).Succeeded) return;

        // A request the user declined stays declined through sign-in, when the session ended before the decline arrived.
        var isDeclined = httpContext.Items.ContainsKey(ResumeAuthorizationRequest.DeclinedItemKey);
        var carriedRequest = isDeclined
            ? $"{AuthorizationRequestProtector.DeclinedParameter}={requestProtector.ProtectDeclined(context.Request)}"
            : $"{AuthorizationRequestProtector.ResumeParameter}={requestProtector.Protect(context.Request)}";
        var returnPath = $"{TenantUserAuthorizationServer.AuthorizePath}?{carriedRequest}";
        httpContext.Response.Redirect($"/login?returnPath={Uri.EscapeDataString(returnPath)}");

        var signInRequired = new AuthorizationSignInRequired();
        httpContext.RequestServices.GetRequiredService<TelemetryClient>().TrackEvent(nameof(AuthorizationSignInRequired), signInRequired.Properties);
        context.HandleRequest();
    }
}
