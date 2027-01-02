using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DeveloperCli.Utilities;
using Spectre.Console;

namespace DeveloperCli.Installation;

public abstract record Prerequisite
{
    public static readonly Prerequisite Dotnet = new CommandLineToolPrerequisite("dotnet", "dotnet", new Version(11, 0, 100));
    public static readonly Prerequisite Docker = new CommandLineToolPrerequisite("docker", "Docker", new Version(27, 0, 0));
    public static readonly Prerequisite Node = new NodePrerequisite();
    public static readonly Prerequisite GithubCli = new CommandLineToolPrerequisite("gh", "GitHub CLI", new Version(2, 83));
    public static readonly Prerequisite TypeScriptLanguageServer = new CommandLineToolPrerequisite("typescript-language-server", "TypeScript Language Server", new Version(4, 3, 0));
    public static readonly Prerequisite CSharpLanguageServer = new CommandLineToolPrerequisite("csharp-ls", "C# Language Server", new Version(0, 22, 0));

    public static readonly Prerequisite Curl = new CommandLineToolPrerequisite("curl", "curl", new Version(7, 68));

    public static readonly Prerequisite Terraform = new CommandLineToolPrerequisite("terraform", "Terraform", new Version(1, 16));

    /// <summary>kubectl has no --version flag; `kubectl version --client` prints "Client Version: v1.x.y".</summary>
    public static readonly Prerequisite Kubectl = new CommandLineToolPrerequisite("kubectl", "kubectl", new Version(1, 28), "version --client");

    /// <summary>
    ///     The Aspire Kubernetes deploy installs its chart with Helm (its check-helm-prereqs step fails without it).
    /// </summary>
    public static readonly Prerequisite Helm = new CommandLineToolPrerequisite("helm", "Helm", new Version(3, 8), "version --short");

    private static string AspireCliInstallCommand => Configuration.IsWindows
        ? "irm https://aspire.dev/install.ps1 | iex"
        : "mise install (the repository's mise.toml pins it), or curl -sSL https://aspire.dev/install.sh | bash";

    protected abstract bool IsValid();

    public static void Ensure(params Prerequisite[] prerequisites)
    {
        var failedPrerequisiteCount = prerequisites.Count(p => !p.IsValid());
        if (failedPrerequisiteCount > 0)
        {
            Environment.Exit(1);
        }
    }

    public static void Recommend(params Prerequisite[] prerequisites)
    {
        var missingPrerequisites = prerequisites.Where(p => !p.CheckExists()).ToList();
        if (missingPrerequisites.Count == 0) return;

        AnsiConsole.MarkupLine("[yellow]Recommended: Install language servers for enhanced Claude Code support:[/]");

        if (missingPrerequisites.Any(p => p == TypeScriptLanguageServer))
        {
            AnsiConsole.MarkupLine("[yellow]  npm install -g typescript-language-server typescript[/]");
        }

        if (missingPrerequisites.Any(p => p == CSharpLanguageServer))
        {
            AnsiConsole.MarkupLine("[yellow]  dotnet tool install -g csharp-ls[/]");
        }

        AnsiConsole.WriteLine();
    }

    /// <summary>
    ///     Warns if the Aspire CLI is missing or its version does not match the AppHost's Aspire.Hosting.AppHost
    ///     package. Soft warning: running the AppHost locally does not need the CLI, only the Aspire MCP server and the
    ///     deploy do.
    /// </summary>
    public static void WarnIfAspireCliDoesNotMatchSdk()
    {
        var mismatch = FindAspireCliMismatch();
        if (mismatch is null) return;

        AnsiConsole.MarkupLine($"[yellow]Recommended: {mismatch}. Install:[/]");
        AnsiConsole.MarkupLine($"[yellow]  {AspireCliInstallCommand}[/]");
        AnsiConsole.WriteLine();
    }

    /// <summary>
    ///     The deploy runs the Aspire CLI on PATH against the AppHost, so it must be the AppHost's Aspire version: the
    ///     CLI and the hosting packages are released together, and Aspire.Hosting.AppHost is the one version the
    ///     repository deploys with.
    /// </summary>
    public static void EnsureAspireCliMatchesSdk()
    {
        var mismatch = FindAspireCliMismatch();
        if (mismatch is null) return;

        AnsiConsole.MarkupLine($"[red]The deploy requires {mismatch}. Install:[/]");
        AnsiConsole.MarkupLine($"[red]  {AspireCliInstallCommand}[/]");
        Environment.Exit(1);
    }

    private static string? FindAspireCliMismatch()
    {
        var packagesPath = Path.Combine(Configuration.ApplicationFolder, "Directory.Packages.props");
        if (!File.Exists(packagesPath)) return null;

        var requiredVersion = XDocument.Load(packagesPath).Descendants("PackageVersion")
            .FirstOrDefault(package => package.Attribute("Include")?.Value == "Aspire.Hosting.AppHost")?
            .Attribute("Version")?.Value;
        if (requiredVersion is null) return null;

        var versionOutput = ProcessHelper.StartProcess("aspire --version", Configuration.ApplicationFolder, true, exitOnError: false, throwOnError: false);
        var installedMatch = Regex.Match(versionOutput, @"\d+\.\d+\.\d+");
        var installedVersion = installedMatch.Success ? installedMatch.Value : null;
        if (installedVersion == requiredVersion) return null;

        var current = installedVersion is null ? "not installed" : $"installed {installedVersion}";
        return $"Aspire CLI {requiredVersion} (matches Aspire.Hosting.AppHost), {current}";
    }

    protected abstract bool CheckExists();
}

