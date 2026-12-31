using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodeAnalyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RedundantNullCheckAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "EP0001",
        "Null check of an expression that is never null",
        "'{0}' is never null here according to the nullable annotations, so this null check is redundant",
        "Correctness",
        DiagnosticSeverity.Warning,
        true
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            AnalyzeNode,
            SyntaxKind.EqualsExpression,
            SyntaxKind.NotEqualsExpression,
            SyntaxKind.IsPatternExpression,
            SyntaxKind.ConditionalAccessExpression,
            SyntaxKind.CoalesceExpression,
            SyntaxKind.CoalesceAssignmentExpression
        );
    }

    private static void AnalyzeNode(SyntaxNodeAnalysisContext context)
    {
        var checkedExpression = context.Node switch
        {
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce => coalesce.Left,
            BinaryExpressionSyntax binary when IsNullLiteral(binary.Right) => binary.Left,
            BinaryExpressionSyntax binary when IsNullLiteral(binary.Left) => binary.Right,
            IsPatternExpressionSyntax isPattern when IsNullPattern(isPattern.Pattern) => isPattern.Expression,
            ConditionalAccessExpressionSyntax conditionalAccess => conditionalAccess.Expression,
            AssignmentExpressionSyntax assignment => assignment.Left,
            _ => null
        };
        if (checkedExpression is null) return;
        // Where nullable annotations are switched off the compiler does not keep the promise of a declaration.
        if (!context.SemanticModel.GetNullableContext(context.Node.SpanStart).AnnotationsEnabled()) return;

        // An equality operator written by hand may treat a value as equal to null. The one a record gets is left in.
        if (context.Node is BinaryExpressionSyntax && context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator, IsImplicitlyDeclared: false }) return;

        var typeInfo = context.SemanticModel.GetTypeInfo(checkedExpression, context.CancellationToken);
        if (typeInfo.Type is not { IsReferenceType: true, TypeKind: not TypeKind.TypeParameter }) return;
        // Only a declaration that promises a value is reported: a parameter, field, property or return type written
        // without '?'. A local inferred with 'var' is left alone, because the compiler also treats values from
        // assemblies without nullable annotations as never null.
        var symbol = context.SemanticModel.GetSymbolInfo(checkedExpression, context.CancellationToken).Symbol;
        if (DeclaredAnnotation(symbol) != NullableAnnotation.NotAnnotated) return;

        if (context.Node is IsPatternExpressionSyntax)
        {
            // For an 'is' pattern the semantic model reports the state after the test, so the declaration alone
            // decides. That is not enough where the value can be null whatever its declaration says: a local or a
            // field set by an 'out' argument, an 'out' or 'ref' parameter, and a member in its own constructor.
            if (symbol is ILocalSymbol or IParameterSymbol { RefKind: not RefKind.None }) return;
            if (symbol is IFieldSymbol or IPropertySymbol && IsInConstructorOrPassedByReference(context, symbol)) return;
        }
        else if (typeInfo.Nullability.FlowState != NullableFlowState.NotNull)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Node.GetLocation(), checkedExpression.ToString()));
    }

    private static NullableAnnotation? DeclaredAnnotation(ISymbol? symbol)
    {
        if (symbol is null || AllowsNullByAttribute(symbol)) return null;
        // A struct can be 'default', which leaves its members null whatever they promise.
        if (symbol is IFieldSymbol or IPropertySymbol && symbol.ContainingType.IsValueType) return null;

        return symbol switch
        {
            ILocalSymbol local => local.NullableAnnotation,
            IParameterSymbol parameter => parameter.NullableAnnotation,
            // The backing field behind the 'field' keyword starts out null whatever the property promises.
            IFieldSymbol { IsImplicitlyDeclared: true } => null,
            IFieldSymbol field => field.NullableAnnotation,
            IPropertySymbol property => property.NullableAnnotation,
            IMethodSymbol method => method.ReturnNullableAnnotation,
            _ => null
        };
    }

    private static bool IsInConstructorOrPassedByReference(SyntaxNodeAnalysisContext context, ISymbol symbol)
    {
        var member = context.Node.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if (member is null or ConstructorDeclarationSyntax) return true;

        return member.DescendantNodes().OfType<ArgumentSyntax>()
            .Where(argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None))
            .Any(argument => SymbolEqualityComparer.Default.Equals(context.SemanticModel.GetSymbolInfo(argument.Expression, context.CancellationToken).Symbol, symbol));
    }

    private static bool AllowsNullByAttribute(ISymbol symbol)
    {
        // The 'value' of a property setter takes the attributes of its property.
        if (symbol is IParameterSymbol { IsImplicitlyDeclared: true, ContainingSymbol: IMethodSymbol { AssociatedSymbol: IPropertySymbol property } }) symbol = property;

        var attributes = symbol is IMethodSymbol method ? method.GetReturnTypeAttributes() : symbol.GetAttributes();
        return attributes.Any(attribute => attribute.AttributeClass?.Name is "AllowNullAttribute" or "MaybeNullAttribute");
    }

    private static bool IsNullLiteral(ExpressionSyntax expression)
    {
        return expression.IsKind(SyntaxKind.NullLiteralExpression);
    }

    private static bool IsNullPattern(PatternSyntax pattern)
    {
        return pattern switch
        {
            ConstantPatternSyntax constant => IsNullLiteral(constant.Expression),
            UnaryPatternSyntax { Pattern: ConstantPatternSyntax constant } => IsNullLiteral(constant.Expression),
            _ => false
        };
    }
}
