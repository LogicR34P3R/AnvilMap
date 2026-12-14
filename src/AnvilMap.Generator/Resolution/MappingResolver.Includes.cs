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