file sealed record CommandLineToolPrerequisite(string Command, string DisplayName, Version MinVersion, string VersionArguments = "--version") : Prerequisite
{
    protected override bool IsValid()
    {
        if (!CheckExists())
        {
            AnsiConsole.MarkupLine($"[red]{DisplayName} of minimum version {MinVersion} should be installed.[/]");
            return false;
        }

        // Get the version of the command line tool
        var output = ProcessHelper.StartProcess(new ProcessStartInfo
        {
            FileName = Configuration.IsWindows ? "cmd.exe" : "/bin/bash",
            Arguments = Configuration.IsWindows ? $"/c {Command} {VersionArguments}" : $"-c \"{Command} {VersionArguments}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }
        );

        var versionRegex = new Regex(@"\d+\.\d+\.\d+(\.\d+)?");
        var match = versionRegex.Match(output);
        if (match.Success)
        {
            var version = Version.Parse(match.Value);
            if (version >= MinVersion) return true;
            AnsiConsole.MarkupLine(
                $"[red]Please update '[bold]{DisplayName}[/]' from version [bold]{version}[/] to [bold]{MinVersion}[/] or later.[/]"
            );

            return false;
        }

        // If the version could not be determined please change the logic here to check for the correct version
        AnsiConsole.MarkupLine(
            $"[red]Command '[bold]{Command}[/]' is installed but version could not be determined. Please update the CLI to check for correct version.[/]"
        );

        return false;
    }

    protected override bool CheckExists()
    {
        var checkOutput = ProcessHelper.StartProcess(new ProcessStartInfo
        {
            FileName = Configuration.IsWindows ? "where" : "which",
            Arguments = Command,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        },
            exitOnError: false
        );

        var possibleFileLocations = checkOutput.Split(Environment.NewLine);
        return !string.IsNullOrWhiteSpace(checkOutput) && possibleFileLocations.Length > 0 && File.Exists(possibleFileLocations[0]);
    }

    public override string ToString()
    {
        return DisplayName;
    }
}

file sealed record NodePrerequisite : Prerequisite
{
    protected override bool IsValid()
    {
        var requiredVersionText = File.ReadAllText(Path.Combine(Configuration.ApplicationFolder, ".node-version")).Trim();
        var requiredVersion = Version.Parse(requiredVersionText);

        if (IsCompatibleVersion(requiredVersion)) return true;

        if (IsFnmInstalled())
        {
            var nodeDirectory = FindFnmNodeDirectory(requiredVersionText);

            if (nodeDirectory is null)
            {
                AnsiConsole.MarkupLine($"[yellow]NodeJS [bold]{requiredVersionText}[/] not found. Installing with fnm...[/]");
                ProcessHelper.StartProcess(new ProcessStartInfo
                {
                    FileName = Configuration.IsWindows ? "cmd.exe" : "/bin/bash",
                    Arguments = Configuration.IsWindows ? $"/c fnm install {requiredVersionText}" : $"-c \"fnm install {requiredVersionText}\"",
                    RedirectStandardOutput = false,
                    RedirectStandardError = false
                }
                );
                nodeDirectory = FindFnmNodeDirectory(requiredVersionText);
            }

            if (nodeDirectory is not null)
            {
                var separator = Configuration.IsWindows ? ";" : ":";
                Environment.SetEnvironmentVariable("PATH", $"{nodeDirectory}{separator}{Environment.GetEnvironmentVariable("PATH")}");
            }

            if (IsCompatibleVersion(requiredVersion)) return true;
        }

        AnsiConsole.MarkupLine($"[red]NodeJS [bold]{requiredVersion.Major}.x[/] (>= {requiredVersionText}) not found. Install it to match .node-version.[/]");
        return false;
    }

    private static bool IsCompatibleVersion(Version requiredVersion)
    {
        var output = ProcessHelper.StartProcess(new ProcessStartInfo
        {
            FileName = Configuration.IsWindows ? "cmd.exe" : "/bin/bash",
            Arguments = Configuration.IsWindows ? "/c node --version" : "-c \"node --version\"",
            WorkingDirectory = Configuration.ApplicationFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        },
            exitOnError: false
        ).Trim();

        var versionRegex = new Regex(@"\d+\.\d+\.\d+");
        var match = versionRegex.Match(output);
        if (!match.Success) return false;

        var installedVersion = Version.Parse(match.Value);
        return installedVersion.Major == requiredVersion.Major && installedVersion >= requiredVersion;
    }

    /// <summary>
    ///     fnm keeps its versions in a different folder on each operating system, so fnm itself is asked where one is.
    /// </summary>
    private static string? FindFnmNodeDirectory(string versionText)
    {
        var command = $"fnm exec --using={versionText} node -p process.execPath";
        var output = ProcessHelper.StartProcess(new ProcessStartInfo
        {
            FileName = Configuration.IsWindows ? "cmd.exe" : "/bin/bash",
            Arguments = Configuration.IsWindows ? $"/c {command}" : $"-c \"{command}\"",
            WorkingDirectory = Configuration.ApplicationFolder,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        },
            exitOnError: false
        ).Trim();

        var nodePath = output.Split('\n').Last().Trim();
        return File.Exists(nodePath) ? Path.GetDirectoryName(nodePath) : null;
    }

    private static bool IsFnmInstalled()
    {
        var output = ProcessHelper.StartProcess(new ProcessStartInfo
        {
            FileName = Configuration.IsWindows ? "cmd.exe" : "/bin/bash",
            Arguments = Configuration.IsWindows ? "/c fnm --version" : "-c \"fnm --version\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true
        },
            exitOnError: false
        ).Trim();

        return !string.IsNullOrEmpty(output) && !output.Contains("not found");
    }

    protected override bool CheckExists()
    {
        return true;
    }
}
