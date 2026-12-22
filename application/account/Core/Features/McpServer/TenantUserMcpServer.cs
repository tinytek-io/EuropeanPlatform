using Account.Features.AuthorizationServer;
using Account.Features.McpServer.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SharedKernel.Platform;

namespace Account.Features.McpServer;

/// <summary>
///     The MCP endpoint for tenant users: an OAuth 2.1 protected resource that AI clients call with a token from
///     <see cref="TenantUserAuthorizationServer" />. It answers each request on its own (no sessions), so any replica
///     serves any request. A client that arrives without a token is told where the resource's metadata is, which
///     names the authorization server, so it can connect knowing only this endpoint's URL.
/// </summary>
public static class TenantUserMcpServer
{
    /// <summary>Validates tokens from the authorization server only; no other scheme is accepted on the endpoint.</summary>
    public const string AuthenticationScheme = "McpBearer";

    public const string AuthorizationPolicy = "McpEndpoint";

    /// <summary>RFC 9728: the well-known path with the resource's own path after it.</summary>
    public const string ProtectedResourceMetadataPath = "/.well-known/oauth-protected-resource" + TenantUserAuthorizationServer.McpResourcePath;

    public static IServiceCollection AddTenantUserMcpServer(this IServiceCollection services)
    {
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, McpTokenValidation>();
        services.AddAuthentication().AddJwtBearer(AuthenticationScheme, _ => { });
        services.AddAuthorizationBuilder().AddPolicy(AuthorizationPolicy, policy =>
            {
                policy.AuthenticationSchemes = [AuthenticationScheme];
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => McpTokenValidation.HasScope(context.User, TenantUserAuthorizationServer.McpScope));
            }
        );

        services.AddMcpServer(options => options.ServerInfo = new Implementation { Name = Settings.Current.Branding.ProductName, Version = "1.0.0" })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<WhoAmITool>();

        return services;
    }

    public static IEndpointRouteBuilder MapTenantUserMcpServerEndpoints(this WebApplication app, string appHost)
    {
        var tools = app.Services.GetServices<McpServerTool>().ToArray();
        McpToolParameters.RefuseIdentityParameters(tools);
        McpToolSchemas.PublishOneTypePerSchema(tools);

        app.MapMcp(TenantUserAuthorizationServer.McpResourcePath)
            .RequireHost(appHost)
            .RequireAuthorization(AuthorizationPolicy)
            .DisableAntiforgery()
            .ExcludeFromDescription();

        // The transport only takes POST. Without these, GET and DELETE would be answered by the single-page app.
        app.MapMethods(TenantUserAuthorizationServer.McpResourcePath, [HttpMethods.Get, HttpMethods.Delete], RefuseMethod)
            .RequireHost(appHost).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();

        app.MapGet(ProtectedResourceMetadataPath, DescribeProtectedResource).RequireHost(appHost).AllowAnonymous().ExcludeFromDescription();

        return app;
    }

    public static string GetProtectedResourceMetadataUrl(IConfiguration configuration)
    {
        return TenantUserAuthorizationServer.GetIssuer(configuration).TrimEnd('/') + ProtectedResourceMetadataPath;
    }

    private static IResult RefuseMethod(HttpContext context)
    {
        context.Response.Headers.Allow = HttpMethods.Post;
        return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
    }

    // The refresh scope is left out: it says nothing about what a client may do with the resource.
    private static IResult DescribeProtectedResource(IConfiguration configuration)
    {
        return Results.Json(new
            {
                resource = TenantUserAuthorizationServer.GetMcpResource(configuration).AbsoluteUri,
                authorization_servers = new[] { TenantUserAuthorizationServer.GetIssuer(configuration) },
                scopes_supported = new[] { TenantUserAuthorizationServer.McpScope },
                bearer_methods_supported = new[] { "header" },
                resource_name = Settings.Current.Branding.ProductName
            }
        );
    }
}
