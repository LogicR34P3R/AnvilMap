using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private static IReadOnlyList<PolymorphicIncludeModel>? ResolveIncludes(
        Compilation compilation,
        MappingGraph graph,
        MappingDeclaration declaration,
        Action<Diagnostic>? report)
    {
        if (declaration.ExplicitIncludes is not { Count: > 0 } explicitIncludes)
        {
            return null;
        }

        var groupedByDerivedSource = explicitIncludes
            .Where(x => x.Predicate is null)
            .GroupBy(x => x.DerivedSourceSymbol, SymbolEqualityComparer.Default)
            .ToArray();

        foreach (var group in groupedByDerivedSource)
        {
            if (group.Count() <= 1)
            {
                continue;
            }

            report?.Invoke(Diagnostic.Create(
                Diagnostics.DuplicateMapInclude,
                declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName,
                ((INamedTypeSymbol)group.Key!).ToDisplayString()));
        }

        var results = new List<PolymorphicIncludeModel>();

        foreach (var include in explicitIncludes.Where(x => x.Predicate is not null))
        {
            if (ResolvePredicateInclude(compilation, graph, declaration, include, report) is { } resolved)
            {
                results.Add(resolved);
            }
        }

        foreach (var group in groupedByDerivedSource)
        {
            var include = group.Last();
            var sourceDerives = DerivesFrom(
                include.DerivedSourceSymbol, declaration.SourceSymbol);
            var destinationDerives = DerivesFrom(
                include.DerivedDestinationSymbol, declaration.DestinationSymbol);

            if (!sourceDerives || !destinationDerives)
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.MapIncludeNotDerived,
                    declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                    include.DerivedSourceType.DisplayName,
                    include.DerivedDestinationType.DisplayName,
                    declaration.Source.DisplayName,
                    declaration.Destination.DisplayName));
                continue;
            }

            if (!graph.TryGetMapping(
                    include.DerivedSourceSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    include.DerivedDestinationSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    out var derivedDeclaration))
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.MapIncludeMissingOwnMapping,
                    declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                    include.DerivedSourceType.DisplayName,
                    include.DerivedDestinationType.DisplayName));
                continue;
            }

            if (!TryResolveContextPassing(compilation, declaration, derivedDeclaration, $"The [MapInclude] for '{include.DerivedSourceType.DisplayName}'", report, out var passContext))
            {
                continue;
            }

            results.Add(new PolymorphicIncludeModel(include.DerivedSourceType, include.DerivedDestinationType, passContext, InheritanceDepth(include.DerivedSourceSymbol), derivedDeclaration.CustomMethodName, derivedDeclaration.ExplicitIncludes is { Count: > 0 }));
        }

        // Most-derived first: a switch arm for a base type placed earlier would subsume it (CS8510).
        return results.Count > 0 ? results.OrderByDescending(x => x.SourceDepth).ToList() : null;
    }

    private static PolymorphicIncludeModel? ResolvePredicateInclude(
        Compilation compilation,
        MappingGraph graph,
        MappingDeclaration declaration,
        ExplicitIncludeMapping include,
        Action<Diagnostic>? report)
    {
        string? Invalid(string reason)
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.MapIncludeWhenInvalid,
                declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                include.DerivedDestinationType.DisplayName,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName,
                reason));
            return null;
        }

        if (!DerivesFrom(include.DerivedDestinationSymbol, declaration.DestinationSymbol))
        {
            Invalid($"'{include.DerivedDestinationType.DisplayName}' doesn't derive from '{declaration.Destination.DisplayName}'");
            return null;
        }

        if (!graph.TryGetMapping(
                declaration.SourceSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                include.DerivedDestinationSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                out var derivedDeclaration))
        {
            Invalid($"there's no mapping from '{declaration.Source.DisplayName}' to '{include.DerivedDestinationType.DisplayName}'; declare one with [MapTo]/[MapFrom]");
            return null;
        }

        var host = declaration.MethodHostSymbol;
        var method = host.GetMembers(include.Predicate!)
            .OfType<IMethodSymbol>()
            .Where(m => m.IsStatic &&
                m.ReturnType.SpecialType == SpecialType.System_Boolean &&
                m.Parameters.Length is 1 or 2 &&
                IsImplicitlyConvertible(compilation, declaration.SourceSymbol, m.Parameters[0].Type) &&
                (m.Parameters.Length == 1 || AcceptsContext(compilation, declaration.ContextSymbol, m.Parameters[1].Type)))
            .OrderByDescending(m => m.Parameters.Length)
            .FirstOrDefault();

        if (method is null)
        {
            Invalid($"'{host.ToDisplayString()}' has no static bool method '{include.Predicate}({declaration.Source.DisplayName})'");
            return null;
        }

        for (ISymbol? current = method; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
        {
            if (current.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                Invalid($"its predicate '{include.Predicate}' is private or protected, so generated code can't call it");
                return null;
            }
        }

        if (!TryResolveContextPassing(compilation, declaration, derivedDeclaration, $"The [MapIncludeWhen] for '{include.DerivedDestinationType.DisplayName}'", report, out var passContext))
        {
            return null;
        }

        var acceptsContext = method.Parameters.Length == 2;
        string? template = null;
        string failure;

        if (!include.InlineInProjection)
        {
            failure = $"its [MapIncludeWhen] predicate '{include.Predicate}' isn't inlined; set InlineInProjection = true to project it";
        }
        else if (acceptsContext)
        {
            failure = $"its [MapIncludeWhen] predicate '{include.Predicate}' takes the mapping context, which a projection doesn't have";
        }
        else
        {
            template = TryInlineForProjection(compilation, method, out var inlineFailure);
            failure = template is null
                ? $"its [MapIncludeWhen] predicate '{include.Predicate}' can't be inlined: {inlineFailure}"
                : "";
        }

        return new PolymorphicIncludeModel(
            include.DerivedSourceType,
            include.DerivedDestinationType,
            passContext,
            int.MaxValue,
            derivedDeclaration.CustomMethodName,
            derivedDeclaration.ExplicitIncludes is { Count: > 0 },
            new IncludePredicateModel(
                $"{host.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{method.Name}",
                acceptsContext,
                template,
                failure));
    }

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol ancestor)
    {
        if (ancestor.TypeKind == TypeKind.Interface)
        {
            return type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, ancestor));
        }

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static int InheritanceDepth(INamedTypeSymbol type)
    {
        var depth = type.AllInterfaces.Length;

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            depth++;
        }

        return depth;
    }
}
