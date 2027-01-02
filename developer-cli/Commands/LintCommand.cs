using System.CommandLine;
using System.Diagnostics;
using DeveloperCli.Installation;
using DeveloperCli.Utilities;
using Karambolo.PO;
using Spectre.Console;

namespace DeveloperCli.Commands;

public class LintCommand : Command
{
    public LintCommand() : base("lint", "Run code linting for frontend and backend code")
    {
        var backendOption = new Option<bool>("--backend", "-b") { Description = "Run backend linting" };
        var frontendOption = new Option<bool>("--frontend", "-f") { Description = "Run frontend linting" };
        var cliOption = new Option<bool>("--cli", "-c") { Description = "Run developer-cli linting" };
        var selfContainedSystemOption = new Option<string?>("<self-contained-system>", "--self-contained-system", "-s") { Description = "The name of the self-contained system to lint (e.g., main, account, back-office)" };
        var gatewayOption = new Option<bool>("--gateway", "-g") { Description = "Scope backend linting to AppGateway and AppGateway.Tests" };
        var noBuildOption = new Option<bool>("--no-build") { Description = "Skip the backend and developer-cli linting, which the build has already done" };
        var quietOption = new Option<bool>("--quiet", "-q") { Description = "Minimal output mode" };

        Options.Add(backendOption);
        Options.Add(frontendOption);
        Options.Add(cliOption);
        Options.Add(selfContainedSystemOption);
        Options.Add(gatewayOption);
        Options.Add(noBuildOption);
        Options.Add(quietOption);

        SetAction(parseResult => Execute(
                parseResult.GetValue(backendOption),
                parseResult.GetValue(frontendOption),
                parseResult.GetValue(cliOption),
                parseResult.GetValue(selfContainedSystemOption),
                parseResult.GetValue(gatewayOption),
                parseResult.GetValue(noBuildOption),
                parseResult.GetValue(quietOption)
            )
        );
    }

    private static void Execute(bool backend, bool frontend, bool developerCli, string? selfContainedSystem, bool gateway, bool noBuild, bool quiet)
    {
        if (gateway) AppGatewayHelper.EnsureNotCombinedWithSelfContainedSystem(selfContainedSystem);

        var noFlags = !backend && !frontend && !developerCli;
        var lintBackend = backend || noFlags;
        var lintFrontend = frontend || noFlags;
        var lintDeveloperCli = developerCli || noFlags;

        try
        {
            // The key names what this run checks, so a run of one target never marks another target as linted.
            string?[] cacheKeyParts = ["lint", lintBackend ? "backend" : null, lintFrontend ? "frontend" : null, lintDeveloperCli ? "cli" : null, selfContainedSystem, gateway ? "gateway" : null];
            var cacheKey = string.Join("-", cacheKeyParts.Where(part => part is not null));
            if (SourceStateCache.IsUpToDate(cacheKey))
            {
                if (quiet)
                    Console.WriteLine("No changes since last lint run, skipping.");
                else
                    AnsiConsole.MarkupLine("[green]No changes since last lint run, skipping.[/]");
                return;
            }

            var startTime = Stopwatch.GetTimestamp();
            var backendTime = TimeSpan.Zero;
            var frontendTime = TimeSpan.Zero;
            var developerCliTime = TimeSpan.Zero;
            var hasIssues = false;

            if (lintBackend)
            {
                Prerequisite.Ensure(Prerequisite.Dotnet);
                hasIssues = RunBackendLinting(selfContainedSystem, gateway, noBuild, quiet);
                backendTime = Stopwatch.GetElapsedTime(startTime);
            }

            if (lintFrontend)
            {
                Prerequisite.Ensure(Prerequisite.Node);
                var frontendHasIssues = RunFrontendLinting(quiet);
                hasIssues = hasIssues || frontendHasIssues;
                frontendTime = Stopwatch.GetElapsedTime(startTime) - backendTime;
            }

            if (lintDeveloperCli)
            {
                Prerequisite.Ensure(Prerequisite.Dotnet);
                var developerCliHasIssues = RunDeveloperCliLinting(noBuild, quiet);
                hasIssues = hasIssues || developerCliHasIssues;
                developerCliTime = Stopwatch.GetElapsedTime(startTime) - backendTime - frontendTime;
            }

            // A run that skipped the backend or the developer CLI has not checked them, so it must not mark the
            // source as linted.
            var skippedByNoBuild = noBuild && (lintBackend || lintDeveloperCli);
            if (!hasIssues && !skippedByNoBuild) SourceStateCache.Save(cacheKey);

            if (quiet)
            {
                if (hasIssues)
                {
                    Console.WriteLine("Issues found.");
                    Environment.Exit(1);
                }

                Console.WriteLine($"Linting completed successfully in {Stopwatch.GetElapsedTime(startTime).Format()}. No issues found.");
            }
            else
            {
                AnsiConsole.MarkupLine($"[green]Code linting completed in {Stopwatch.GetElapsedTime(startTime).Format()}[/]");

                var multipleTargets = (lintBackend ? 1 : 0) + (lintFrontend ? 1 : 0) + (lintDeveloperCli ? 1 : 0) > 1;
                if (multipleTargets)
                {
                    var timingLines = new List<string>();
                    if (lintBackend) timingLines.Add($"Backend:       [green]{backendTime.Format()}[/]");
                    if (lintFrontend) timingLines.Add($"Frontend:      [green]{frontendTime.Format()}[/]");
                    if (lintDeveloperCli) timingLines.Add($"Developer CLI: [green]{developerCliTime.Format()}[/]");
                    AnsiConsole.MarkupLine(string.Join(Environment.NewLine, timingLines));
                }

                if (hasIssues)
                {
                    Environment.Exit(1);
                }
            }
        }
        catch (Exception ex)
        {
            if (quiet)
            {
                Console.WriteLine($"Linting failed: {ex.Message}");
            }
            else
            {
                AnsiConsole.MarkupLine($"[red]Error during code linting: {ex.Message}[/]");
            }

            Environment.Exit(1);
        }
    }

