using Account.Features.AuthorizationServer.Shared;
using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Account.Features.AuthorizationServer;

/// <summary>
///     Restores an authorization request that comes back from the sign-in or consent page as a protected value, as
///     soon as the request is read, so everything after validates the original request as if it had just arrived.
///     A request that comes back declined is marked, for the authorization endpoint to refuse.
/// </summary>
public sealed class ResumeAuthorizationRequest(AuthorizationRequestProtector requestProtector) : IOpenIddictServerHandler<ExtractAuthorizationRequestContext>
{
    public const string DeclinedItemKey = "AuthorizationServer.Declined";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor
        .CreateBuilder<ExtractAuthorizationRequestContext>()
        .UseSingletonHandler<ResumeAuthorizationRequest>()
        .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<ExtractAuthorizationRequestContext>.Descriptor.Order + 1_000)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public ValueTask HandleAsync(ExtractAuthorizationRequestContext context)
    {
        var resume = (string?)context.Request?.GetParameter(AuthorizationRequestProtector.ResumeParameter);
        var declined = (string?)context.Request?.GetParameter(AuthorizationRequestProtector.DeclinedParameter);
        if (resume is null && declined is null) return ValueTask.CompletedTask;

        var request = declined is not null ? requestProtector.UnprotectDeclined(declined) : requestProtector.Unprotect(resume!);
        if (request is null)
        {
            context.Reject(Errors.InvalidRequest, "The authorization request has expired. Start connecting the client again.");
            return ValueTask.CompletedTask;
        }

        if (declined is not null)
        {
            context.Transaction.GetHttpRequest()!.HttpContext.Items[DeclinedItemKey] = true;
        }

        context.Request = request;
        return ValueTask.CompletedTask;
    }
}
