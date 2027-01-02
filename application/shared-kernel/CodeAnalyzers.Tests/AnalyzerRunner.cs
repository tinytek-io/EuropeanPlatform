using System.Collections.Immutable;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodeAnalyzers.Tests;

internal static class AnalyzerRunner
{
    private static readonly ImmutableArray<MetadataReference> PlatformReferences =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(MetadataReference (path) => MetadataReference.CreateFromFile(path))
    ];

    /// <summary>
    ///     Compiles the members inside a class with nullable annotations enabled and returns the message of every
    ///     finding, in source order. An exception inside the analyzer comes back as a finding too, so it fails the
    ///     test.
    /// </summary>
    public static async Task<string[]> FindingsAsync(DiagnosticAnalyzer analyzer, string members)
    {
        var source = $$"""
                       using System;
                       using System.Collections.Generic;

                       public enum Kind { One, Two }

                       public class Probe
                       {
                       {{members}}
                       }
                       """;
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        var compilation = CSharpCompilation.Create("Probe", [CSharpSyntaxTree.ParseText(source)], PlatformReferences, options);
        compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
        return [.. diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).Select(diagnostic => diagnostic.GetMessage())];
    }
}