    /// <summary>
    ///     Backend findings are compiler, code-style and analyzer warnings, and every warning fails the build. Linting
    ///     the backend is therefore building it: when the build has already passed there is nothing left to check.
    /// </summary>
    private static bool RunBackendLinting(string? selfContainedSystem, bool gateway, bool noBuild, bool quiet)
    {
        if (noBuild)
        {
            if (!quiet) AnsiConsole.MarkupLine("[green]Backend findings are reported by the build, skipping backend linting.[/]");
            return false;
        }

        if (!quiet) AnsiConsole.MarkupLine("[blue]Running backend code linting...[/]");

        if (gateway)
        {
            ProcessHelper.Run($"dotnet build {AppGatewayHelper.TestProjectRelativePath}", Configuration.ApplicationFolder, "Linting", quiet);
        }
        else
        {
            var solutionFile = SelfContainedSystemHelper.GetSolutionFile(selfContainedSystem);
            ProcessHelper.Run($"dotnet build {solutionFile.Name}", solutionFile.Directory!.FullName, "Linting", quiet);
        }

        if (!quiet) AnsiConsole.MarkupLine("[green]No backend issues found![/]");
        return false;
    }

    private static bool RunFrontendLinting(bool quiet)
    {
        if (!quiet) AnsiConsole.MarkupLine("[blue]Running frontend linting...[/]");
        ProcessHelper.Run("npm run lint", Configuration.ApplicationFolder, "Frontend linting", quiet);

        return CheckMissingTranslations(quiet);
    }

    private static bool CheckMissingTranslations(bool quiet)
    {
        if (!quiet) AnsiConsole.MarkupLine("[blue]Checking for missing translations...[/]");

        var translationFiles = Directory.GetFiles(Configuration.ApplicationFolder, "*.po", SearchOption.AllDirectories)
            .Where(f => !f.Contains("node_modules") && !f.EndsWith("en-US.po"))
            .ToArray();

        var filesWithMissing = new List<(string RelativePath, int MissingCount)>();
        foreach (var translationFile in translationFiles)
        {
            var content = File.ReadAllText(translationFile);
            var parseResult = new POParser().Parse(new StringReader(content));
            if (!parseResult.Success) continue;

            var missingCount = parseResult.Catalog.Values
                .OfType<POSingularEntry>()
                .Count(entry => string.IsNullOrWhiteSpace(entry.Translation));

            if (missingCount > 0)
            {
                var relativePath = translationFile.Replace(Configuration.ApplicationFolder, "").TrimStart(Path.DirectorySeparatorChar);
                filesWithMissing.Add((relativePath, missingCount));
            }
        }

        if (filesWithMissing.Count == 0)
        {
            if (!quiet) AnsiConsole.MarkupLine("[green]No missing translations![/]");
            return false;
        }

        // Always print which files are affected, also in quiet mode. Otherwise the user only sees the generic
        // "Issues found" message.
        if (quiet)
        {
            Console.WriteLine($"Missing translations found in {filesWithMissing.Count} file(s):");
            foreach (var (relativePath, missingCount) in filesWithMissing)
            {
                Console.WriteLine($"  {missingCount} missing in {relativePath}");
            }
        }
        else
        {
            AnsiConsole.MarkupLine($"[yellow]Missing translations found in {filesWithMissing.Count} file(s):[/]");
            foreach (var (relativePath, missingCount) in filesWithMissing)
            {
                AnsiConsole.MarkupLine($"  [red]{missingCount}[/] missing in [cyan]{relativePath}[/]");
            }
        }

        return true;
    }

    private static bool RunDeveloperCliLinting(bool noBuild, bool quiet)
    {
        if (noBuild)
        {
            if (!quiet) AnsiConsole.MarkupLine("[green]Developer-cli findings are reported by the build, skipping developer-cli linting.[/]");
            return false;
        }

        if (!quiet) AnsiConsole.MarkupLine("[blue]Running developer-cli code linting...[/]");
        ProcessHelper.Run(DeveloperCliBuild.StrictBuildCommand, Configuration.CliFolder, "Linting", quiet);

        if (!quiet) AnsiConsole.MarkupLine("[green]No developer-cli issues found![/]");
        return false;
    }
}
