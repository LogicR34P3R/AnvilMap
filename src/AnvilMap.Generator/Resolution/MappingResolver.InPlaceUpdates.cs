using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private static CollectionKeyModel? ResolveCollectionKey(
        Compilation compilation,
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        ExplicitCollectionKeyMapping key,
        KindResolution resolution,
        Action<Diagnostic>? report)
    {
        var reason = TryBuildCollectionKey(compilation, declaration, destinationProperty, key, resolution, out var model);

        if (reason is not null)
        {
            ReportCollectionKeyNotApplicable(declaration, destinationProperty.Name, reason, report);
        }

        return model;
    }

    private static string? TryBuildCollectionKey(
        Compilation compilation,
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        ExplicitCollectionKeyMapping key,
        KindResolution resolution,
        out CollectionKeyModel? model)
    {
        model = null;

        const string copiedAsIs = "its elements are copied as-is, so there's no element mapping to update existing items with";

        if (resolution.Kind == PropertyMappingKind.Direct &&
            destinationProperty.Type.SpecialType != SpecialType.System_String &&
            TryGetEnumerableElement(destinationProperty.Type, out _))
        {
            return copiedAsIs;
        }

        if (resolution.Kind != PropertyMappingKind.Enumerable ||
            resolution.ElementSource is not INamedTypeSymbol elementSource ||
            resolution.ElementDestination is not INamedTypeSymbol elementDestination)
        {
            return "it isn't a collection mapped from a source collection";
        }

        if (SymbolEqualityComparer.Default.Equals(elementSource, elementDestination))
        {
            return copiedAsIs;
        }

        if (elementDestination.IsValueType)
        {
            return $"its element type '{elementDestination.ToDisplayString()}' is a value type, so existing items can't be updated in place";
        }

        if (destinationProperty.SetMethod!.IsInitOnly)
        {
            return "it's init-only, so the collection can't be updated after construction";
        }

        if (resolution.DestinationShape is CollectionShape.Array or CollectionShape.ImmutableArray ||
            !SupportsAddAndRemove(destinationProperty.Type, elementDestination))
        {
            return $"its type '{destinationProperty.Type.ToDisplayString()}' doesn't support Add and Remove";
        }

        if (declaration.MaxDepth > 0 &&
            SymbolEqualityComparer.Default.Equals(elementSource, declaration.SourceSymbol) &&
            SymbolEqualityComparer.Default.Equals(elementDestination, declaration.DestinationSymbol))
        {
            return "keyed updates aren't supported on a self-referencing collection guarded by MaxDepth";
        }

        var sourceKey = FindReadableProperty(elementSource, key.SourceElementKey);
        if (sourceKey is null)
        {
            return $"'{elementSource.ToDisplayString()}' has no readable property '{key.SourceElementKey}'";
        }

        var destinationKey = FindReadableProperty(elementDestination, key.DestinationElementKey);
        if (destinationKey is null)
        {
            return $"'{elementDestination.ToDisplayString()}' has no readable property '{key.DestinationElementKey}'";
        }

        if (compilation is CSharpCompilation csharpCompilation &&
            !csharpCompilation.ClassifyConversion(sourceKey.Type, destinationKey.Type).IsImplicit)
        {
            return $"the source key type '{sourceKey.Type.ToDisplayString()}' isn't implicitly convertible to the destination key type '{destinationKey.Type.ToDisplayString()}'";
        }

        var keyType = destinationKey.Type;
        var keyNullable = keyType.IsReferenceType ||
            keyType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

        model = new CollectionKeyModel(
            sourceKey.Name,
            destinationKey.Name,
            TypeModel.From(keyType),
            keyNullable,
            key.RemoveUnmatched);

        return null;
    }

    private static void ReportCollectionKeyNotApplicable(
        MappingDeclaration declaration, string destinationProperty, string reason, Action<Diagnostic>? report)
        => report?.Invoke(Diagnostic.Create(
            Diagnostics.MapCollectionKeyNotApplicable,
            declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
            destinationProperty,
            declaration.Source.DisplayName,
            declaration.Destination.DisplayName,
            reason));

    private static void ReportNestedReplaced(
        MappingDeclaration declaration, string destinationProperty, string reason, Action<Diagnostic>? report)
        => report?.Invoke(Diagnostic.Create(
            Diagnostics.NestedUpdateInPlaceNotApplicable,
            declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
            destinationProperty,
            declaration.Source.DisplayName,
            declaration.Destination.DisplayName,
            reason));

    private static IPropertySymbol? FindReadableProperty(INamedTypeSymbol type, string name)
        => GetInstanceProperties(type).FirstOrDefault(p => p.Name == name && p.GetMethod is not null);

    // Add must return void/bool and Remove bool, which rules out immutable collections whose
    // Add/Remove return a new instance instead of mutating.
    private static bool SupportsAddAndRemove(ITypeSymbol collection, ITypeSymbol element)
    {
        if (collection is IArrayTypeSymbol)
        {
            return false;
        }

        if (collection.TypeKind == TypeKind.Interface)
        {
            return IsGenericCollectionOf(collection, element) ||
                collection.AllInterfaces.Any(i => IsGenericCollectionOf(i, element));
        }

        return HasPublicMutator(collection, "Add", element, allowVoid: true) &&
            HasPublicMutator(collection, "Remove", element, allowVoid: false);
    }

    private static bool IsGenericCollectionOf(ITypeSymbol type, ITypeSymbol element)
        => type is INamedTypeSymbol { Name: "ICollection", TypeArguments.Length: 1 } named &&
           named.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
           SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], element);

    private static bool HasPublicMutator(ITypeSymbol type, string name, ITypeSymbol element, bool allowVoid)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (var method in current.GetMembers(name).OfType<IMethodSymbol>())
            {
                if (!method.IsStatic &&
                    method.DeclaredAccessibility == Accessibility.Public &&
                    method.Parameters.Length == 1 &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, element) &&
                    (method.ReturnType.SpecialType == SpecialType.System_Boolean ||
                        (allowVoid && method.ReturnsVoid)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
