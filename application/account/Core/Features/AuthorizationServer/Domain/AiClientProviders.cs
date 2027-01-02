using JetBrains.Annotations;
using NUlid;
using SharedKernel.StronglyTypedIds;

namespace Account.Features.AuthorizationServer.Domain;

[PublicAPI]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiClientProviderGroup
{
    Assistant,
    DeveloperTool,
    Other
}

/// <summary>
///     The id the registration endpoint gives a client that registers itself. It starts with the time of registration,
///     so registrations sort by age and one that was never used can be found and removed.
/// </summary>
[PublicAPI]
[IdPrefix("client")]
[JsonConverter(typeof(StronglyTypedIdJsonConverter<string, RegisteredClientId>))]
public sealed record RegisteredClientId(string Value) : StronglyTypedUlid<RegisteredClientId>(Value)
{
    /// <summary>The smallest id of a client registered at this time: every client registered earlier sorts before it.</summary>
    public static RegisteredClientId EarliestAt(DateTimeOffset registeredAt)
    {
        // A ULID is ten characters of time followed by sixteen random ones, in an alphabet where zero sorts first.
        return new RegisteredClientId($"client_{Ulid.NewUlid(registeredAt).ToString()[..10]}{new string('0', 16)}");
    }

    public override string ToString()
    {
        return Value;
    }
}

/// <summary>
///     An AI client provider an account owner can allow, recognised by what the provider controls and an impersonator
///     does not: the exact URLs of its published Client ID Metadata Documents, and, for a client that registered
///     itself, the provider's own web callbacks. A client name proves nothing, so it plays no part.
/// </summary>
public sealed record AiClientProvider(
    string Key,
    string Name,
    AiClientProviderGroup Group,
    IReadOnlyCollection<string> MetadataDocumentUrls,
    IReadOnlyCollection<string> RedirectUris
)
{
    public bool IsVerified => Group != AiClientProviderGroup.Other;

    /// <summary>
    ///     Whether an authorization code can only ever reach this provider: true for assistants, which redirect to
    ///     their own web callbacks. A developer tool redirects to the user's own machine, where any program can present
    ///     the same client id with its own PKCE challenge, so it is approved again every time (RFC 8252 §8.6).
    /// </summary>
    public bool CanReuseApproval => Group == AiClientProviderGroup.Assistant;

    /// <summary>
    ///     The name a client of this provider is shown under. A client that registered itself chose its own name. When
    ///     it is a verified provider's client, the provider's name is the one known to be true, so the name it chose is
    ///     never shown next to "verified".
    /// </summary>
    public string GetDisplayName(string clientId, string clientName)
    {
        return IsVerified && RegisteredClientId.TryParse(clientId, out _) ? Name : clientName;
    }
}

/// <summary>
///     The providers whose clients may connect. A Client ID Metadata Document is fetched only from a URL listed here,
///     so the authorization server never fetches an address an outside party chose. A developer tool is offered as
///     itself only in local development: in a deployed environment its document still resolves, but its clients count
///     as <see cref="Other" />, since an identity any program on the user's machine can borrow is not offered as
///     verified.
/// </summary>
public sealed class AiClientProviderCatalog(AiClientProvider[] providers, bool offerDeveloperTools)
{
    public static readonly AiClientProvider Claude = new(
        "claude", "Claude", AiClientProviderGroup.Assistant, ["https://claude.ai/oauth/mcp-oauth-client-metadata"], ["https://claude.ai/api/mcp/auth_callback", "https://claude.com/api/mcp/auth_callback"]
    );

    public static readonly AiClientProvider ChatGpt = new(
        "chatgpt", "ChatGPT", AiClientProviderGroup.Assistant, ["https://chatgpt.com/oauth/client.json"], ["https://chatgpt.com/connector_platform_oauth_redirect"]
    );

    public static readonly AiClientProvider ClaudeCode = new(
        "claude-code", "Claude Code", AiClientProviderGroup.DeveloperTool, ["https://claude.ai/oauth/claude-code-client-metadata"], []
    );

    public static readonly AiClientProvider Codex = new("codex", "Codex", AiClientProviderGroup.DeveloperTool, ["https://chatgpt.com/oauth/codex/client.json"], []);

    public static readonly AiClientProvider VisualStudioCode = new(
        "vscode", "Visual Studio Code", AiClientProviderGroup.DeveloperTool,
        ["https://vscode.dev/oauth/client-metadata.json", "https://insiders.vscode.dev/oauth/client-metadata.json"], []
    );

    public static readonly AiClientProvider Other = new("other", "Other AI assistants", AiClientProviderGroup.Other, [], []);

    /// <summary>The providers an account owner can choose from in this environment.</summary>
    public AiClientProvider[] Offered { get; } = providers.Where(provider => offerDeveloperTools || provider.Group != AiClientProviderGroup.DeveloperTool).ToArray();

    /// <summary>
    ///     Every URL a metadata document can be fetched from, in any environment. These are the only outside hosts the
    ///     authorization server contacts, so the deployed network policy has to allow each of them.
    /// </summary>
    public string[] MetadataDocumentUrls { get; } = providers.SelectMany(provider => provider.MetadataDocumentUrls).ToArray();

    public static AiClientProviderCatalog ForEnvironment(bool isRunningInCloud)
    {
        return new AiClientProviderCatalog([Claude, ChatGpt, ClaudeCode, Codex, VisualStudioCode, Other], !isRunningInCloud);
    }

    /// <summary>Whether a provider in the catalog publishes this metadata document: only these URLs are ever fetched.</summary>
    public bool IsListed(string clientId)
    {
        return FindByMetadataDocumentUrl(clientId) is not null;
    }

    /// <summary>
    ///     The provider a client belongs to. A client that registered itself is a provider's only when every address it
    ///     can be redirected to is one of that provider's own callbacks, compared exactly: then a code can only ever
    ///     reach the provider. Any other client, and a client of a provider that is not offered here, counts as
    ///     <see cref="Other" />.
    /// </summary>
    public AiClientProvider Identify(string clientId, IReadOnlyCollection<string> redirectUris)
    {
        var provider = FindByMetadataDocumentUrl(clientId) ?? FindByRedirectUris(clientId, redirectUris);
        return provider is not null && Offered.Contains(provider) ? provider : Other;
    }

    private AiClientProvider? FindByMetadataDocumentUrl(string clientId)
    {
        return providers.SingleOrDefault(provider => provider.MetadataDocumentUrls.Contains(clientId, StringComparer.Ordinal));
    }

    /// <summary>
    ///     Only a client the registration endpoint named is recognised this way: a metadata document URL that is not
    ///     listed never is, whatever it redirects to.
    /// </summary>
    private AiClientProvider? FindByRedirectUris(string clientId, IReadOnlyCollection<string> redirectUris)
    {
        if (!RegisteredClientId.TryParse(clientId, out _) || redirectUris.Count == 0) return null;
        return providers.FirstOrDefault(provider => redirectUris.All(redirectUri => provider.RedirectUris.Contains(redirectUri, StringComparer.Ordinal)));
    }
}
