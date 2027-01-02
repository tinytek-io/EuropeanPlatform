using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DeveloperCli.Commands.TestCoverage;
using DeveloperCli.Installation;
using DeveloperCli.Utilities;
using Spectre.Console;

namespace DeveloperCli.Commands;

public class TestCommand : Command
{
    private static readonly string CoverageSettingsFile = Path.Combine(Configuration.ApplicationFolder, "test-coverage.runsettings");
    private static readonly string CoverageMinimumsFile = Path.Combine(Configuration.ApplicationFolder, "test-coverage.json");

    public TestCommand() : base("test", "Runs backend and frontend unit tests")
    {
        var backendOption = new Option<bool>("--backend", "-b") { Description = "Run backend tests" };
        var frontendOption = new Option<bool>("--frontend", "-f") { Description = "Run frontend unit tests" };
        var selfContainedSystemOption = new Option<string?>("<self-contained-system>", "--self-contained-system", "-s") { Description = "The name of the self-contained system to test (e.g., main, account, back-office)" };
        var gatewayOption = new Option<bool>("--gateway", "-g") { Description = "Scope tests to AppGateway.Tests" };
        var noBuildOption = new Option<bool>("--no-build") { Description = "Skip building and restoring the solution before running tests" };
        var quietOption = new Option<bool>("--quiet", "-q") { Description = "Minimal output mode" };
        var filterOption = new Option<string?>("--filter") { Description = "Filter tests by name (dotnet test --filter)" };
        var coverageOption = new Option<bool>("--coverage") { Description = "Measure the line coverage of each system and fail a full backend run that is below a minimum in application/test-coverage.json" };
        var excludeCategoryOption = new Option<string?>("--exclude-category") { Description = "Exclude tests by category (e.g., 'Noisy', 'RequiresDocker'). Defaults to 'Noisy'." };

        Options.Add(backendOption);
        Options.Add(frontendOption);
        Options.Add(selfContainedSystemOption);
        Options.Add(gatewayOption);
        Options.Add(noBuildOption);
        Options.Add(quietOption);
        Options.Add(filterOption);
        Options.Add(excludeCategoryOption);
        Options.Add(coverageOption);

        SetAction(parseResult => Execute(
                parseResult.GetValue(backendOption),
                parseResult.GetValue(frontendOption),
                parseResult.GetValue(selfContainedSystemOption),
                parseResult.GetValue(gatewayOption),
                parseResult.GetValue(noBuildOption),
                parseResult.GetValue(quietOption),
                parseResult.GetValue(filterOption),
                parseResult.GetValue(excludeCategoryOption),
                parseResult.GetValue(coverageOption)
            )
        );
    }

    private void Execute(bool backend, bool frontend, string? selfContainedSystem, bool gateway, bool noBuild, bool quiet, string? filter, string? excludeCategory, bool coverage)
    {
        // Without --backend or --frontend both run, unless an option that only scopes backend tests was given.
        var isBackendScoped = selfContainedSystem is not null || gateway || filter is not null;
        if (frontend && !backend && isBackendScoped)
        {
            AnsiConsole.MarkupLine("[red]Error: --self-contained-system, --gateway and --filter only apply to backend tests and cannot be combined with --frontend alone.[/]");
            Environment.Exit(1);
        }

        if (coverage && frontend && !backend)
        {
            AnsiConsole.MarkupLine("[red]Error: --coverage measures backend tests and cannot be combined with --frontend alone.[/]");
            Environment.Exit(1);
        }

        var noFlags = !backend && !frontend;
        var testBackend = backend || noFlags;
        var testFrontend = frontend || (noFlags && !isBackendScoped);

        if (testFrontend) RunFrontendTests(quiet);
        if (testBackend) RunBackendTests(selfContainedSystem, gateway, noBuild, quiet, filter, excludeCategory, coverage);
    }

