// DeveloperCli.Tests compiles this file from outside its folder; the namespace matches its place in the CLI.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DeveloperCli.Commands.TestCoverage;

/// <param name="System">The folder of the system in the application folder, such as <c>account</c> or <c>shared-kernel</c>.</param>
/// <param name="CoveredLines">The lines that at least one test ran.</param>
/// <param name="Lines">The lines that hold code.</param>
public sealed record SystemCoverage(string System, int CoveredLines, int Lines)
{
    /// <summary>Null when the system has no lines to cover, so there is nothing to compare with a minimum.</summary>
    public double? Percentage => Lines == 0 ? null : 100d * CoveredLines / Lines;
}

/// <summary>The lowest line coverage a system may have, in percent. A system that is not listed gets the default.</summary>
public sealed record CoverageMinimums(double DefaultMinimum, IReadOnlyDictionary<string, double> Minimums)
{
    public double For(string system)
    {
        return Minimums.GetValueOrDefault(system, DefaultMinimum);
    }

    public static CoverageMinimums Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("defaultMinimum", out var defaultMinimum) || !root.TryGetProperty("minimums", out var minimums))
        {
            throw new InvalidOperationException("The coverage minimums need a 'defaultMinimum' and a 'minimums' object.");
        }

        return new CoverageMinimums(
            Percentage("defaultMinimum", defaultMinimum),
            minimums.EnumerateObject().ToDictionary(minimum => minimum.Name, minimum => Percentage(minimum.Name, minimum.Value))
        );
    }

    private static double Percentage(string name, JsonElement value)
    {
        var percentage = value.GetDouble();
        if (percentage is < 0 or > 100)
        {
            throw new InvalidOperationException($"The coverage minimum '{name}' is {percentage}, which is not a percentage between 0 and 100.");
        }

        return percentage;
    }
}

/// <summary>
///     Turns the Cobertura reports of a test run into the line coverage of each system. Every test assembly writes its
///     own report, and several of them run the same shared code, so a line counts as covered when any report ran it.
/// </summary>
public static class CoverageReport
{
    public static IReadOnlyList<SystemCoverage> Measure(IEnumerable<XDocument> coberturaReports, string applicationFolder)
    {
        var applicationPrefix = Normalize(applicationFolder).TrimEnd('/') + "/";
        var hitsByFile = new Dictionary<string, Dictionary<int, bool>>();

        foreach (var report in coberturaReports)
        {
            var sourceFolder = SourceFolder(report);

            foreach (var @class in report.Descendants("class"))
            {
                var file = Normalize(Path.Combine(sourceFolder, @class.Attribute("filename")!.Value));
                if (!hitsByFile.TryGetValue(file, out var hits)) hitsByFile[file] = hits = [];

                foreach (var line in @class.Element("lines")?.Elements("line") ?? [])
                {
                    var number = int.Parse(line.Attribute("number")!.Value, CultureInfo.InvariantCulture);
                    var isHit = long.Parse(line.Attribute("hits")!.Value, CultureInfo.InvariantCulture) > 0;
                    hits[number] = isHit || hits.GetValueOrDefault(number);
                }
            }
        }

        return hitsByFile
            .Where(file => file.Key.StartsWith(applicationPrefix, StringComparison.Ordinal))
            .Select(file => (Path: file.Key[applicationPrefix.Length..], Hits: file.Value))
            .Where(file => file.Path.Contains('/'))
            .GroupBy(file => file.Path[..file.Path.IndexOf('/')])
            .Select(system => new SystemCoverage(
                    system.Key,
                    system.Sum(file => file.Hits.Values.Count(isHit => isHit)),
                    system.Sum(file => file.Hits.Count)
                )
            )
            .ToArray();
    }

    public static IReadOnlyList<SystemCoverage> BelowMinimum(IEnumerable<SystemCoverage> coverage, CoverageMinimums minimums)
    {
        return coverage.Where(system => system.Percentage < minimums.For(system.System)).ToArray();
    }

    /// <summary>
    ///     The systems that have a minimum and no coverage at all. A system whose tests no longer run writes no report,
    ///     so without this it would drop out of the run unnoticed.
    /// </summary>
    public static IReadOnlyList<string> NotMeasured(IEnumerable<SystemCoverage> coverage, CoverageMinimums minimums)
    {
        return minimums.Minimums.Keys.Except(coverage.Select(system => system.System)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string ToMarkdown(IEnumerable<SystemCoverage> coverage, CoverageMinimums minimums)
    {
        var markdown = new StringBuilder();
        markdown.Append("| System | Line coverage | Lines covered | Minimum | Result |\n");
        markdown.Append("| --- | ---: | ---: | ---: | --- |\n");

        foreach (var system in coverage)
        {
            var minimum = minimums.For(system.System);
            var percentage = system.Percentage is { } value ? value.ToString("F1", CultureInfo.InvariantCulture) + "%" : "-";
            var result = system.Percentage < minimum ? "Below the minimum" : "Passed";
            markdown.Append(CultureInfo.InvariantCulture, $"| {system.System} | {percentage} | {system.CoveredLines} of {system.Lines} | {minimum}% | {result} |\n");
        }

        return markdown.ToString();
    }

    /// <summary>
    ///     The file names in a report are relative to its source folder. Coverlet writes one, the folder that all
    ///     measured files share; with several, a file name would no longer say which folder it belongs to.
    /// </summary>
    private static string SourceFolder(XDocument report)
    {
        var sources = report.Descendants("source").Select(source => source.Value).ToArray();
        if (sources.Length != 1)
        {
            throw new InvalidOperationException($"A coverage report must have one source folder, but this one has {sources.Length}.");
        }

        return sources[0];
    }

    private static string Normalize(string path)
    {
        return path.Replace('\\', '/');
    }
}
