using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AnvilMap.Generator;

// [MapUsing] InlineInProjection and [MapCondition] IncludeInProjection: splice an eligible
// method's body into a projection expression instead of calling it. Only a single-expression
// body qualifies; anything else (or anything this rewriter can't safely qualify/substitute) is
// reported, and the caller falls back to a call (converter) or leaves the property out (condition).
internal static partial class MappingResolver
{
    // Replaced with the real call-site expression once known, in MappingEmitter.Projection.cs.
    internal const string InlineConverterSourcePlaceholder = "__AnvilMapInlineConverterSource__";

    private static string? TryInlineConverterForProjection(
        Compilation compilation,
        IMethodSymbol converterMethod,
        IPropertySymbol destinationProperty,
        INamedTypeSymbol source,
        INamedTypeSymbol destination,
        Action<Diagnostic>? report)
    {
        var template = TryInlineForProjection(compilation, converterMethod, out var failureReason);

        if (template is null)
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.MapUsingInlineNotEligible,
                destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                destinationProperty.Name,
                $"{source.ToDisplayString()}.{converterMethod.Name}",
                failureReason));
        }

        return template;
    }

    // Null when the condition isn't opted into projections or can't be inlined (AM037).
    private static string? TryInlineConditionForProjection(
        Compilation compilation,
        ConditionResolution condition,
        IPropertySymbol destinationProperty,
        INamedTypeSymbol source,
        INamedTypeSymbol destination,
        Action<Diagnostic>? report)
    {
        if (!condition.IncludeInProjection || condition.Method is not { } method)
        {
            return null;
        }

        string failureReason;

        if (condition.AcceptsDestination)
        {
            failureReason = "it takes the destination, which a projection doesn't have - only the bool Method(TSource) form can be projected";
        }
        else if (condition.AcceptsContext)
        {
            failureReason = "it takes the mapping context, which a projection doesn't have - only the bool Method(TSource) form can be projected";
        }
        else if (TryInlineForProjection(compilation, method, out failureReason) is { } template)
        {
            return template;
        }

        report?.Invoke(Diagnostic.Create(
            Diagnostics.MapConditionProjectionNotEligible,
            destinationProperty.Locations.FirstOrDefault() ?? Location.None,
            destinationProperty.Name,
            $"{source.ToDisplayString()} -> {destination.ToDisplayString()}",
            method.Name,
            failureReason));

        return null;
    }

    // Splices a static single-parameter method's single-expression body, with the parameter
    // replaced by InlineConverterSourcePlaceholder.
    private static string? TryInlineForProjection(Compilation compilation, IMethodSymbol method, out string failureReason)
    {
        var methodSyntax = method.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax())
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => m.ExpressionBody is not null || m.Body is not null);

        if (methodSyntax is null)
        {
            failureReason = "its declaration has no available source to inline (e.g. it's declared in a referenced assembly, or is a partial method with no implementing body)";
            return null;
        }

        var bodyExpression = methodSyntax.ExpressionBody?.Expression;

        if (bodyExpression is null && methodSyntax.Body is { } block && block.Statements.Count == 1 &&
            block.Statements[0] is ReturnStatementSyntax { Expression: { } returnExpression })
        {
            bodyExpression = returnExpression;
        }

        if (bodyExpression is null)
        {
            failureReason = "its body isn't a single expression (an expression-bodied member, or a block with exactly one return statement is required)";
            return null;
        }

        var semanticModel = compilation.GetSemanticModel(methodSyntax.SyntaxTree);
        var rewriter = new ParameterInliningRewriter(semanticModel, method.Parameters[0]);
        var rewritten = rewriter.Visit(bodyExpression) ?? bodyExpression;

        if (rewriter.FailureReason is { } reason)
        {
            failureReason = reason;
            return null;
        }

        failureReason = "";
        return rewritten.ToString();
    }

    // Converter methods are always static, so there's no implicit `this` receiver to handle.
    private sealed class ParameterInliningRewriter : CSharpSyntaxRewriter
    {
        private readonly SemanticModel _semanticModel;
        private readonly IParameterSymbol _parameter;

        public string? FailureReason { get; private set; }

        public ParameterInliningRewriter(SemanticModel semanticModel, IParameterSymbol parameter)
        {
            _semanticModel = semanticModel;
            _parameter = parameter;
        }

        public override SyntaxNode? VisitGenericName(GenericNameSyntax node)
        {
            FailureReason ??= "its body references a generic type or method, which inlining doesn't support yet";
            return node;
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (FailureReason is not null)
            {
                return node;
            }

            // Right-hand side of a dot/named-argument name - not a symbol lookup root.
            if (IsNonRootNamePosition(node))
            {
                return node;
            }

            // nameof(x.Y) needs a simple designator, not an arbitrary substituted expression.
            if (IsInsideNameofArgument(node))
            {
                FailureReason = "its body contains a nameof(...) expression, which can't be safely inlined";
                return node;
            }

            var symbolInfo = _semanticModel.GetSymbolInfo(node);
            var symbol = symbolInfo.Symbol
                ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);

            if (symbol is null)
            {
                FailureReason = $"a reference to '{node.Identifier.Text}' in its body couldn't be resolved to exactly one symbol";
                return node;
            }

            // Bare identifier standing in for another bare identifier - no parens needed here;
            // MappingEmitter.Projection.cs wraps the real substituted expression once, later.
            if (SymbolEqualityComparer.Default.Equals(symbol, _parameter))
            {
                return SyntaxFactory.IdentifierName(InlineConverterSourcePlaceholder).WithTriviaFrom(node);
            }

            switch (symbol)
            {
                // Self-contained wherever the expression is spliced - needs no qualification.
                case ILocalSymbol:
                case IParameterSymbol:
                case IRangeVariableSymbol:
                case INamespaceSymbol:
                    return node;

                // Not addressable outside the method that declares it.
                case ITypeParameterSymbol:
                    FailureReason = $"its body references the type parameter '{symbol.Name}', which can't be inlined outside the converter method itself";
                    return node;

                default:
                    // Private/protected members aren't reachable from the generated file.
                    if (symbol.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
                    {
                        FailureReason = $"its body references '{symbol.Name}', which is {symbol.DeclaredAccessibility.ToString().ToLowerInvariant()} and wouldn't be accessible from the generated projection code";
                        return node;
                    }

                    // Fully qualify so the reference still resolves once spliced elsewhere.
                    // FullyQualifiedFormat doesn't prepend a containing type for a member symbol
                    // (only for a type symbol), so that part is added by hand below.
                    var qualified = symbol is INamedTypeSymbol namedType
                        ? namedType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                        : symbol.ContainingType is { } containingType
                            ? $"{containingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{symbol.Name}"
                            : symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    return (symbol is INamedTypeSymbol ? SyntaxFactory.ParseTypeName(qualified) : SyntaxFactory.ParseExpression(qualified)).WithTriviaFrom(node);
            }
        }

        private static bool IsNonRootNamePosition(IdentifierNameSyntax node)
            => node.Parent switch
            {
                MemberAccessExpressionSyntax memberAccess => memberAccess.Name == node,
                QualifiedNameSyntax qualifiedName => qualifiedName.Right == node,
                MemberBindingExpressionSyntax memberBinding => memberBinding.Name == node,
                NameColonSyntax nameColon => nameColon.Name == node,
                NameEqualsSyntax nameEquals => nameEquals.Name == node,
                AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer } assignment =>
                    assignment.Left == node && initializer.IsKind(SyntaxKind.ObjectInitializerExpression),
                _ => false
            };

        private static bool IsInsideNameofArgument(SyntaxNode node)
        {
            for (var current = node.Parent; current is not null; current = current.Parent)
            {
                if (current is InvocationExpressionSyntax
                    {
                        Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }
                    })
                {
                    return true;
                }
            }

            return false;
        }
    }
}
