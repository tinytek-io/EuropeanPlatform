using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodeAnalyzers;

/// <summary>
///     Reports a condition that is always true or always false. It walks the compiler's control-flow graph and tracks,
///     for every local and parameter of an integer, enum or boolean type, the range of values it can hold: a branch
///     narrows the range, an assignment resets it, and where paths meet the ranges are merged. A variable it cannot
///     follow is ignored, so a finding is only reported when every path agrees.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConstantConditionAnalyzer : DiagnosticAnalyzer
{
    private const int MaximumPasses = 12;

    private static readonly DiagnosticDescriptor Rule = new(
        "EP0002",
        "Condition is always true or always false",
        "'{0}' is always {1} here",
        "Correctness",
        DiagnosticSeverity.Warning,
        true
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationBlockAction(AnalyzeBlocks);
    }

    private static void AnalyzeBlocks(OperationBlockAnalysisContext context)
    {
        var seen = new HashSet<IOperation>();
        foreach (var block in context.OperationBlocks)
        {
            var root = block;
            while (root.Parent is not null) root = root.Parent;
            if (!seen.Add(root)) continue;

            // Code under '#if' differs between build configurations, so a condition that is constant in one of them
            // is not a finding.
            if (root.Syntax.DescendantTrivia().Any(trivia => trivia.IsKind(SyntaxKind.IfDirectiveTrivia))) continue;

            var graph = context.GetControlFlowGraph(block);
            var untracked = UntrackedSymbols(root);
            AddSymbolsWrittenThroughCaptures(graph, untracked);
            var entryFacts = Solve(graph, untracked);
            if (entryFacts is null) continue;

            var reported = new HashSet<Location>();
            foreach (var basicBlock in graph.Blocks)
            {
                if (!entryFacts.TryGetValue(basicBlock.Ordinal, out var state)) continue;
                foreach (var operation in basicBlock.Operations)
                {
                    Report(context, operation, WithoutWrittenVariables(operation, state, untracked), untracked, reported);
                    state = Apply(operation, state, untracked);
                }

                if (basicBlock.BranchValue is not null && basicBlock.ConditionKind != ControlFlowConditionKind.None)
                {
                    Report(context, basicBlock.BranchValue, WithoutWrittenVariables(basicBlock.BranchValue, state, untracked), untracked, reported);
                }
            }
        }
    }

    private static void Report(OperationBlockAnalysisContext context, IOperation operation, VariableFacts state, HashSet<ISymbol> untracked, HashSet<Location> reported)
    {
        foreach (var candidate in operation.DescendantsAndSelf())
        {
            if (candidate.IsImplicit || candidate.ConstantValue.HasValue) continue;
            if (candidate is not (IBinaryOperation or ILocalReferenceOperation or IParameterReferenceOperation)) continue;
            if (candidate.Type?.SpecialType != SpecialType.System_Boolean) continue;
            if (candidate is not IBinaryOperation && !IsCondition(candidate)) continue;
            if (Evaluate(candidate, state, untracked) is not { } value) continue;

            var location = candidate.Syntax.GetLocation();
            if (reported.Add(location)) context.ReportDiagnostic(Diagnostic.Create(Rule, location, candidate.Syntax.ToString(), value ? "true" : "false"));
        }
    }

    /// <summary>
    ///     A boolean variable is only reported where it is tested, not where it is passed on or returned.
    /// </summary>
    private static bool IsCondition(IOperation operation)
    {
        var parent = operation.Parent;
        while (parent is IUnaryOperation or IParenthesizedOperation) parent = parent.Parent;
        return parent is null or IConditionalOperation or IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr };
    }

    private static Dictionary<int, VariableFacts>? Solve(ControlFlowGraph graph, HashSet<ISymbol> untracked)
    {
        var entryFacts = new Dictionary<int, VariableFacts> { [graph.Blocks[0].Ordinal] = VariableFacts.Empty };
        for (var pass = 0; pass < MaximumPasses; pass++)
        {
            var changed = false;
            foreach (var block in graph.Blocks)
            {
                if (block.Kind != BasicBlockKind.Entry)
                {
                    // A catch or finally block has no incoming edge, because an exception can arrive from anywhere in
                    // its try block, so nothing is known when it starts.
                    var joined = block.Predecessors.IsEmpty ? VariableFacts.Empty : null;
                    foreach (var predecessor in block.Predecessors)
                    {
                        if (!entryFacts.TryGetValue(predecessor.Source.Ordinal, out var sourceVariableFacts)) continue;
                        var edgeVariableFacts = AlongEdge(predecessor, sourceVariableFacts, untracked);
                        if (edgeVariableFacts is null) continue;
                        joined = joined is null ? edgeVariableFacts : joined.Join(edgeVariableFacts);
                    }

                    if (joined is null) continue;
                    if (entryFacts.TryGetValue(block.Ordinal, out var previous) && previous.SameAs(joined)) continue;
                    entryFacts[block.Ordinal] = joined;
                    changed = true;
                }
            }

            if (!changed) return entryFacts;
        }

        return null;
    }

    private static VariableFacts? AlongEdge(ControlFlowBranch branch, VariableFacts entryVariableFacts, HashSet<ISymbol> untracked)
    {
        var source = branch.Source;
        var state = entryVariableFacts;
        foreach (var operation in source.Operations) state = Apply(operation, state, untracked);
        if (source.BranchValue is null || source.ConditionKind == ControlFlowConditionKind.None) return state;

        var whenTrue = source.ConditionKind == ControlFlowConditionKind.WhenTrue;
        var conditionHolds = branch.IsConditionalSuccessor ? whenTrue : !whenTrue;
        return Assume(source.BranchValue, conditionHolds, WithoutWrittenVariables(source.BranchValue, state, untracked), untracked);
    }

    /// <summary>
    ///     A variable written inside an expression has one value before the write and another after it. Which of the
    ///     two a condition in the same expression sees depends on the evaluation order, so nothing is assumed about it.
    /// </summary>
    private static VariableFacts WithoutWrittenVariables(IOperation operation, VariableFacts state, HashSet<ISymbol> untracked)
    {
        foreach (var write in operation.DescendantsAndSelf())
        {
            if (Tracked(WriteTarget(write), untracked) is { } symbol) state = state.Without(symbol);
        }

        return state;
    }

    private static IOperation? WriteTarget(IOperation operation)
    {
        return operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            _ => null
        };
    }

    private static VariableFacts Apply(IOperation operation, VariableFacts state, HashSet<ISymbol> untracked)
    {
        var written = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var write in operation.DescendantsAndSelf())
        {
            if (Tracked(WriteTarget(write), untracked) is not { } symbol) continue;
            // A variable written twice in one statement ('value = (value = 1) + 1') ends with the value of the write
            // that is evaluated last, which is not the order they are visited in, so nothing is assumed about it.
            var isOnlyWrite = written.Add(symbol);
            state = isOnlyWrite && write is ISimpleAssignmentOperation assignment && !UsesNamedConstant(assignment.Value) && Constant(assignment.Value) is { } constant ? state.With(symbol, ValueRange.Exactly(constant)) : state.Without(symbol);
        }

        return state;
    }

    private static VariableFacts? Assume(IOperation condition, bool holds, VariableFacts state, HashSet<ISymbol> untracked)
    {
        condition = Unwrap(condition);
        if (condition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not) return Assume(not.Operand, !holds, state, untracked);
        if (Evaluate(condition, state, untracked) is { } known) return known == holds ? state : null;

        if (Tracked(condition, untracked) is { } flag) return state.With(flag, ValueRange.Exactly(holds ? 1 : 0));
        if (Comparison(condition, untracked) is not var (symbol, comparison, constant)) return state;

        var refined = state.Get(symbol).Assume(holds ? comparison : Negate(comparison), constant);
        return refined is null ? null : state.With(symbol, refined);
    }

    private static bool? Evaluate(IOperation condition, VariableFacts state, HashSet<ISymbol> untracked)
    {
        condition = Unwrap(condition);
        if (condition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not) return !Evaluate(not.Operand, state, untracked);
        if (Tracked(condition, untracked) is { } flag) return state.Get(flag).Decide(BinaryOperatorKind.Equals, 1);
        return Comparison(condition, untracked) is var (symbol, comparison, constant) ? state.Get(symbol).Decide(comparison, constant) : null;
    }

    private static (ISymbol Symbol, BinaryOperatorKind Comparison, long Constant)? Comparison(IOperation condition, HashSet<ISymbol> untracked)
    {
        if (condition is not IBinaryOperation binary || !IsComparison(binary.OperatorKind)) return null;
        if (Tracked(binary.LeftOperand, untracked) is { } left && Constant(binary.RightOperand) is { } rightConstant) return (left, binary.OperatorKind, rightConstant);
        if (Tracked(binary.RightOperand, untracked) is { } right && Constant(binary.LeftOperand) is { } leftConstant) return (right, Mirror(binary.OperatorKind), leftConstant);
        return null;
    }

    private static ISymbol? Tracked(IOperation? operation, HashSet<ISymbol> untracked)
    {
        if (operation is null) return null;
        ISymbol? symbol = Unwrap(operation) switch
        {
            ILocalReferenceOperation { Local.IsConst: false } local => local.Local,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } parameter when !IsPrimaryConstructorParameter(parameter.Parameter) => parameter.Parameter,
            _ => null
        };
        if (symbol is null || untracked.Contains(symbol)) return null;
        var type = symbol is ILocalSymbol localSymbol ? localSymbol.Type : ((IParameterSymbol)symbol).Type;
        var isTrackable = type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Int32 or SpecialType.System_Int64
            or SpecialType.System_Int16 or SpecialType.System_Byte or SpecialType.System_Char;
        return isTrackable ? symbol : null;
    }

    /// <summary>
    ///     A primary constructor parameter lives as long as the instance, so another member can change it between two
    ///     tests.
    /// </summary>
    private static bool IsPrimaryConstructorParameter(IParameterSymbol parameter)
    {
        return parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
               && constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is TypeDeclarationSyntax);
    }

    /// <summary>
    ///     A named constant is a setting that is meant to change, so a variable that takes its value is not followed.
    /// </summary>
    private static bool UsesNamedConstant(IOperation value)
    {
        return value.DescendantsAndSelf().Any(operation => operation is ILocalReferenceOperation { Local.IsConst: true }
            or IFieldReferenceOperation { Field: { IsConst: true, ContainingType.TypeKind: not TypeKind.Enum } }
        );
    }

    private static long? Constant(IOperation operation)
    {
        return Unwrap(operation).ConstantValue is { HasValue: true, Value: { } value } ? value switch
        {
            bool boolean => boolean ? 1 : 0,
            int or long or short or byte or char => Convert.ToInt64(value),
            _ => null
        } : null;
    }

    private static IOperation Unwrap(IOperation operation)
    {
        return operation switch
        {
            IParenthesizedOperation parenthesized => Unwrap(parenthesized.Operand),
            // Only a conversion that keeps every value is looked through: '(byte)value' is a different number.
            IConversionOperation { Conversion: { IsUserDefined: false, IsImplicit: true } } conversion when !conversion.ConstantValue.HasValue => Unwrap(conversion.Operand),
            _ => operation
        };
    }

    /// <summary>
    ///     A symbol is left alone when it can change in a way this analysis does not follow: inside a lambda or local
    ///     function, through 'ref' or 'out', by a pattern or a deconstruction, in a dynamic call, or inside a try
    ///     block.
    /// </summary>
    private static HashSet<ISymbol> UntrackedSymbols(IOperation root)
    {
        var untracked = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var operation in root.DescendantsAndSelf())
        {
            switch (operation)
            {
                case IAnonymousFunctionOperation or ILocalFunctionOperation:
                case IArgumentOperation { Parameter.RefKind: not RefKind.None }:
                case IDeconstructionAssignmentOperation:
                case IAddressOfOperation:
                case ITryOperation:
                case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
                case ISimpleAssignmentOperation { IsRef: true }:
                    AddReferences(operation, untracked);
                    break;
                case IVariableDeclaratorOperation { Symbol: { IsRef: true } alias }:
                    untracked.Add(alias);
                    AddReferences(operation, untracked);
                    break;
                case IDeclarationPatternOperation { DeclaredSymbol: { } declared }:
                    untracked.Add(declared);
                    break;
            }
        }

        return untracked;
    }

    /// <summary>
    ///     An assignment whose value needs branching ('a = b &amp;&amp; c', 'a = b ? c : d') captures its target first
    ///     and writes through the capture after the branches. Conditions inside the value are evaluated in between, so
    ///     the variable is not followed at all.
    /// </summary>
    private static void AddSymbolsWrittenThroughCaptures(ControlFlowGraph graph, HashSet<ISymbol> untracked)
    {
        var operations = graph.Blocks
            .SelectMany(block => block.BranchValue is null ? block.Operations : block.Operations.Add(block.BranchValue))
            .SelectMany(operation => operation.DescendantsAndSelf())
            .ToArray();
        var writtenCaptures = new HashSet<CaptureId>(operations.Select(WriteTarget).OfType<IFlowCaptureReferenceOperation>().Select(reference => reference.Id));

        foreach (var capture in operations.OfType<IFlowCaptureOperation>())
        {
            if (writtenCaptures.Contains(capture.Id)) AddReferences(capture.Value, untracked);
        }
    }

    private static void AddReferences(IOperation operation, HashSet<ISymbol> symbols)
    {
        foreach (var reference in operation.DescendantsAndSelf())
        {
            if (reference is ILocalReferenceOperation local) symbols.Add(local.Local);
            if (reference is IParameterReferenceOperation parameter) symbols.Add(parameter.Parameter);
        }
    }

    private static bool IsComparison(BinaryOperatorKind kind)
    {
        return kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual
            or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual;
    }

    private static BinaryOperatorKind Mirror(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.LessThan => BinaryOperatorKind.GreaterThan,
            BinaryOperatorKind.LessThanOrEqual => BinaryOperatorKind.GreaterThanOrEqual,
            BinaryOperatorKind.GreaterThan => BinaryOperatorKind.LessThan,
            BinaryOperatorKind.GreaterThanOrEqual => BinaryOperatorKind.LessThanOrEqual,
            _ => kind
        };
    }

    private static BinaryOperatorKind Negate(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.Equals => BinaryOperatorKind.NotEquals,
            BinaryOperatorKind.NotEquals => BinaryOperatorKind.Equals,
            BinaryOperatorKind.LessThan => BinaryOperatorKind.GreaterThanOrEqual,
            BinaryOperatorKind.LessThanOrEqual => BinaryOperatorKind.GreaterThan,
            BinaryOperatorKind.GreaterThan => BinaryOperatorKind.LessThanOrEqual,
            _ => BinaryOperatorKind.LessThan
        };
    }
}
