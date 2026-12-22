using JetBrains.Annotations;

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
///     An AI client provider an account owner can allow, recognised by what the provider controls and an impersonator
///     does not: the exact URLs of its published Client ID Metadata Documents.
/// </summary>
public sealed record AiClientProvider(string Key, string Name, AiClientProviderGroup Group, IReadOnlyCollection<string> MetadataDocumentUrls)
{
    public bool IsVerified => Group != AiClientProviderGroup.Other;

    /// <summary>
    ///     Whether an authorization code can only ever reach this provider: true for assistants, which redirect to
    ///     their own web callbacks. A developer tool redirects to the user's own machine, where any program can present
    ///     the same client id with its own PKCE challenge, so it is approved again every time (RFC 8252 §8.6).
    /// </summary>
    public bool CanReuseApproval => Group == AiClientProviderGroup.Assistant;
}

/// <summary>
///     The providers whose clients may connect. A Client ID Metadata Document is fetched only from a URL listed here, so
///     the authorization server never fetches an address an outside party chose. A developer tool is offered as itself
///     only in local development: in a deployed environment its document still resolves, but its clients count as
///     <see cref="Other" />, since an identity any program on the user's machine can borrow is not offered as verified.
/// </summary>
public sealed class AiClientProviderCatalog(AiClientProvider[] providers, bool offerDeveloperTools)
{
    public static readonly AiClientProvider Claude = new("claude", "Claude", AiClientProviderGroup.Assistant, ["https://claude.ai/oauth/mcp-oauth-client-metadata"]);

    public static readonly AiClientProvider ClaudeCode = new(
        "claude-code", "Claude Code", AiClientProviderGroup.DeveloperTool, ["https://claude.ai/oauth/claude-code-client-metadata"]
    );

    public static readonly AiClientProvider Codex = new("codex", "Codex", AiClientProviderGroup.DeveloperTool, ["https://chatgpt.com/oauth/codex/client.json"]);

    public static readonly AiClientProvider VisualStudioCode = new(
        "vscode", "Visual Studio Code", AiClientProviderGroup.DeveloperTool,
        ["https://vscode.dev/oauth/client-metadata.json", "https://insiders.vscode.dev/oauth/client-metadata.json"]
    );

    public static readonly AiClientProvider Other = new("other", "Other AI assistants", AiClientProviderGroup.Other, []);

    /// <summary>The providers an account owner can choose from in this environment.</summary>
    public AiClientProvider[] Offered { get; } = providers.Where(provider => offerDeveloperTools || provider.Group != AiClientProviderGroup.DeveloperTool).ToArray();

    public static AiClientProviderCatalog ForEnvironment(bool isRunningInCloud)
    {
        return new AiClientProviderCatalog([Claude, ClaudeCode, Codex, VisualStudioCode, Other], !isRunningInCloud);
    }

    /// <summary>Whether a provider in the catalog publishes this metadata document: only these URLs are ever fetched.</summary>
    public bool IsListed(string clientId)
    {
        return FindByMetadataDocumentUrl(clientId) is not null;
    }

    /// <summary>
    ///     The provider a client belongs to; a client of a provider that is not offered here counts as
    ///     <see cref="Other" />.
    /// </summary>
    public AiClientProvider Identify(string clientId)
    {
        var provider = FindByMetadataDocumentUrl(clientId);
        return provider is not null && Offered.Contains(provider) ? provider : Other;
    }

    private AiClientProvider? FindByMetadataDocumentUrl(string clientId)
    {
        return providers.SingleOrDefault(provider => provider.MetadataDocumentUrls.Contains(clientId, StringComparer.Ordinal));
    }
}
