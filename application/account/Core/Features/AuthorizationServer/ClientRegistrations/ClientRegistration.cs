using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.RateLimiting;
using Account.Features.AuthorizationServer.Domain;
using Account.Features.AuthorizationServer.Shared;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Account.Features.AuthorizationServer.ClientRegistrations;

/// <summary>
///     OAuth 2.0 Dynamic Client Registration (RFC 7591), for AI clients that have no metadata document: the client
///     posts its name and redirect URIs and gets a client id. Anyone can call it and nothing a client says about itself
///     is checked, so a registered client proves nothing: it is a known provider's client only when it can redirect
///     nowhere but to that provider's own callbacks (see <see cref="AiClientProviderCatalog" />), and otherwise counts
///     as an unverified client the user is asked about every time. Clients are public; no secret is ever issued.
/// </summary>
/// <remarks>
///     The client name is stored and shown as text, and no URL in the request is fetched.
/// </remarks>
public static class ClientRegistration
{
    public const string RegistrationPath = "/oauth/register";

    /// <summary>
    ///     The two errors RFC 7591 defines for a refused registration. OpenIddict has no registration endpoint, so it
    ///     has no names for them either.
    /// </summary>
    private const string InvalidRedirectUri = "invalid_redirect_uri";
    private const string InvalidClientMetadata = "invalid_client_metadata";

    private const int MaxRedirectUris = 10;
    private const int MaxRedirectUriLength = 2000;
    private const int MaxClientNameLength = 100;

