using System.Xml.Linq;
using DeveloperCli.Commands.TestCoverage;
using FluentAssertions;
using Xunit;

namespace DeveloperCli.Tests.TestCoverage;

public sealed class CoverageReportTests
{
    private const string ApplicationFolder = "/repository/application";

    [Fact]
    public void Measure_WhenAReportCoversTwoSystems_ShouldCountTheLinesOfEachSystem()
    {
        // Arrange
        var report = Cobertura(
            "/repository/application/",
            ("orders/Core/Order.cs", [(1, 3), (2, 0), (3, 1)]),
            ("shared-kernel/SharedKernel/Result.cs", [(10, 1), (11, 1)])
        );

        // Act
        var coverage = CoverageReport.Measure([report], ApplicationFolder);

        // Assert
        coverage.Should().Equal(new SystemCoverage("orders", 2, 3), new SystemCoverage("shared-kernel", 2, 2));
    }

    [Fact]
    public void Measure_WhenTwoTestAssembliesRunTheSameLine_ShouldCountTheLineOnce()
    {
        // Arrange
        var first = Cobertura("/repository/application/", ("shared-kernel/SharedKernel/Result.cs", [(10, 1), (11, 0)]));
        var second = Cobertura("/repository/application/shared-kernel/", ("SharedKernel/Result.cs", [(10, 0), (11, 4)]));

        // Act
        var coverage = CoverageReport.Measure([first, second], ApplicationFolder);

        // Assert
        coverage.Should().Equal(new SystemCoverage("shared-kernel", 2, 2));
    }

    [Fact]
    public void Measure_WhenAClassIsSplitOverSeveralEntries_ShouldCountEachLineOfTheFileOnce()
    {
        // Arrange
        // A report has one entry per class, and a lambda or an async method is a class of its own in the same file.
        var report = Cobertura(
            "/repository/application/",
            ("orders/Core/Order.cs", [(1, 1), (2, 0)]),
            ("orders/Core/Order.cs", [(2, 1), (3, 0)])
        );

        // Act
        var coverage = CoverageReport.Measure([report], ApplicationFolder);

        // Assert
        coverage.Should().Equal(new SystemCoverage("orders", 2, 3));
    }

    [Fact]
    public void Measure_WhenAFileIsOutsideTheApplicationFolder_ShouldLeaveItOut()
    {
        // Arrange
        var report = Cobertura(
            "/repository/",
            ("application/orders/Core/Order.cs", [(1, 1)]),
            ("developer-cli/Program.cs", [(1, 0)])
        );

        // Act
        var coverage = CoverageReport.Measure([report], ApplicationFolder);

        // Assert
        coverage.Should().Equal(new SystemCoverage("orders", 1, 1));
    }

    [Fact]
    public void Measure_WhenAFileIsDirectlyInTheApplicationFolder_ShouldLeaveItOut()
    {
        // Arrange
        var report = Cobertura("/repository/application/", ("AssemblyInfo.cs", [(1, 1)]));

        // Act
        var coverage = CoverageReport.Measure([report], ApplicationFolder);

        // Assert
        coverage.Should().BeEmpty();
    }

    [Fact]
    public void Measure_WhenAReportHasSeveralSourceFolders_ShouldThrow()
    {
        // Arrange
        var report = Cobertura("/repository/application/", ("orders/Core/Order.cs", [(1, 1)]));
        report.Root!.Element("sources")!.Add(new XElement("source", "/elsewhere/"));

        // Act
        var act = () => CoverageReport.Measure([report], ApplicationFolder);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*one source folder*");
    }

    [Fact]
    public void Percentage_WhenASystemHasNoLines_ShouldBeNull()
    {
        // Act
        var percentage = new SystemCoverage("orders", 0, 0).Percentage;

        // Assert
        percentage.Should().BeNull();
    }

    [Fact]
    public void ParseMinimums_WhenASystemIsNotListed_ShouldUseTheDefaultMinimum()
    {
        // Arrange
        const string json = """{ "defaultMinimum": 80, "minimums": { "orders": 60.5 } }""";

        // Act
        var minimums = CoverageMinimums.Parse(json);

        // Assert
        minimums.For("orders").Should().Be(60.5);
        minimums.For("invoices").Should().Be(80);
    }

    [Theory]
    [InlineData("""{ "minimums": {} }""")]
    [InlineData("""{ "defaultMinimum": 80 }""")]
    [InlineData("""{ "defaultMinimum": 101, "minimums": {} }""")]
    [InlineData("""{ "defaultMinimum": 80, "minimums": { "orders": -1 } }""")]
    public void ParseMinimums_WhenAValueIsMissingOrNotAPercentage_ShouldThrow(string json)
    {
        // Act
        var act = () => CoverageMinimums.Parse(json);

        // Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void BelowMinimum_WhenOneSystemIsUnderItsMinimum_ShouldReturnThatSystem()
    {
        // Arrange
        var minimums = CoverageMinimums.Parse("""{ "defaultMinimum": 80, "minimums": { "orders": 50 } }""");
        SystemCoverage[] coverage = [new("orders", 50, 100), new("invoices", 799, 1000), new("empty", 0, 0)];

        // Act
        var below = CoverageReport.BelowMinimum(coverage, minimums);

        // Assert
        // 50% meets a minimum of 50, 79.9% does not meet the default of 80, and a system without lines has nothing to meet.
        below.Should().Equal(new SystemCoverage("invoices", 799, 1000));
    }

    [Fact]
    public void NotMeasured_WhenASystemWithAMinimumHasNoCoverage_ShouldReturnThatSystem()
    {
        // Arrange
        var minimums = CoverageMinimums.Parse("""{ "defaultMinimum": 80, "minimums": { "orders": 50, "invoices": 60 } }""");
        SystemCoverage[] coverage = [new("orders", 50, 100), new("shipping", 9, 10)];

        // Act
        var notMeasured = CoverageReport.NotMeasured(coverage, minimums);

        // Assert
        notMeasured.Should().Equal("invoices");
    }

    [Fact]
    public void ToMarkdown_ShouldShowEachSystemWithItsCoverageAndMinimum()
    {
        // Arrange
        var minimums = CoverageMinimums.Parse("""{ "defaultMinimum": 80, "minimums": { "orders": 50 } }""");
        SystemCoverage[] coverage = [new("orders", 1, 3), new("invoices", 799, 1000)];

        // Act
        var markdown = CoverageReport.ToMarkdown(coverage, minimums);

        // Assert
        markdown.Should().Be(
            """
            | System | Line coverage | Lines covered | Minimum | Result |
            | --- | ---: | ---: | ---: | --- |
            | orders | 33.3% | 1 of 3 | 50% | Below the minimum |
            | invoices | 79.9% | 799 of 1000 | 80% | Below the minimum |

            """
        );
    }

    private static XDocument Cobertura(string source, params (string FileName, (int Number, int Hits)[] Lines)[] classes)
    {
        return new XDocument(
            new XElement("coverage",
                new XElement("sources", new XElement("source", source)),
                new XElement("packages",
                    new XElement("package",
                        new XElement("classes",
                            classes.Select(@class => new XElement("class",
                                    new XAttribute("filename", @class.FileName),
                                    new XElement("lines",
                                        @class.Lines.Select(line => new XElement("line", new XAttribute("number", line.Number), new XAttribute("hits", line.Hits)))
                                    )
                                )
                            )
                        )
                    )
                )
            )
        );
    }
}
