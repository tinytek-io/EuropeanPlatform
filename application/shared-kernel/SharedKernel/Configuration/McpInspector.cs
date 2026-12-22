namespace SharedKernel.Configuration;

/// <summary>
///     The MCP Inspector, the protocol's reference test client, as local development runs it. The AppHost's
///     mcp-inspector resource and the developer CLI's mcp-lint command run the same pinned version against the same
///     storage directory, so the command line can reuse the sign-in done in the web client.
/// </summary>
public static class McpInspector
{
    public const string Package = "@modelcontextprotocol/inspector@2.20.0";

    private const string StorageDirectoryName = "mcp-inspector";

    private static readonly string DevelopmentCertificateDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspnet", "dev-certs", "https"
    );

    /// <summary>
    ///     The public part of the development certificate as PEM. The Inspector runs on Node, which does not trust the
    ///     self-signed certificate until it is named in NODE_EXTRA_CA_CERTS. The AppHost writes the file on every start.
    /// </summary>
    public static readonly string DevelopmentCertificatePem = Path.Combine(DevelopmentCertificateDirectory, "localhost.pem");

    /// <summary>Where the Inspector keeps the state of its sign-in for one checkout.</summary>
    public static string GetStorageDirectory(string repositoryRoot)
    {
        return Path.Combine(repositoryRoot, ".workspace", StorageDirectoryName);
    }
}
