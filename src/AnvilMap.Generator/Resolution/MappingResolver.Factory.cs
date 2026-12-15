using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private static FactoryModel? ResolveFactory(Compilation compilation, MappingDeclaration declaration, Action<Diagnostic>? report)
    {
        if (declaration.ExplicitFactory is not { } factory)
        {
            return null;
        }

        var method = FindFactoryMethod(compilation, declaration, factory.FactoryMethodName, declaration.ContextSymbol, out var failure);

        if (method is null)
        {
            ReportFactoryIgnored(declaration, failure!, report);
            return null;
        }

        string? template = null;
        var hasInitializer = false;
        string? projectionFailure = null;

        if (factory.ProjectionMethodName is { } projectionMethodName)
        {
            var projectionMethod = FindFactoryMethod(compilation, declaration, projectionMethodName, null, out var projectionMethodFailure);

            if (projectionMethod is null)
            {
                ReportFactoryIgnored(declaration, $"its ProjectUsing method: {projectionMethodFailure}", report);
                return null;
            }

            template = TryInlineFactoryForProjection(compilation, projectionMethod, out hasInitializer, out projectionFailure);
        }
        else if (!factory.InlineInProjection)
        {
            projectionFailure = "it's built by a [MapFactory] method, which a projection can only use when InlineInProjection = true or ProjectUsing is set";
        }
        else if (method.Parameters.Length == 2)
        {
            projectionFailure = "its [MapFactory] method takes the mapping context, which a projection has no value for (name a context-free method in ProjectUsing)";
        }
        else
        {
            template = TryInlineFactoryForProjection(compilation, method, out hasInitializer, out projectionFailure);
        }

        return new FactoryModel(
            TypeModel.From(declaration.MethodHostSymbol),
            method.Name,
            method.Parameters.Length == 2,
            template,
            hasInitializer,
            projectionFailure);
    }

    private static IMethodSymbol? FindFactoryMethod(
        Compilation compilation,
        MappingDeclaration declaration,
        string methodName,
        ITypeSymbol? context,
        out string? failure)
    {
        var source = declaration.SourceSymbol;
        var destination = declaration.DestinationSymbol;

        var match = declaration.MethodHostSymbol.GetMembers(methodName)
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic &&
                m.Parameters.Length is 1 or 2 &&
                IsImplicitlyConvertible(compilation, source, m.Parameters[0].Type) &&
                (m.Parameters.Length == 1 || AcceptsContext(compilation, context, m.Parameters[1].Type)) &&
                IsImplicitlyConvertible(compilation, m.ReturnType, destination))
            .OrderByDescending(m => m.Parameters.Length)
            .FirstOrDefault();

        if (match is null)
        {
            var contextHint = context is null ? "" : $", optionally with a '{context.ToDisplayString()}' context parameter";
            failure = $"'{declaration.MethodHostSymbol.ToDisplayString()}' has no static method '{destination.ToDisplayString()} {methodName}({source.ToDisplayString()})'{contextHint}";
            return null;
        }

        for (ISymbol? current = match; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
        {
            if (current.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                failure = $"'{match.ContainingType.ToDisplayString()}.{match.Name}' is private or protected, so generated code can't call it; make it internal or public";
                return null;
            }
        }

        failure = null;
        return match;
    }

    private static string? TryInlineFactoryForProjection(Compilation compilation, IMethodSymbol method, out bool hasInitializer, out string? failure)
    {
        hasInitializer = false;

        var methodSyntax = method.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax())
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(m => m.ExpressionBody is not null || m.Body is not null);

        var body = methodSyntax?.ExpressionBody?.Expression
            ?? (methodSyntax?.Body is { Statements: { Count: 1 } statements } && statements[0] is ReturnStatementSyntax { Expression: { } returned } ? returned : null);

        if (body is not ObjectCreationExpressionSyntax creation)
        {
            failure = $"its [MapFactory] method '{method.Name}' isn't a single 'new {method.ReturnType.Name}(...)' expression, so it can't be inlined into a projection";
            return null;
        }

        var template = TryInlineForProjection(compilation, method, out var inlineFailure);

        if (template is null)
        {
            failure = $"its [MapFactory] method '{method.Name}' can't be inlined into a projection: {inlineFailure}";
            return null;
        }

        hasInitializer = creation.Initializer is not null;
        failure = null;
        return template;
    }

    private static void ReportFactoryIgnored(MappingDeclaration declaration, string reason, Action<Diagnostic>? report)
        => report?.Invoke(Diagnostic.Create(
            Diagnostics.MapFactoryIgnored,
            declaration.AttributeLocation ?? declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
            declaration.Source.DisplayName,
            declaration.Destination.DisplayName,
            reason));
}
