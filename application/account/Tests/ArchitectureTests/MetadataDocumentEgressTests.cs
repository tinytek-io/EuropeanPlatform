using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Account.Features.AuthorizationServer.Domain;
using FluentAssertions;
using Xunit;

namespace Account.Tests.ArchitectureTests;

/// <summary>
///     In a deployed cluster the account API reaches only the hosts its network policy names. A Client ID Metadata
///     Document is fetched from the URLs of the provider catalog, so every host in the catalog has to be in the policy:
///     a provider added to one and not the other is refused with <c>invalid_client</c> in deployed environments only.
/// </summary>
public sealed partial class MetadataDocumentEgressTests
{
    private const string AccountApiPolicyName = "account-api-east-west";

    [Fact]
    public void AccountApiNetworkPolicy_WhenAProviderPublishesAMetadataDocument_ShouldAllowItsHost()
    {
        // Arrange
        // Read line by line, so a checkout with Windows line endings is matched the same way.
        var policies = string.Join('\n', File.ReadAllLines(Path.Combine(GetRepositoryRoot(), "cloud-infrastructure", "scaleway", "cluster-ops", "network-policies.yaml")));
        var accountApiPolicy = PolicySeparator().Split(policies).Single(policy => policy.Contains($"\n  name: {AccountApiPolicyName}\n"));
        var metadataDocumentHosts = AiClientProviderCatalog.ForEnvironment(true).MetadataDocumentUrls.Select(url => new Uri(url).Host).Distinct();

        // Act
        var allowedHosts = AllowedHost().Matches(accountApiPolicy).Select(match => match.Groups["host"].Value);

        // Assert
        allowedHosts.Should().Contain(metadataDocumentHosts);
    }

    [GeneratedRegex("^---$", RegexOptions.Multiline)]
    private static partial Regex PolicySeparator();

    [GeneratedRegex(@"^\s+- matchName: (?<host>\S+)$", RegexOptions.Multiline)]
    private static partial Regex AllowedHost();

    private static string GetRepositoryRoot([CallerFilePath] string callerFilePath = "")
    {
        var directory = Path.GetDirectoryName(callerFilePath)!;
        // Path.Exists rather than Directory.Exists: in a git worktree ".git" is a file, not a directory.
        while (!string.IsNullOrEmpty(directory) && !Path.Exists(Path.Combine(directory, ".git")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