    private static void RunFrontendTests(bool quiet)
    {
        Prerequisite.Ensure(Prerequisite.Node);

        if (!quiet) AnsiConsole.MarkupLine("[blue]Running frontend tests...[/]");
        var startTime = Stopwatch.GetTimestamp();
        ProcessHelper.Run("npm test", Configuration.ApplicationFolder, "Frontend tests", quiet);
        Console.WriteLine($"Frontend tests passed in {Stopwatch.GetElapsedTime(startTime).TotalSeconds:F1}s.");
    }

    private void RunBackendTests(string? selfContainedSystem, bool gateway, bool noBuild, bool quiet, string? filter, string? excludeCategory, bool coverage)
    {
        Prerequisite.Ensure(Prerequisite.Dotnet);

        if (gateway) AppGatewayHelper.EnsureNotCombinedWithSelfContainedSystem(selfContainedSystem);

        try
        {
            string targetName;
            string? workingDirectory;

            if (gateway)
            {
                targetName = AppGatewayHelper.TestProjectRelativePath;
                workingDirectory = Configuration.ApplicationFolder;
            }
            else
            {
                var solutionFile = SelfContainedSystemHelper.GetSolutionFile(selfContainedSystem);
                targetName = solutionFile.Name;
                workingDirectory = solutionFile.Directory?.FullName;
            }

            if (!noBuild)
            {
                var buildCommand = quiet
                    ? $"dotnet build {targetName}"
                    : $"dotnet build {targetName} --verbosity quiet";

                ProcessHelper.Run(buildCommand, workingDirectory, "Build", quiet);
            }

            // The summary counts the TRX results, one file per test assembly: the console lines of assemblies running in
            // parallel interleave mid-line ("  Passed   Passed A [1 ms]B [1 ms]"), so counting them drops tests.
            var resultsDirectory = Path.Combine(Path.GetTempPath(), "developer-cli-test-results", Guid.NewGuid().ToString("N"));
            var filterArgument = BuildFilterArgument(filter, excludeCategory);
            var coverageArgument = coverage ? $""" --collect "XPlat Code Coverage" --settings "{CoverageSettingsFile}" """ : "";
            var testCommand = $"""dotnet test {targetName} --no-build --no-restore --logger "console;verbosity=normal" --logger "trx;LogFilePrefix=results" --results-directory "{resultsDirectory}"{coverageArgument}{filterArgument}""";

            var testRun = quiet
                ? RunTestsQuietly(testCommand, workingDirectory, resultsDirectory)
                : RunTestsWithFilteredOutput(testCommand, workingDirectory, resultsDirectory);

            // Only a run of every backend test says what a system's coverage is: a narrower run leaves out tests that
            // cover the same code from another assembly, so its figures are shown and not held against the minimums.
            // A run with failed tests still reports the coverage it collected; one that wrote no reports has its own error.
            var isFullRun = selfContainedSystem is null && !gateway && filter is null;
            if (coverage && (testRun.ExitCode == 0 || testRun.CoverageReports.Count > 0)) ReportCoverage(testRun.CoverageReports, isFullRun);

            if (testRun.ExitCode != 0) Environment.Exit(testRun.ExitCode);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Tests failed: {ex.Message}");
            Environment.Exit(1);
        }
    }

    private static void ReportCoverage(IReadOnlyList<XDocument> coverageReports, bool isFullRun)
    {
        if (coverageReports.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]The test run wrote no coverage reports, so coverage could not be measured.[/]");
            Environment.Exit(1);
        }

        var minimums = CoverageMinimums.Parse(File.ReadAllText(CoverageMinimumsFile));
        var coverage = CoverageReport.Measure(coverageReports, Configuration.ApplicationFolder).OrderBy(system => system.System, StringComparer.OrdinalIgnoreCase).ToArray();

