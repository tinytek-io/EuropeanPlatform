using FluentAssertions;
using Xunit;

namespace CodeAnalyzers.Tests;

public sealed class RedundantNullCheckAnalyzerTests
{
    [Theory]
    [InlineData("public bool Check(string text) { return text == null; }", "text")]
    [InlineData("public bool Check(string text) { return null != text; }", "text")]
    [InlineData("public bool Check(string text) { return text is null; }", "text")]
    [InlineData("public bool Check(string text) { return text is not null; }", "text")]
    [InlineData("public int Check(string text) { return text?.Length ?? 0; }", "text")]
    [InlineData("public string Check(string text) { return text ?? \"none\"; }", "text")]
    [InlineData("public string Check(string text) { text ??= \"none\"; return text; }", "text")]
    public async Task Analyze_WhenParameterWithoutQuestionMarkIsNullChecked_ShouldReport(string members, string expression)
    {
        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal($"'{expression}' is never null here according to the nullable annotations, so this null check is redundant");
    }

    [Theory]
    [InlineData("private readonly string _name = \"name\"; public bool Check() { return _name is null; }", "_name")]
    [InlineData("public string Name { get; set; } = \"name\"; public bool Check() { return Name == null; }", "Name")]
    [InlineData("private string Name() { return \"name\"; } public int Check() { return Name()?.Length ?? 0; }", "Name()")]
    [InlineData("public bool Check() { string text = \"text\"; return text == null; }", "text")]
    public async Task Analyze_WhenMemberOrLocalDeclaredWithoutQuestionMarkIsNullChecked_ShouldReport(string members, string expression)
    {
        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal($"'{expression}' is never null here according to the nullable annotations, so this null check is redundant");
    }

    [Theory]
    [InlineData("public bool Check(string? text) { return text == null; }")]
    [InlineData("public int Check(string? text) { return text?.Length ?? 0; }")]
    [InlineData("public string Check(string? text) { return text ?? \"none\"; }")]
    [InlineData("public bool Check(int? number) { return number is null; }")]
    [InlineData("public bool Check<T>(T value) { return value is null; }")]
    [InlineData("private string? Name() { return null; } public bool Check() { return Name() is null; }")]
    public async Task Analyze_WhenTheValueCanBeNull_ShouldNotReport(string members)
    {
        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenLocalIsInferredWithVar_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private string Name() { return "name"; }

                               public string Check()
                               {
                                   var name = Name();
                                   name ??= "none";
                                   return name;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenDeclarationHasNoNullableAnnotations_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               #nullable disable
                               private string Name() { return null; }
                               #nullable enable

                               public bool Check() { return Name() is null; }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenBackingFieldOfTheFieldKeywordIsNullChecked_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public string Name
                               {
                                   get { return field is null ? "none" : field; }
                                   set;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenMemberOfAStructThatCanBeDefaultIsNullChecked_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public string Check(Dictionary<string, string> values)
                               {
                                   var pair = System.Linq.Enumerable.FirstOrDefault(values);
                                   return pair.Key == null ? "none" : pair.Key;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenLocalIsSetByAnOutArgumentThatCanBeNull_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public string Check(Dictionary<string, string> values)
                               {
                                   values.TryGetValue("key", out string value);
                                   return value is null ? "none" : value;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenParameterAllowsNull_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public string Check([System.Diagnostics.CodeAnalysis.AllowNull] string value)
                               {
                                   return value is null ? "none" : value;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenReturnValueCanBeNullByAttribute_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               [return: System.Diagnostics.CodeAnalysis.MaybeNull]
                               private string Name()
                               {
                                   return null;
                               }

                               public bool Check()
                               {
                                   return Name() is null;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenOutParameterCanBeNullWhenTheMethodReturnsFalse_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool TryFind(Dictionary<string, string> values, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string value)
                               {
                                   values.TryGetValue("key", out value);
                                   return value is not null;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenFieldIsSetByAnOutArgumentThatCanBeNull_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private string cached = "";

                               public bool Check(Dictionary<string, string> values)
                               {
                                   values.TryGetValue("key", out cached);
                                   return cached is null;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenValueOfAPropertyThatAllowsNullIsNullChecked_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private string name = "";

                               [System.Diagnostics.CodeAnalysis.AllowNull]
                               public string Name
                               {
                                   get { return name; }
                                   set { name = value is null ? "" : value; }
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenFieldIsNullCheckedInAConstructorBeforeItIsAssigned_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private string title;

                               public Probe(string text)
                               {
                                   if (title is null) title = text;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenTheCheckIsWhereNullableAnnotationsAreDisabled_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private string title = "";

                               #nullable disable
                               public bool Check()
                               {
                                   return title is null;
                               }
                               #nullable restore
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenTheTypeDefinesItsOwnEqualityOperator_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public sealed class Token
                               {
                                   public bool IsValid { get; init; }

                                   public static bool operator ==(Token? left, Token? right)
                                   {
                                       return ReferenceEquals(left, right) || (left is { IsValid: false } && right is null);
                                   }

                                   public static bool operator !=(Token? left, Token? right)
                                   {
                                       return !(left == right);
                                   }

                                   public override bool Equals(object? other)
                                   {
                                       return other is Token token && token == this;
                                   }

                                   public override int GetHashCode()
                                   {
                                       return IsValid.GetHashCode();
                                   }
                               }

                               public bool Check(Token token)
                               {
                                   return token == null;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    private static Task<string[]> FindingsAsync(string members)
    {
        return AnalyzerRunner.FindingsAsync(new RedundantNullCheckAnalyzer(), members);
    }
}
