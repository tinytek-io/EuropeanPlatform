using System.Security.Claims;
using Account.Features.AuthorizationServer;
using Account.Features.AuthorizationServer.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.McpServer;

/// <summary>
///     What the MCP endpoint accepts: an access token signed by the authorization server, issued by it, for this
///     endpoint as audience, not expired, and under a grant the user has not revoked. The grant is looked up on every
///     request, so revoking it stops the client at once instead of when the token expires. The platform's own tokens
///     are signed with another key and algorithm and fail here, as these tokens fail on the regular API.
/// </summary>
/// <remarks>
///     A refused request is answered the way MCP clients expect: where the resource's metadata is and which scope to
///     ask for.
/// </remarks>
public sealed class McpTokenValidation(IConfiguration configuration, IOptionsMonitor<OpenIddictServerOptions> authorizationServerOptions)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    private const string AccessTokenType = "at+jwt";

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != TenantUserMcpServer.AuthenticationScheme) return;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidTypes = [AccessTokenType],
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidIssuer = TenantUserAuthorizationServer.GetIssuer(configuration),
            ValidAudience = TenantUserAuthorizationServer.GetMcpResource(configuration).AbsoluteUri,
            // Resolved per token, so the signing key is only needed once a token arrives.
            IssuerSigningKeyResolver = (_, _, _, _) => authorizationServerOptions.CurrentValue.SigningCredentials.Select(credentials => credentials.Key),
            ClockSkew = TimeSpan.FromSeconds(5)
        };

        options.Events = new JwtBearerEvents { OnTokenValidated = RequireValidGrant, OnChallenge = Challenge, OnForbidden = RefuseInsufficientScope };
    }

    public void Configure(JwtBearerOptions options)
    {
        Configure(Options.DefaultName, options);
    }

    public static bool HasScope(ClaimsPrincipal user, string scope)
    {
        return user.FindAll(Claims.Scope).SelectMany(claim => claim.Value.Split(' ')).Contains(scope);
    }

    private static async Task RequireValidGrant(TokenValidatedContext context)
    {
        var authorizationGrants = context.HttpContext.RequestServices.GetRequiredService<AuthorizationGrants>();
        var authorizationId = context.Principal?.FindFirstValue(Claims.Private.AuthorizationId);
        if (authorizationId is null || !await authorizationGrants.IsValidAsync(authorizationId, context.HttpContext.RequestAborted))
        {
            context.Fail("The user has disconnected the client.");
        }
    }

    private Task Challenge(JwtBearerChallengeContext context)
    {
        // Nothing is said about why a token was refused; a request without a token gets no error at all (RFC 6750).
        var error = context.AuthenticateFailure is null ? "" : ", error=\"invalid_token\", error_description=\"The access token is invalid or has expired.\"";
        context.HandleResponse();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = $"{Schemes.Bearer} {DescribeResource()}{error}";
        return Task.CompletedTask;
    }

    private Task RefuseInsufficientScope(ForbiddenContext context)
    {
        context.Response.Headers.WWWAuthenticate = $"{Schemes.Bearer} error=\"insufficient_scope\", {DescribeResource()}";
        return Task.CompletedTask;
    }

    private string DescribeResource()
    {
        return $"resource_metadata=\"{TenantUserMcpServer.GetProtectedResourceMetadataUrl(configuration)}\", scope=\"{TenantUserAuthorizationServer.McpScope}\"";
    }
}