    private static readonly string[] GrantTypesOffered = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];
    private static readonly string[] ResponseTypesOffered = [ResponseTypes.Code];

    public static async Task<IResult> RegisterAsync(
        HttpContext context,
        ClientRegistrationRateLimiter rateLimiter,
        IOpenIddictApplicationManager applicationManager,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        using var lease = rateLimiter.Acquire(context.Connection.RemoteIpAddress);
        if (!lease.IsAcquired)
        {
            if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                context.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
            }

            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var request = await ReadAsync(context.Request, cancellationToken);
        if (request is null)
        {
            return Refuse(InvalidClientMetadata, "The request must be a JSON object with the client's metadata.");
        }

        var redirectUris = (request.RedirectUris ?? []).Select(redirectUri => redirectUri?.Length <= MaxRedirectUriLength ? PublicClient.ParseRedirectUri(redirectUri) : null).ToArray();
        if (redirectUris.Length is 0 or > MaxRedirectUris || redirectUris.Any(redirectUri => redirectUri is null))
        {
            return Refuse(InvalidRedirectUri, $"Give one to {MaxRedirectUris} redirect URIs, each HTTPS, or HTTP on the user's own machine, without a fragment.");
        }

        if (request.TokenEndpointAuthMethod is not (null or ClientAuthenticationMethods.None))
        {
            return Refuse(InvalidClientMetadata, "Only public clients can register: token_endpoint_auth_method must be 'none'.");
        }

        if (request.GrantTypes is not null && (!request.GrantTypes.Contains(GrantTypes.AuthorizationCode) || request.GrantTypes.Except(GrantTypesOffered).Any()))
        {
            return Refuse(InvalidClientMetadata, "The grant types must be 'authorization_code', with or without 'refresh_token'.");
        }

        if (request.ResponseTypes?.Except(ResponseTypesOffered).Any() == true)
        {
            return Refuse(InvalidClientMetadata, "The only response type is 'code'.");
        }

        if (request.Scope?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Except(AuthorizationGrants.Scopes).Any() == true)
        {
            return Refuse(InvalidClientMetadata, $"The only scopes are '{string.Join("' and '", AuthorizationGrants.Scopes)}'.");
        }

        var clientName = request.ClientName?.Trim();
        if (clientName?.Length > MaxClientNameLength)
        {
            return Refuse(InvalidClientMetadata, $"The client name must be at most {MaxClientNameLength} characters.");
        }

        // A client without a name is called by where it redirects, which is what the consent page shows anyway.
        var registeredRedirectUris = redirectUris.OfType<Uri>().ToArray();
        var descriptor = PublicClient.CreateDescriptor(
            RegisteredClientId.NewId().Value, string.IsNullOrEmpty(clientName) ? registeredRedirectUris[0].Host : clientName, registeredRedirectUris
        );
        await applicationManager.CreateAsync(descriptor, cancellationToken);

        // Every client gets the same scopes whatever it asked for, so the response says which.
        context.Response.Headers.CacheControl = "no-store";
        var response = new ClientRegistrationResponse(
            descriptor.ClientId!,
            timeProvider.GetUtcNow().ToUnixTimeSeconds(),
            descriptor.DisplayName!,
            registeredRedirectUris.Select(redirectUri => redirectUri.OriginalString).ToArray(),
            GrantTypesOffered,
            ResponseTypesOffered,
            ClientAuthenticationMethods.None,
            string.Join(' ', AuthorizationGrants.Scopes)
        );
        return Results.Json(response, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<ClientRegistrationRequest?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType()) return null;

        try
        {
            return await request.ReadFromJsonAsync<ClientRegistrationRequest>(cancellationToken);
        }
        catch (JsonException)
        {
            // Anyone can post anything here: text that is not JSON, or a value of the wrong type.
            return null;
        }
    }

    private static IResult Refuse(string error, string description)
    {
        return Results.Json(new ClientRegistrationError(error, description), statusCode: StatusCodes.Status400BadRequest);
    }

    [UsedImplicitly]
    private sealed record ClientRegistrationRequest(
        [property: JsonPropertyName("client_name")]
        string? ClientName,
        [property: JsonPropertyName("redirect_uris")]
        string?[]? RedirectUris,
        [property: JsonPropertyName("token_endpoint_auth_method")]
        string? TokenEndpointAuthMethod,
        [property: JsonPropertyName("grant_types")]
        string[]? GrantTypes,
        [property: JsonPropertyName("response_types")]
        string[]? ResponseTypes,
        [property: JsonPropertyName("scope")] string? Scope
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ClientRegistrationResponse(
        [property: JsonPropertyName("client_id")]
        string ClientId,
        [property: JsonPropertyName("client_id_issued_at")]
        long ClientIdIssuedAt,
        [property: JsonPropertyName("client_name")]
        string ClientName,
        [property: JsonPropertyName("redirect_uris")]
        string[] RedirectUris,
        [property: JsonPropertyName("grant_types")]
        string[] GrantTypes,
        [property: JsonPropertyName("response_types")]
        string[] ResponseTypes,
        [property: JsonPropertyName("token_endpoint_auth_method")]
        string TokenEndpointAuthMethod,
        [property: JsonPropertyName("scope")] string Scope
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ClientRegistrationError(
        [property: JsonPropertyName("error")] string Error,
        [property: JsonPropertyName("error_description")]
        string ErrorDescription
    );
}

/// <summary>
///     Registration is open to anyone, so each address gets a fixed number of requests an hour, refused ones included.
///     An assistant that runs on its provider's servers registers for all its users from a few addresses, so the limit
///     leaves room for that; it is there to bound what one address can store, not to count users. An IPv6 address
///     counts by its /64 network, which is what one subscriber is given.
/// </summary>
/// <remarks>
///     The count is kept in memory, per replica: with several replicas an address gets that many times the limit.
/// </remarks>
public sealed class ClientRegistrationRateLimiter(int registrationsPerHour) : IDisposable
{
    public const string RegistrationsPerHourConfigurationKey = "AuthorizationServer:ClientRegistrationsPerHour";

    public const int DefaultRegistrationsPerHour = 100;

    private const int Ipv6NetworkPrefixLengthInBytes = 8;

    private readonly PartitionedRateLimiter<string> _rateLimiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions { PermitLimit = registrationsPerHour, Window = TimeSpan.FromHours(1) })
    );

    public void Dispose()
    {
        _rateLimiter.Dispose();
    }

    public RateLimitLease Acquire(IPAddress? address)
    {
        return _rateLimiter.AttemptAcquire(GetPartition(address));
    }

    private static string GetPartition(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) return address.MapToIPv4().ToString();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        return Convert.ToHexString(address.GetAddressBytes(), 0, Ipv6NetworkPrefixLengthInBytes);
    }
}
