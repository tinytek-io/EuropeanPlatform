using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Account.Features.AuthorizationServer;

/// <summary>
///     Sends a visitor who is not signed in to the sign-in page, which returns to the same authorization request once
///     the user has a session. Runs before the client is looked up, so an anonymous request never makes the server
///     fetch a client metadata document. OpenIddict handles the request before the authentication middleware has set
///     the user, so the user is authenticated here.
/// </summary>
public sealed class RequireSignedInUser : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<ValidateAuthorizationRequestContext>()
        .UseSingletonHandler<RequireSignedInUser>()
        .SetOrder(OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order - 1_000)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        var request = context.Transaction.GetHttpRequest() ?? throw new InvalidOperationException("The HTTP request cannot be retrieved.");
        if ((await request.HttpContext.AuthenticateAsync()).Succeeded) return;

        var returnPath = $"{request.Path}{request.QueryString}";
        request.HttpContext.Response.Redirect($"/login?returnPath={Uri.EscapeDataString(returnPath)}");
        context.HandleRequest();
    }
}