        Console.WriteLine();
        Console.WriteLine(isFullRun ? "Line coverage:" : "Line coverage of this partial run, not held against the minimums:");
        foreach (var system in coverage)
        {
            Console.WriteLine($"  {system.System,-16} {(system.Percentage is { } percentage ? percentage.ToString("F1", CultureInfo.InvariantCulture) + "%" : "-"),6}  {system.CoveredLines} of {system.Lines} lines, minimum {minimums.For(system.System).ToString(CultureInfo.InvariantCulture)}%");
        }

        if (!isFullRun) return;

        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } stepSummaryFile)
        {
            File.AppendAllText(stepSummaryFile, $"### Backend test coverage\n\n{CoverageReport.ToMarkdown(coverage, minimums)}\n");
        }

        var notMeasured = CoverageReport.NotMeasured(coverage, minimums);
        if (notMeasured.Count > 0)
        {
            AnsiConsole.MarkupLine($"[red]No coverage was measured for: {Markup.Escape(string.Join(", ", notMeasured))}. Each system with a minimum in {Markup.Escape(CoverageMinimumsFile)} needs tests that run it.[/]");
        }

        var belowMinimum = CoverageReport.BelowMinimum(coverage, minimums);
        if (belowMinimum.Count > 0)
        {
            AnsiConsole.MarkupLine($"[red]Coverage is below the minimum in {Markup.Escape(CoverageMinimumsFile)} for: {Markup.Escape(string.Join(", ", belowMinimum.Select(system => system.System)))}.[/]");
        }

        if (notMeasured.Count > 0 || belowMinimum.Count > 0) Environment.Exit(1);
    }

    private static TestRun RunTestsWithFilteredOutput(string command, string? workingDirectory, string resultsDirectory)
    {
        if (Configuration.TraceEnabled)
        {
            AnsiConsole.MarkupLine($"[cyan]{Markup.Escape(command)}[/]");
        }

        var stats = new TestStats();
        var stopwatch = Stopwatch.StartNew();

        // Parse command to get executable and arguments
        var parts = command.Split(' ', 2);
        var executable = parts[0];
        var arguments = parts.Length > 1 ? parts[1] : "";

        var processStartInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (workingDirectory != null)
        {
            processStartInfo.WorkingDirectory = workingDirectory;
        }

        using var process = Process.Start(processStartInfo)!;

        // Drain stderr asynchronously to prevent deadlock when the buffer fills
        var stderrTask = process.StandardError.ReadToEndAsync();

        // Stream stdout in real-time
        while (!process.StandardOutput.EndOfStream)
        {
            var line = process.StandardOutput.ReadLine();
            if (line == null) continue;

            if (ShouldFilterLine(line)) continue;

            var trimmedLine = line.TrimStart();

            // Count test results
            if (trimmedLine.StartsWith("Passed "))
            {
                stats.Passed++;
                Console.WriteLine(line);
            }
            else if (trimmedLine.StartsWith("Failed "))
            {
                stats.Failed++;
                stats.FailedTests.Add(ExtractTestName(line));
                AnsiConsole.MarkupLine($"[red]{Markup.Escape(line)}[/]");
            }
            else if (trimmedLine.StartsWith("Skipped "))
            {
                stats.Skipped++;
                Console.WriteLine(line);
            }
            else if (!string.IsNullOrWhiteSpace(line))
            {
                // Print other non-filtered lines (e.g., error details, stack traces)
                Console.WriteLine(line);
            }
        }

        process.WaitForExit();
        stderrTask.GetAwaiter().GetResult();
        stopwatch.Stop();
        var duration = stopwatch.Elapsed.TotalSeconds;
        var results = ConsumeResults(resultsDirectory);
        stats = results.Stats ?? stats;

        // Print our summary
        Console.WriteLine();
        if (stats.Failed > 0 || process.ExitCode != 0)
        {
            AnsiConsole.MarkupLine($"[red]Test summary: total: {stats.Total}; failed: {stats.Failed}; succeeded: {stats.Passed}; skipped: {stats.Skipped}; duration: {duration:F1}s[/]");
        }
        else
        {
            Console.WriteLine($"Test summary: total: {stats.Total}; failed: {stats.Failed}; succeeded: {stats.Passed}; skipped: {stats.Skipped}; duration: {duration:F1}s");
        }

        return new TestRun(process.ExitCode, results.CoverageReports);
    }

    private static TestRun RunTestsQuietly(string command, string? workingDirectory, string resultsDirectory)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = ProcessHelper.ExecuteQuietly(command, workingDirectory);
        stopwatch.Stop();

        var results = ConsumeResults(resultsDirectory);
        var stats = results.Stats ?? ParseTestOutput(result.StdOut);
        var duration = stopwatch.Elapsed.TotalSeconds;

        // Print summary
        Console.WriteLine($"Test summary: total: {stats.Total}; failed: {stats.Failed}; succeeded: {stats.Passed}; skipped: {stats.Skipped}; duration: {duration:F1}s");

        // If failures, show failed test names + link to log
        if (stats.Failed > 0)
        {
            Console.WriteLine("Failed tests:");
            foreach (var test in stats.FailedTests)
            {
                Console.WriteLine($"  {test}");
            }

            Console.WriteLine($"Full output: {result.TempFilePathWithSize}");
            return new TestRun(1, results.CoverageReports);
        }

        if (result.ExitCode != 0)
        {
            Console.WriteLine($"Full output: {result.TempFilePathWithSize}");
        }

        return new TestRun(result.ExitCode, results.CoverageReports);
    }

    /// <summary>Reads the TRX results and the coverage reports of the run, and deletes its results folder.</summary>
    private static TestResults ConsumeResults(string resultsDirectory)
    {
        if (!Directory.Exists(resultsDirectory)) return new TestResults(null, []);

        var stats = ReadTrxResults(resultsDirectory);
        var coverageReports = Directory.GetFiles(resultsDirectory, "coverage.cobertura.xml", SearchOption.AllDirectories).Select(file => XDocument.Load(file)).ToArray();
        Directory.Delete(resultsDirectory, true);
        return new TestResults(stats, coverageReports);
    }

    /// <summary>
    ///     Reads the run's TRX results. Null when no assembly wrote results (the run failed before executing tests) or
    ///     any result file is unreadable, so the console output is all there is.
    /// </summary>
    private static TestStats? ReadTrxResults(string resultsDirectory)
    {
        var trxFiles = Directory.GetFiles(resultsDirectory, "*.trx", SearchOption.AllDirectories);
        if (trxFiles.Length == 0) return null;

        var stats = new TestStats();
        foreach (var trxFile in trxFiles)
        {
            var testRun = LoadTestRun(trxFile);
            if (testRun is null) return null;

            foreach (var testResult in testRun.Descendants().Where(element => element.Name.LocalName == "UnitTestResult"))
            {
                switch (testResult.Attribute("outcome")?.Value)
                {
                    case "Passed":
                        stats.Passed++;
                        break;
                    case "Failed":
                        stats.Failed++;
                        stats.FailedTests.Add(testResult.Attribute("testName")?.Value ?? "(unnamed test)");
                        break;
                    default:
                        stats.Skipped++;
                        break;
                }
            }
        }

        return stats;
    }

    /// <summary>
    ///     An interrupted run can leave a truncated result file. Skipping it would silently drop that assembly's tests
    ///     and failures from the summary, so the caller falls back to the console output, which covers every assembly.
    /// </summary>
    private static XElement? LoadTestRun(string trxFile)
    {
        try
        {
            var testRun = XDocument.Load(trxFile).Root;
            if (testRun?.Name.LocalName == "TestRun") return testRun;

            AnsiConsole.MarkupLine($"[yellow]Test results file '{Markup.Escape(trxFile)}' has no test run. Counting the console output instead.[/]");
            return null;
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
            AnsiConsole.MarkupLine($"[yellow]Test results file '{Markup.Escape(trxFile)}' is unreadable: {Markup.Escape(exception.Message)} Counting the console output instead.[/]");
            return null;
        }
    }

    private static TestStats ParseTestOutput(string output)
    {
        var stats = new TestStats();

        foreach (var line in output.Split('\n'))
        {
            var trimmedLine = line.TrimStart();
            if (trimmedLine.StartsWith("Passed "))
            {
                stats.Passed++;
            }
            else if (trimmedLine.StartsWith("Failed "))
            {
                stats.Failed++;
                stats.FailedTests.Add(ExtractTestName(line));
            }
            else if (trimmedLine.StartsWith("Skipped "))
            {
                stats.Skipped++;
            }
        }

        return stats;
    }

    private static bool ShouldFilterLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;

        var trimmedLine = line.TrimStart();

        // Filter xUnit adapter noise
        if (trimmedLine.StartsWith("[xUnit.net")) return true;

        // Filter VSTest noise
        if (trimmedLine.StartsWith("Test run for ")) return true;
        if (trimmedLine.StartsWith("VSTest version ")) return true;
        if (trimmedLine.StartsWith("Microsoft (R) Test Execution")) return true;
        if (trimmedLine.StartsWith("Copyright (c) Microsoft")) return true;
        if (trimmedLine.StartsWith("Starting test execution")) return true;
        if (trimmedLine.StartsWith("A total of ")) return true;
        if (trimmedLine.StartsWith("Results File: ")) return true; // The TRX files the summary reads, deleted afterwards

        // Filter per-assembly summary lines (we generate our own)
        if (trimmedLine.StartsWith("Test Run Successful.")) return true;
        if (trimmedLine.StartsWith("Test Run Failed.")) return true;
        if (Regex.IsMatch(trimmedLine, "^Total tests:")) return true;
        if (Regex.IsMatch(trimmedLine, @"^\s*Passed\s*:")) return true;
        if (Regex.IsMatch(trimmedLine, @"^\s*Failed\s*:")) return true;
        if (Regex.IsMatch(trimmedLine, @"^\s*Skipped\s*:")) return true;
        if (Regex.IsMatch(trimmedLine, "^Total time:")) return true;

        return false;
    }

    private static string ExtractTestName(string line)
    {
        // Line format: "  Failed TestNamespace.TestClass.TestMethod [duration]"
        var trimmed = line.Trim();
        if (trimmed.StartsWith("Failed "))
        {
            var testPart = trimmed[7..]; // Remove "Failed "
            var bracketIndex = testPart.LastIndexOf('[');
            if (bracketIndex > 0)
            {
                return testPart[..(bracketIndex - 1)].Trim();
            }

            return testPart.Trim();
        }

        return trimmed;
    }

    private static string BuildFilterArgument(string? userFilter, string? excludeCategory)
    {
        // By default, exclude "Noisy" category tests unless user explicitly specifies otherwise
        // Use empty string to disable default exclusion
        var categoryToExclude = excludeCategory ?? "Noisy";
        var categoryFilter = string.IsNullOrEmpty(categoryToExclude) ? "" : $"Category!={categoryToExclude}";

        if (userFilter is not null && categoryFilter != "")
        {
            // Combine user filter with category exclusion using AND (&)
            return $""" --filter "({userFilter})&{categoryFilter}" """;
        }

        if (userFilter is not null)
        {
            return $""" --filter "{userFilter}" """;
        }

        if (categoryFilter != "")
        {
            return $""" --filter "{categoryFilter}" """;
        }

        return "";
    }

    private sealed record TestRun(int ExitCode, IReadOnlyList<XDocument> CoverageReports);

    private sealed record TestResults(TestStats? Stats, IReadOnlyList<XDocument> CoverageReports);

    private class TestStats
    {
        public int Passed { get; set; }

        public int Failed { get; set; }

        public int Skipped { get; set; }

        public int Total => Passed + Failed + Skipped;

        public List<string> FailedTests { get; } = [];
    }
}
