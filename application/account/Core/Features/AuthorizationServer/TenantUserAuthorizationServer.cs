using System.Security.Claims;
using System.Security.Cryptography;
using Account.Database;
using Account.Features.AuthorizationServer.ClientIdMetadataDocuments;
using Account.Features.AuthorizationServer.ClientRegistrations;
using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using Account.Features.Tenants.Domain;
using Account.Features.Users.Domain;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using SharedKernel.Configuration;
using SharedKernel.Domain;
using SharedKernel.SinglePageApp;
using SharedKernel.Telemetry;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.AuthorizationServer;

/// <summary>
///     The OAuth 2.1 authorization server for tenant users, on OpenIddict: AI clients (MCP clients) get tokens to act
///     for a signed-in user in one tenant. Clients are public and identify themselves with a metadata document URL, or
///     register themselves when they have none; the flow is the authorization code flow with PKCE, with rotating
///     refresh tokens. Access tokens are RS256 JWTs for the MCP endpoint only, signed with a key of their own, so the
///     regular API (which validates the platform's HMAC tokens) never accepts one.
/// </summary>
/// <remarks>
///     Codes and refresh tokens are protected with the shared Data Protection keys, so any replica redeems them.
/// </remarks>
public static class TenantUserAuthorizationServer
{
    public const string McpScope = "mcp";

    public const string AuthorizePath = "/oauth/authorize";

    public const string TokenPath = "/oauth/token";

    /// <summary>The page in the account app where the user allows or declines a client.</summary>
    public const string ConsentPagePath = "/consent";

    /// <summary>The path of the MCP endpoint: with the public URL in front, the only audience tokens are issued for.</summary>
    public const string McpResourcePath = "/mcp";

    public const string TenantIdClaim = "tenant_id";

    /// <summary>The RSA private key (PKCS#8 PEM) that signs access tokens.</summary>
    public const string SigningKeyConfigurationKey = "AuthorizationServer:SigningKeyPem";

    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(90);

    public static IServiceCollection AddTenantUserAuthorizationServer(this IServiceCollection services)
    {
        // An HttpClient of its own instead of one from IHttpClientFactory, whose defaults add the platform's shared
        // circuit breaker: one client's unreachable host must not stop every other client's document from being
        // fetched. A failed fetch refuses that one authorization and nothing else.
        services.AddKeyedSingleton<HttpMessageHandler>(ClientIdMetadataDocumentClient.HttpMessageHandlerKey, (_, _) => PublicInternetConnection.CreateHandler());
        services.AddSingleton(provider => new ClientIdMetadataDocumentClient(
                new HttpClient(provider.GetRequiredKeyedService<HttpMessageHandler>(ClientIdMetadataDocumentClient.HttpMessageHandlerKey))
                {
                    Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = ClientIdMetadataDocumentClient.MaxDocumentSizeInBytes
                },
                provider.GetRequiredService<IMemoryCache>(),
                provider.GetRequiredService<ILogger<ClientIdMetadataDocumentClient>>()
            )
        );

        services.AddSingleton(provider => new ClientRegistrationRateLimiter(
                provider.GetRequiredService<IConfiguration>().GetValue(ClientRegistrationRateLimiter.RegistrationsPerHourConfigurationKey, ClientRegistrationRateLimiter.DefaultRegistrationsPerHour)
            )
        );

        services.AddOpenIddict()
            .AddServer(options =>
                {
                    options.SetAuthorizationEndpointUris(AuthorizePath[1..]).SetTokenEndpointUris(TokenPath[1..]);

                    options.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().RequireProofKeyForCodeExchange();
                    options.Configure(serverOptions => serverOptions.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));

                    options.RegisterScopes(McpScope, Scopes.OfflineAccess);

                    // There is one resource, checked against every request, so clients need no permission for it.
                    options.IgnoreResourcePermissions();

                    // A refresh token works once; using an old one again revokes the whole grant. No leeway for a
                    // client that retries, since a stolen token would get the same leeway.
                    options.SetAccessTokenLifetime(AccessTokenLifetime).SetRefreshTokenLifetime(RefreshTokenLifetime);
                    options.SetRefreshTokenReuseLeeway(TimeSpan.Zero);

                    // Access tokens are plain signed JWTs the MCP endpoint validates by signature and audience.
                    // OpenIddict still needs an encryption key to start; nothing is encrypted with it.
                    options.UseDataProtection().PreferDefaultAccessTokenFormat();
                    options.DisableAccessTokenEncryption();
                    options.AddEphemeralEncryptionKey();

                    options.AddEventHandler(ResumeAuthorizationRequest.Descriptor);
                    options.AddEventHandler(RequireSignedInUser.Descriptor);
                    options.AddEventHandler(RegisterClientFromMetadataDocument.Descriptor);
                    options.AddEventHandler(AdvertiseClientIdMetadataDocumentSupport.Descriptor);

                    options.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
                }
            );

