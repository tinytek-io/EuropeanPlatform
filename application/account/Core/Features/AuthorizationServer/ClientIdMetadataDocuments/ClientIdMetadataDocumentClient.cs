using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Account.Features.AuthorizationServer.Shared;
using Microsoft.Extensions.Caching.Memory;

namespace Account.Features.AuthorizationServer.ClientIdMetadataDocuments;

/// <summary>What the authorization server needs from a client's metadata document.</summary>
public sealed record ClientIdMetadataDocument(string ClientId, string ClientName, Uri[] RedirectUris);

/// <summary>
///     Fetches and validates Client ID Metadata Documents: an MCP client identifies itself with an HTTPS URL, and the
///     JSON document at that URL names the client and lists where it may be redirected. Nobody registers these
///     clients, so the document is all that is known about one, and the URL is the caller's choice: the HTTP client
///     behind this must only reach the public internet (see <see cref="PublicInternetConnection" />).
/// </summary>
public sealed class ClientIdMetadataDocumentClient(HttpClient httpClient, IMemoryCache memoryCache, ILogger<ClientIdMetadataDocumentClient> logger)
{
    public const int MaxDocumentSizeInBytes = 64 * 1024;

    /// <summary>The service key of the handler documents are fetched through, so a test host can replace the internet.</summary>
    public const string HttpMessageHandlerKey = "client-id-metadata-document";

    private static readonly TimeSpan MinimumCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaximumCacheDuration = TimeSpan.FromHours(24);

    /// <summary>
    ///     A client id is a metadata document URL when it is an HTTPS URL with a path and no fragment or credentials,
    ///     written in its canonical form (so two spellings can never name the same client).
    /// </summary>
    public static bool IsMetadataDocumentUrl(string? clientId)
    {
        return Uri.TryCreate(clientId, UriKind.Absolute, out var url)
               && url.Scheme == Uri.UriSchemeHttps
               && url.AbsolutePath != "/"
               && url.Fragment.Length == 0
               && url.UserInfo.Length == 0
               && url.AbsoluteUri == clientId;
    }

    /// <summary>The validated document for the client id, or null when it cannot be fetched or is not valid.</summary>
    public async Task<ClientIdMetadataDocument?> GetAsync(string clientId, CancellationToken cancellationToken)
    {
        if (memoryCache.TryGetValue<ClientIdMetadataDocument>(CacheKey(clientId), out var cachedDocument))
        {
            return cachedDocument;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, clientId);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                logger.LogInformation("Client metadata document at {ClientId} returned {StatusCode}", clientId, (int)response.StatusCode);
                return null;
            }

            var content = await response.Content.ReadFromJsonAsync<DocumentContent>(cancellationToken);
            var document = Validate(clientId, content);
            if (document is null)
            {
                logger.LogInformation("Client metadata document at {ClientId} is not valid", clientId);
                return null;
            }

            memoryCache.Set(CacheKey(clientId), document, GetCacheDuration(response.Headers.CacheControl));
            return document;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // The document lives on a server we know nothing about: unreachable, too slow, too large, not JSON.
            logger.LogInformation(exception, "Client metadata document at {ClientId} could not be read", clientId);
            return null;
        }
    }

    private static ClientIdMetadataDocument? Validate(string clientId, DocumentContent? content)
    {
        // The document must claim the URL it was fetched from, or anyone could host a copy of another client's.
        if (content is null || !string.Equals(content.ClientId, clientId, StringComparison.Ordinal)) return null;
        if (string.IsNullOrWhiteSpace(content.ClientName)) return null;

        // Clients are public: one that can only authenticate with a secret or a key cannot be served. A document may
        // prefer another method and still list "none" among the ones it supports; the server metadata offers only
        // "none", so that is the one such a client uses here.
        var canBePublic = content.TokenEndpointAuthMethod is null or "none" || content.TokenEndpointAuthMethodsSupported?.Contains("none") == true;
        if (!canBePublic) return null;

        var redirectUris = (content.RedirectUris ?? []).Select(PublicClient.ParseRedirectUri).OfType<Uri>().ToArray();
        return redirectUris.Length == 0 ? null : new ClientIdMetadataDocument(clientId, content.ClientName.Trim(), redirectUris);
    }

    private static TimeSpan GetCacheDuration(CacheControlHeaderValue? cacheControl)
    {
        if (cacheControl is null) return DefaultCacheDuration;
        if (cacheControl.NoStore || cacheControl.NoCache) return MinimumCacheDuration;
        var maxAge = cacheControl.MaxAge ?? DefaultCacheDuration;
        return maxAge < MinimumCacheDuration ? MinimumCacheDuration : maxAge > MaximumCacheDuration ? MaximumCacheDuration : maxAge;
    }

    private static string CacheKey(string clientId)
    {
        return $"client-id-metadata-document:{clientId}";
    }

    private sealed record DocumentContent(
        [property: JsonPropertyName("client_id")]
        string? ClientId,
        [property: JsonPropertyName("client_name")]
        string? ClientName,
        [property: JsonPropertyName("redirect_uris")]
        string?[]? RedirectUris,
        [property: JsonPropertyName("token_endpoint_auth_method")]
        string? TokenEndpointAuthMethod,
        [property: JsonPropertyName("token_endpoint_auth_methods_supported")]
        string?[]? TokenEndpointAuthMethodsSupported
    );
}
