using FluentAssertions;
using Xunit;

namespace CodeAnalyzers.Tests;

public sealed class ConstantConditionAnalyzerTests
{
    [Fact]
    public async Task Analyze_WhenFlagIsOnlyEverTrue_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   var flag = true;
                                   if (value > 5) Console.WriteLine(value);
                                   if (flag) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'flag' is always true here");
    }

    [Fact]
    public async Task Analyze_WhenConditionIsImpliedByTheOuterBranch_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value > 10)
                                   {
                                       if (value > 5) return 1;
                                   }

                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'value > 5' is always true here");
    }

    [Fact]
    public async Task Analyze_WhenTwoConditionsContradictEachOther_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value > 5 && value < 3) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'value < 3' is always false here");
    }

    [Fact]
    public async Task Analyze_WhenConditionIsRepeatedAfterAnEarlyReturn_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value == 0) return 0;
                                   if (value == 0) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'value == 0' is always false here");
    }

    [Fact]
    public async Task Analyze_WhenBooleanIsKnownFromAnEarlierGuard_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(string text)
                               {
                                   var isLong = text.Length > 3;
                                   if (!isLong) return 0;
                                   if (isLong) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'isLong' is always true here");
    }

    [Fact]
    public async Task Analyze_WhenElseIfRepeatsTheEnumCondition_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(Kind kind)
                               {
                                   if (kind == Kind.One) return 1;
                                   else if (kind == Kind.One) return 2;
                                   return 3;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'kind == Kind.One' is always false here");
    }

    [Fact]
    public async Task Analyze_WhenConstantIsOnTheLeftSide_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value < 3) return 0;
                                   if (3 > value) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'3 > value' is always false here");
    }

    [Fact]
    public async Task Analyze_WhenBothBranchesAssignAValueOutsideTheComparedOne_ShouldReport()
    {
        // Arrange
        const string members = """
                               public int Check(bool first)
                               {
                                   int state;
                                   if (first) state = 1;
                                   else state = 2;
                                   if (state == 3) return 0;
                                   return state;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().Equal("'state == 3' is always false here");
    }

    [Fact]
    public async Task Analyze_WhenCounterChangesInALoop_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int[] values)
                               {
                                   var count = 0;
                                   foreach (var value in values)
                                   {
                                       if (value > 0) count++;
                                   }

                                   if (count == 0) return -1;
                                   return count;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenFlagIsSetInALoop_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check(int[] values)
                               {
                                   var found = false;
                                   for (var index = 0; index < values.Length; index++)
                                   {
                                       if (values[index] == 3) found = true;
                                   }

                                   if (found) return true;
                                   var retries = 0;
                                   while (retries < 3)
                                   {
                                       retries++;
                                   }

                                   return retries == 3;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenFlagIsAssignedFromACombinedConditionInALoop_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(string[] lines)
                               {
                                   var inSection = false;
                                   var count = 0;
                                   foreach (var line in lines)
                                   {
                                       if (line.StartsWith("["))
                                       {
                                           inSection = line.Length > 2 && line.EndsWith("]");
                                           continue;
                                       }

                                       if (inSection) count++;
                                   }

                                   return count;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenSwitchAssignsTheVariable_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   var result = 0;
                                   switch (value)
                                   {
                                       case 1: result = 10; break;
                                       case 2: result = 20; break;
                                   }

                                   if (result == 0) return -1;
                                   return result;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsChangedInsideALambda_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check(List<int> values)
                               {
                                   var found = false;
                                   values.ForEach(value => { if (value == 3) found = true; });
                                   if (found) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsPassedAsAnOutArgument_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(string text)
                               {
                                   var number = 0;
                                   int.TryParse(text, out number);
                                   if (number == 0) return -1;
                                   return number;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedInsideATryBlock_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check(string text)
                               {
                                   var parsed = false;
                                   try
                                   {
                                       int.Parse(text);
                                       parsed = true;
                                   }
                                   catch (FormatException)
                                   {
                                   }

                                   if (parsed) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsReassignedBetweenTheConditions_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value == 0) return 0;
                                   value = value - 1;
                                   if (value == 0) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedInsideTheLoopCondition_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(Queue<int> queue)
                               {
                                   var value = 0;
                                   var sum = 0;
                                   while ((value = queue.Dequeue()) > 0)
                                   {
                                       sum += value;
                                   }

                                   if (value == 0) return sum;
                                   return -1;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsChangedInTheSameStatementAsTheCondition_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check()
                               {
                                   var count = 0;
                                   if (Math.Max(count++, 0) == 0 & count == 0) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenConditionUsesAConstant_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   const bool isEnabled = true;
                                   if (isEnabled) return value;
                                   while (true)
                                   {
                                       if (value > 100) return value;
                                       value += 10;
                                   }
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenPrimaryConstructorParameterIsChangedByAnotherMember_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public sealed class Poller(bool stopped)
                               {
                                   public void Stop()
                                   {
                                       stopped = true;
                                   }

                                   public int Run()
                                   {
                                       stopped = false;
                                       var rounds = 0;
                                       while (!stopped) rounds += Wait();
                                       return rounds;
                                   }

                                   private static int Wait()
                                   {
                                       return 1;
                                   }
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedFromAConditionalExpressionThatTestsIt_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int remaining)
                               {
                                   remaining = remaining > 0 ? remaining - 1 : throw new InvalidOperationException();
                                   if (remaining > 0) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenComparedValueIsNarrowedByAnExplicitCast_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(int value)
                               {
                                   if (value > 255)
                                   {
                                       if ((byte)value < 10) return 1;
                                   }

                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsChangedThroughARefLocal_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check()
                               {
                                   var value = 0;
                                   ref var alias = ref value;
                                   alias = 5;
                                   if (value == 0) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsWrittenTwiceInOneStatement_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check()
                               {
                                   var value = 0;
                                   value = (value = 1) + 1;
                                   if (value == 1) return 1;
                                   return 2;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedOnAPathThatIsOnlyReachedThroughACatchBlock_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public int Check(string[] texts)
                               {
                                   var count = 0;
                                   var failedBefore = false;
                                   foreach (var text in texts)
                                   {
                                       if (failedBefore) count++;
                                       try
                                       {
                                           int.Parse(text);
                                           continue;
                                       }
                                       catch (FormatException)
                                       {
                                       }

                                       failedBefore = true;
                                   }

                                   return count;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedInsideConditionalCompilation_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check()
                               {
                                   var verbose = false;
                               #if DEBUG
                                   verbose = true;
                               #endif
                                   if (verbose) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsAssignedFromANamedConstant_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               private const int MaximumRetries = 0;

                               public bool Check()
                               {
                                   var limit = MaximumRetries;
                                   if (limit > 0) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyze_WhenVariableIsSetByAnOutArgumentOfADynamicCall_ShouldNotReport()
    {
        // Arrange
        const string members = """
                               public bool Check(dynamic source)
                               {
                                   var found = false;
                                   source.TryGet("key", out found);
                                   if (found) return true;
                                   return false;
                               }
                               """;

        // Act
        var findings = await FindingsAsync(members);

        // Assert
        findings.Should().BeEmpty();
    }

    private static Task<string[]> FindingsAsync(string members)
    {
        return AnalyzerRunner.FindingsAsync(new ConstantConditionAnalyzer(), members);
    }
}