        // Deferred to first use, so a process that serves nothing (the build-time OpenAPI generator) never needs the
        // signing key, and every configuration source (Secret Manager, a test host's) is in place.
        services.AddOptions<OpenIddictServerOptions>().Configure<IConfiguration>((options, configuration) =>
            {
                options.Issuer = new Uri(GetIssuer(configuration));
                options.Resources.Add(GetMcpResource(configuration));
                options.SigningCredentials.Add(new SigningCredentials(LoadSigningKey(configuration), SecurityAlgorithms.RsaSha256));
            }
        );

        return services;
    }

    /// <summary>
    ///     What the consent commands and queries need. They live in the shared assembly, so every host that registers
    ///     its handlers (the API and the workers) must be able to construct them, not only the one serving OAuth.
    /// </summary>
    public static IServiceCollection AddAuthorizationGrants(this IServiceCollection services)
    {
        services.AddOpenIddict().AddCore(options => options.UseEntityFrameworkCore().UseDbContext<AccountDbContext>());

        return services
            .AddSingleton(AiClientProviderCatalog.ForEnvironment(SharedInfrastructureConfiguration.IsRunningInCloud))
            .AddSingleton<AuthorizationRequestProtector>()
            .AddScoped<AiClientProviderLookup>()
            .AddScoped<UnusedClientRegistrations>()
            .AddScoped<ClientConnections>()
            .AddScoped<StaleAuthorizationRecords>()
            .AddScoped<AuthorizationGrants>();
    }

    public static IEndpointRouteBuilder MapTenantUserAuthorizationServerEndpoints(this IEndpointRouteBuilder routes, string appHost)
    {
        routes.MapMethods(AuthorizePath, [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync).RequireHost(appHost).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();
        routes.MapPost(TokenPath, ExchangeAsync).RequireHost(appHost).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();
        routes.MapPost(ClientRegistration.RegistrationPath, ClientRegistration.RegisterAsync).RequireHost(appHost).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();
        return routes;
    }

    /// <summary>The MCP endpoint's canonical URL: the "resource" clients ask tokens for, and the audience of every token.</summary>
    public static Uri GetMcpResource(IConfiguration configuration)
    {
        return new Uri(GetPublicUrl(configuration) + McpResourcePath);
    }

    /// <summary>The issuer exactly as it is written in tokens and metadata: the public URL with a trailing slash.</summary>
    public static string GetIssuer(IConfiguration configuration)
    {
        return new Uri(GetPublicUrl(configuration)).AbsoluteUri;
    }

    private static string GetPublicUrl(IConfiguration configuration)
    {
        var publicUrl = Environment.GetEnvironmentVariable(SinglePageAppConfiguration.PublicUrlKey) ?? $"https://{configuration["Hostnames:App"]}";
        return publicUrl.TrimEnd('/');
    }

    /// <summary>
    ///     Only a signed-in user gets here: RequireSignedInUser sends everyone else to the sign-in page first. Nothing
    ///     is issued unless the account allows the client's provider and the user has allowed the client on the consent
    ///     page. Everything else goes to the consent page, which also says when the account does not allow the client.
    /// </summary>
    /// <remarks>
    ///     An approval is remembered only for a provider whose clients can reuse it; any other client is asked about
    ///     every time, and gets through only on the approval the same user has just given, which lasts a minute.
    /// </remarks>
    private static async Task<IResult> AuthorizeAsync(
        HttpContext context,
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        AuthorizationGrants authorizationGrants,
        AiClientProviderLookup providerLookup,
        AuthorizationRequestProtector requestProtector,
        IConfiguration configuration,
        CancellationToken cancellationToken
    )
    {
        if (context.Items.ContainsKey(ResumeAuthorizationRequest.DeclinedItemKey))
        {
            return Refuse(Errors.AccessDenied, "The user declined the request.");
        }

        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OAuth request cannot be retrieved.");
        var user = await userRepository.GetLoggedInUserAsync(cancellationToken);
        var tenant = await tenantRepository.GetCurrentTenantAsync(cancellationToken);
        var provider = await providerLookup.IdentifyAsync(request.ClientId!, cancellationToken);
        var authorizationId = await authorizationGrants.FindIdAsync(user.Id, request.ClientId!, cancellationToken);
        var hasJustApproved = context.Items[ResumeAuthorizationRequest.ApprovedByItemKey] as string == user.Id.ToString();
        if (authorizationId is null || tenant?.Allows(provider) != true || !(provider.CanReuseApproval || hasJustApproved))
        {
            return Results.Redirect($"{ConsentPagePath}?request={requestProtector.ProtectForConsent(request)}");
        }

        return Results.SignIn(CreatePrincipal(user, authorizationId, configuration), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> ExchangeAsync(
        HttpContext context,
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        AiClientProviderLookup providerLookup,
        TelemetryClient telemetryClient,
        IConfiguration configuration,
        CancellationToken cancellationToken
    )
    {
        // The code or refresh token is valid (OpenIddict checked it, its client, and PKCE); the user is looked up
        // again, so a deleted user gets no tokens, and a changed role is in the next access token.
        var grant = (await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)).Principal;
        var user = UserId.TryParse(grant?.GetClaim(Claims.Subject), out var userId)
            ? await userRepository.GetByIdUnfilteredAsync(userId, cancellationToken)
            : null;
        var authorizationId = grant?.GetAuthorizationId();
        if (grant is null || authorizationId is null || user is null || user.TenantId.ToString() != grant.GetClaim(TenantIdClaim))
        {
            return Refuse(Errors.InvalidGrant, "The user can no longer sign in.");
        }

        // The account's owner may have stopped allowing the client's provider since the user allowed the client.
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OAuth request cannot be retrieved.");
        var tenant = await tenantRepository.GetByIdUnfilteredAsync(user.TenantId, cancellationToken);
        var provider = await providerLookup.IdentifyAsync(request.ClientId!, cancellationToken);
        if (tenant?.Allows(provider) != true)
        {
            return Refuse(Errors.InvalidGrant, "The account no longer allows this client to connect.");
        }

        // Only the provider is recorded: which kind of client connects and how often it comes back, never who.
        TelemetryEvent tokenEvent = request.IsRefreshTokenGrantType() ? new AuthorizationTokenRefreshed(provider.Key) : new AuthorizationTokenIssued(provider.Key);
        telemetryClient.TrackEvent(tokenEvent.GetType().Name, tokenEvent.Properties);

        return Results.SignIn(CreatePrincipal(user, authorizationId, configuration), authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static IResult Refuse(string error, string description)
    {
        var properties = new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error, [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
        }
        );
        return Results.Forbid(properties, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>
    ///     What a token says: the user, the tenant they act in, and their role there. Every token is for the MCP
    ///     endpoint, whether or not the client named it, so none is ever issued without an audience. A refresh token is
    ///     always granted too: clients rarely ask for one, and without it the user signs in again every five minutes.
    /// </summary>
    private static ClaimsPrincipal CreatePrincipal(User user, string authorizationId, IConfiguration configuration)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString())
            .SetClaim(TenantIdClaim, user.TenantId.ToString())
            .SetClaim(Claims.Role, user.Role.ToString());

        identity.SetScopes(AuthorizationGrants.Scopes);
        identity.SetAuthorizationId(authorizationId);
        identity.SetResources(GetMcpResource(configuration).AbsoluteUri);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>
    ///     Deployed environments sign with the key every replica shares. Local development, which has none, signs with
    ///     a key that lives as long as the process.
    /// </summary>
    private static RsaSecurityKey LoadSigningKey(IConfiguration configuration)
    {
        var rsa = RSA.Create(2048);
        var pem = configuration[SigningKeyConfigurationKey];
        if (!string.IsNullOrWhiteSpace(pem))
        {
            rsa.ImportFromPem(pem);
        }
        else if (SharedInfrastructureConfiguration.IsRunningInCloud)
        {
            throw new InvalidOperationException($"'{SigningKeyConfigurationKey}' is required: the authorization server signs access tokens with it.");
        }

        var modulus = rsa.ExportParameters(false).Modulus!;
        return new RsaSecurityKey(rsa) { KeyId = Base64UrlEncoder.Encode(SHA256.HashData(modulus))[..16] };
    }
}
