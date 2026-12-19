using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace Aspire.Hosting.EuropeanPlatform.Tests;

/// <summary>
///     Aspire's version is pinned where each tool reads it: the Aspire packages and mise.toml's CLI. They are released
///     together, so they must agree; update-packages bumps all of them, and this catches a pin edited by hand.
/// </summary>
public sealed class AspireVersionPinTests
{
    private static readonly Dictionary<string, string> AspirePackages = XDocument.Load(RepositoryFiles.PathOf("application", "Directory.Packages.props"))
        .Descendants("PackageVersion")
        .Where(package => package.Attribute("Include")!.Value.StartsWith("Aspire.", StringComparison.Ordinal))
        .ToDictionary(package => package.Attribute("Include")!.Value, package => package.Attribute("Version")!.Value);

    private static readonly string AppHostVersion = AspirePackages.GetValueOrDefault("Aspire.Hosting.AppHost", "");

    [Fact]
    public void AspirePackages_WhenComparedWithTheAppHostPackage_ShouldShareItsVersion()
    {
        // Act
        // A package Aspire ships only as a preview carries the release's version plus a suffix.
        var mismatched = AspirePackages.Where(package => package.Value.Split('-')[0] != AppHostVersion).ToArray();

        // Assert
        AppHostVersion.Should().NotBeEmpty();
        mismatched.Should().BeEmpty($"every Aspire package belongs to the AppHost's release ({AppHostVersion})");
    }

    [Fact]
    public void MiseAspireCli_WhenComparedWithTheAppHostPackage_ShouldShareItsVersion()
    {
        // Arrange
        var miseConfiguration = File.ReadAllText(RepositoryFiles.PathOf("mise.toml"));

        // Act
        var cliVersion = Regex.Match(miseConfiguration, @"^aspire = ""([^""]+)""", RegexOptions.Multiline).Groups[1].Value;

        // Assert
        cliVersion.Should().Be(AppHostVersion, "the deploy refuses an Aspire CLI that differs from the AppHost");
    }

    [Fact]
    public void DotnetToolManifest_WhenListingTools_ShouldNotPinASecondAspireCli()
    {
        // Arrange
        using var manifest = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.PathOf("application", "dotnet-tools.json")));

        // Act
        var tools = manifest.RootElement.GetProperty("tools").EnumerateObject().Select(tool => tool.Name).ToArray();

        // Assert
        tools.Should().NotContain("aspire.cli", "the deploy and the Aspire MCP server run the CLI on PATH, which mise.toml pins");
    }
}
