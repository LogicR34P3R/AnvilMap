using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingResolver
{
    private const string MatchPoolMetadataName = "AnvilMap.MatchPool`2";

    private static string? TryBuildCollectionKey(
        Compilation compilation,
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        INamedTypeSymbol methodHost,
        ExplicitCollectionKeyMapping key,
        KindResolution resolution,
        Action<Diagnostic>? report,
        out CollectionKeyModel? model)
    {
        var reason = TryBuildCollectionKeyCore(compilation, declaration, destinationProperty, methodHost, key, resolution, report, out model);

        if (reason is not null || model is null || !key.WantsRebuild)
        {
            return reason;
        }

        reason = TryBuildRebuild(
            compilation,
            declaration,
            destinationProperty,
            methodHost,
            key,
            model,
            (INamedTypeSymbol)resolution.ElementSource!,
            (INamedTypeSymbol)resolution.ElementDestination!,
            out var rebuild);

        model = reason is null ? model with { Rebuild = rebuild } : null;
        return reason;
    }

    private static string? TryBuildRebuild(
        Compilation compilation,
        MappingDeclaration declaration,
        IPropertySymbol destinationProperty,
        INamedTypeSymbol methodHost,
        ExplicitCollectionKeyMapping key,
        CollectionKeyModel model,
        INamedTypeSymbol elementSource,
        INamedTypeSymbol elementDestination,
        out CollectionRebuildModel? rebuild)
    {
        rebuild = null;

        var emptyCollection = EmptyCollectionExpression(compilation, destinationProperty.Type, elementDestination);
        if (emptyCollection is null)
        {
            return $"its type '{destinationProperty.Type.ToDisplayString()}' has no parameterless constructor to create it with when it's null";
        }

        if (key.IsNew is not null && key.Pool is null)
        {
            return "IsNew only applies together with Pool";
        }

        string? poolMember = null;
        IMethodSymbol? isNew = null;

        if (key.Pool is not null)
        {
            if (model.MatchMethodName is not null)
            {
                return "Pool can't be combined with MatchUsing";
            }

            if (model.Parts.Count != 1)
            {
                return "Pool needs a single key property";
            }

            if (declaration.ContextSymbol is not INamedTypeSymbol context)
            {
                return "Pool names a member of the mapping context, but the mapping has no Context";
            }

            var keyType = FindReadableProperty(elementDestination, model.Parts[0].DestinationElementKey)!.Type;
            var poolType = compilation.GetTypeByMetadataName(MatchPoolMetadataName);
            var member = FindContextMember(context, key.Pool);

            if (member is null)
            {
                return $"'{context.ToDisplayString()}' has no accessible property or field '{key.Pool}'";
            }

            if (poolType is null ||
                member.Value.Type is not INamedTypeSymbol { IsGenericType: true } memberType ||
                !SymbolEqualityComparer.Default.Equals(memberType.OriginalDefinition, poolType) ||
                !SymbolEqualityComparer.Default.Equals(memberType.TypeArguments[0], keyType) ||
                !SymbolEqualityComparer.Default.Equals(memberType.TypeArguments[1], elementDestination))
            {
                return $"'{context.ToDisplayString()}.{key.Pool}' must be a MatchPool<{keyType.ToDisplayString()}, {elementDestination.ToDisplayString()}>";
            }

            poolMember = member.Value.Name;

            if (key.IsNew is not null)
            {
                isNew = methodHost.GetMembers(key.IsNew)
                    .OfType<IMethodSymbol>()
                    .Where(m => m.IsStatic &&
                        m.ReturnType.SpecialType == SpecialType.System_Boolean &&
                        m.Parameters.Length is 1 or 2 &&
                        IsImplicitlyConvertible(compilation, elementSource, m.Parameters[0].Type) &&
                        (m.Parameters.Length == 1 || AcceptsContext(compilation, declaration.ContextSymbol, m.Parameters[1].Type)))
                    .OrderByDescending(m => m.Parameters.Length)
                    .FirstOrDefault();

                if (isNew is null)
                {
                    return $"'{methodHost.ToDisplayString()}' has no static bool method '{key.IsNew}({elementSource.ToDisplayString()})'";
                }

                if (ReportIfInaccessible(isNew, destinationProperty, declaration.SourceSymbol, null))
                {
                    return $"its IsNew method '{key.IsNew}' is private or protected, so generated code can't call it";
                }
            }
        }

        if (key.ParentProperty is not null)
        {
            var parent = GetInstanceProperties(elementDestination).FirstOrDefault(p => p.Name == key.ParentProperty);

            if (parent is null || parent.SetMethod is null || parent.SetMethod.IsInitOnly)
            {
                return $"'{elementDestination.ToDisplayString()}' has no settable property '{key.ParentProperty}'";
            }

            if (!IsImplicitlyConvertible(compilation, declaration.DestinationSymbol, parent.Type))
            {
                return $"'{elementDestination.ToDisplayString()}.{key.ParentProperty}' is '{parent.Type.ToDisplayString()}', which a '{declaration.DestinationSymbol.ToDisplayString()}' can't be assigned to";
            }
        }

        if (key.OrderProperty is not null)
        {
            var order = GetInstanceProperties(elementDestination).FirstOrDefault(p => p.Name == key.OrderProperty);

            if (order is null || order.SetMethod is null || order.SetMethod.IsInitOnly || order.Type.SpecialType != SpecialType.System_Int32)
            {
                return $"'{elementDestination.ToDisplayString()}' has no settable int property '{key.OrderProperty}'";
            }
        }

        rebuild = new CollectionRebuildModel(
            poolMember,
            isNew?.Name,
            isNew is null ? null : TypeModel.From(methodHost),
            isNew?.Parameters.Length == 2,
            key.ParentProperty,
            key.OrderProperty,
            emptyCollection);

        return null;
    }

    private static (string Name, ITypeSymbol Type)? FindContextMember(INamedTypeSymbol context, string name)
    {
        for (INamedTypeSymbol? current = context; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers(name))
            {
                if (member.IsStatic || member.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
                {
                    continue;
                }

                switch (member)
                {
                    case IPropertySymbol { GetMethod: not null } property:
                        return (property.Name, property.Type);
                    case IFieldSymbol field:
                        return (field.Name, field.Type);
                }
            }
        }

        return null;
    }

    private static string? EmptyCollectionExpression(Compilation compilation, ITypeSymbol collectionType, ITypeSymbol element)
    {
        if (collectionType.TypeKind == TypeKind.Interface)
        {
            var list = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1")?.Construct(element);
            return list is not null && IsImplicitlyConvertible(compilation, list, collectionType)
                ? $"new {list.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}()"
                : null;
        }

        return collectionType is INamedTypeSymbol { IsAbstract: false } named &&
               named.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public)
            ? $"new {named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}()"
            : null;
    }
}
