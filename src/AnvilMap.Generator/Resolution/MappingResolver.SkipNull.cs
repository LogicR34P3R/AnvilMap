using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    // Checked at runtime regardless of nullable annotations: patch DTOs are often deserialized
    // into non-annotated properties that still arrive as null.
    private static bool CanBeNull(ITypeSymbol type)
        => !type.IsValueType || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    private static IReadOnlyList<string>? ResolveSkipNullSourcePaths(
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        IReadOnlyList<IPropertySymbol> sourcePath,
        string? defaultValue,
        Action<Diagnostic>? report)
    {
        if (!declaration.SkipNullSourceValues)
        {
            return null;
        }

        var paths = new List<string>();

        for (var i = 0; i < sourcePath.Count; i++)
        {
            if (CanBeNull(sourcePath[i].Type))
            {
                paths.Add(string.Join(".", sourcePath.Take(i + 1).Select(p => p.Name)));
            }
        }

        if (paths.Count == 0 || ReportDefaultOverridesSkipNull(declaration, destinationProperty, defaultValue, report))
        {
            return null;
        }

        return paths;
    }

    private static bool ResolveSkipNullConvertedValue(
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        IMethodSymbol converter,
        string? defaultValue,
        Action<Diagnostic>? report)
        => declaration.SkipNullSourceValues &&
           CanBeNull(converter.ReturnType) &&
           !ReportDefaultOverridesSkipNull(declaration, destinationProperty, defaultValue, report);

    private static bool ReportDefaultOverridesSkipNull(
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        string? defaultValue,
        Action<Diagnostic>? report)
    {
        if (defaultValue is null)
        {
            return false;
        }

        report?.Invoke(Diagnostic.Create(
            Diagnostics.DefaultOverridesSkipNull,
            destinationProperty.Locations.FirstOrDefault() ?? Location.None,
            destinationProperty.Name,
            declaration.Source.DisplayName,
            declaration.Destination.DisplayName));

        return true;
    }
}
