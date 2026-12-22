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
///     A request that comes back declined is marked, for the authorization endpoint to refuse; one that comes back
///     approved is marked with the user who approved it.
/// </summary>
public sealed class ResumeAuthorizationRequest(AuthorizationRequestProtector requestProtector) : IOpenIddictServerHandler<ExtractAuthorizationRequestContext>
{
    public const string DeclinedItemKey = "AuthorizationServer.Declined";
    public const string ApprovedByItemKey = "AuthorizationServer.ApprovedBy";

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
        var approved = (string?)context.Request?.GetParameter(AuthorizationRequestProtector.ApprovedParameter);
        if (resume is null && declined is null && approved is null) return ValueTask.CompletedTask;

        var approval = approved is null ? null : requestProtector.UnprotectApproved(approved);
        var request = declined is not null ? requestProtector.UnprotectDeclined(declined) : approved is not null ? approval?.Request : requestProtector.Unprotect(resume!);
        if (request is null)
        {
            context.Reject(Errors.InvalidRequest, "The authorization request has expired. Start connecting the client again.");
            return ValueTask.CompletedTask;
        }

        if (declined is not null)
        {
            context.Transaction.GetHttpRequest()!.HttpContext.Items[DeclinedItemKey] = true;
        }

        if (declined is null && approval is not null)
        {
            context.Transaction.GetHttpRequest()!.HttpContext.Items[ApprovedByItemKey] = approval.Value.ApprovedBy;
        }

        context.Request = request;
        return ValueTask.CompletedTask;
    }
}
