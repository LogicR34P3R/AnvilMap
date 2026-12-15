using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator;

// Reads one [MapTo]- or [MapFrom]-decorated type's attributes into MappingDeclaration values
// (one per [MapTo]/[MapFrom]). Only reads attribute data - destination properties are resolved
// separately by MappingResolver.
internal static class MappingDiscovery
{
    // [MapTo] lives on the source type and names its destination; [MapFrom] lives on the
    // destination type and names its source. Either way, the type carrying the attribute is
    // also where companion attributes ([MapProperty]/[MapCondition]/[MapUsing]/[MapDefault])
    // and any named condition/converter method are looked up (MethodHostSymbol) - only which
    // side is Source vs Destination in the resulting declaration differs.
    public static ImmutableArray<MappingDeclaration> Discover(GeneratorAttributeSyntaxContext context)
        => DiscoverCore(context, GeneratorConstants.MapToAttribute, DeclaringSide.Source);

    public static ImmutableArray<MappingDeclaration> DiscoverFrom(GeneratorAttributeSyntaxContext context)
        => DiscoverCore(context, GeneratorConstants.MapFromAttribute, DeclaringSide.Destination);

    // [MapBetween] names both sides; the decorated class is only the method host.
    public static ImmutableArray<MappingDeclaration> DiscoverBetween(GeneratorAttributeSyntaxContext context)
        => DiscoverCore(context, GeneratorConstants.MapBetweenAttribute, DeclaringSide.Neither);

    private enum DeclaringSide
    {
        Source,
        Destination,
        Neither,
    }

    private static ImmutableArray<MappingDeclaration> DiscoverCore(
        GeneratorAttributeSyntaxContext context, string mapAttributeName, DeclaringSide declaringSide)
    {
        if (context.TargetSymbol is not INamedTypeSymbol declaringSymbol)
        {
            return ImmutableArray<MappingDeclaration>.Empty;
        }

        var mapAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == mapAttributeName)
            .ToArray();

        var mapPropertyAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapPropertyAttribute)
            .ToArray();

        var mapConditionAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapConditionAttribute)
            .ToArray();

        var mapUsingAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapUsingAttribute)
            .ToArray();

        var mapFactoryAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapFactoryAttribute)
            .ToArray();

        var mapDefaultAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapDefaultAttribute)
            .ToArray();

        var mapCollectionKeyAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapCollectionKeyAttribute)
            .ToArray();

        var mapIgnorePropertyAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapIgnorePropertyAttribute)
            .ToArray();

        var mapIncludeAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapIncludeAttribute)
            .ToArray();

        var mapIncludeWhenAttributes = declaringSymbol.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapIncludeWhenAttribute)
            .ToArray();

        var result = ImmutableArray.CreateBuilder<MappingDeclaration>();

        // Each [MapTo]/[MapFrom] names its own other-side type, so per-property attributes
        // below are matched against the *current* attribute's other side, not collected
        // wholesale.
        foreach (var mapAttribute in mapAttributes)
        {
            if (!TryGetPair(mapAttribute, declaringSymbol, declaringSide, out var sourceSymbol, out var destinationSymbol))
            {
                continue;
            }

            // Companion attributes name the destination, except alongside [MapFrom], where
            // they name the source (the side the attribute's own argument names).
            var otherSide = declaringSide == DeclaringSide.Destination ? sourceSymbol : destinationSymbol;


            var explicitProperties = ExtractMatching(mapPropertyAttributes, otherSide, TryCreatePropertyMapping);
            var explicitConditions = ExtractMatching(mapConditionAttributes, otherSide, TryCreateConditionMapping);
            var explicitConverters = ExtractMatching(mapUsingAttributes, otherSide, TryCreateConverterMapping);
            var explicitDefaults = ExtractMatching(mapDefaultAttributes, otherSide, TryCreateDefaultMapping);
            var explicitFactory = ExtractMatching(mapFactoryAttributes, otherSide, TryCreateFactoryMapping, 2).FirstOrDefault();
            var explicitIncludes = ExtractMatching(mapIncludeWhenAttributes, otherSide, a => TryCreateIncludeWhenMapping(a, sourceSymbol))
                .Concat(ExtractMatching(mapIncludeAttributes, otherSide, TryCreateIncludeMapping))
                .ToList();
            var explicitCollectionKeys = ExtractMatching(mapCollectionKeyAttributes, otherSide, TryCreateCollectionKeyMapping, 2, 4);
            var explicitIgnores = ExtractMatching(mapIgnorePropertyAttributes, otherSide, a => a.ConstructorArguments[1].Value as string, 2);

            var generateReverse = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "GenerateReverse")
                .Value.Value as bool? ?? false;

            var maxDepth = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "MaxDepth")
                .Value.Value as int? ?? 0;

            var updateNestedInPlace = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "UpdateNestedInPlace")
                .Value.Value as bool? ?? false;

            var skipNullSourceValues = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "SkipNullSourceValues")
                .Value.Value as bool? ?? false;

            var contextType = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "Context")
                .Value.Value as ITypeSymbol;

            var methodName = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "MethodName")
                .Value.Value as string;

            var reverseMethodName = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "ReverseMethodName")
                .Value.Value as string;

            var replaceOnTypeMismatch = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "OnTypeMismatch")
                .Value.Value as int? == 1;

            var strictProjection = mapAttribute.NamedArguments
                .FirstOrDefault(x => x.Key == "StrictProjection")
                .Value.Value as bool?;

            result.Add(new MappingDeclaration(
                TypeModel.From(sourceSymbol),
                TypeModel.From(destinationSymbol),
                sourceSymbol,
                destinationSymbol,
                declaringSymbol,
                generateReverse,
                explicitProperties,
                explicitConditions,
                explicitConverters,
                explicitDefaults,
                maxDepth,
                explicitIncludes,
                explicitCollectionKeys,
                updateNestedInPlace,
                contextType is null ? null : TypeModel.From(contextType),
                contextType,
                skipNullSourceValues,
                explicitIgnores,
                methodName,
                reverseMethodName,
                replaceOnTypeMismatch,
                strictProjection,
                mapAttribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
                explicitFactory));
        }

        return result.ToImmutable();
    }

    private static bool TryGetPair(
        AttributeData mapAttribute,
        INamedTypeSymbol declaringSymbol,
        DeclaringSide declaringSide,
        out INamedTypeSymbol sourceSymbol,
        out INamedTypeSymbol destinationSymbol)
    {
        sourceSymbol = destinationSymbol = declaringSymbol;
        var arguments = mapAttribute.ConstructorArguments;

        switch (declaringSide)
        {
            case DeclaringSide.Neither when arguments.Length == 2 &&
                                            arguments[0].Value is INamedTypeSymbol source &&
                                            arguments[1].Value is INamedTypeSymbol destination:
                sourceSymbol = source;
                destinationSymbol = destination;
                return true;

            case DeclaringSide.Source when arguments.Length == 1 && arguments[0].Value is INamedTypeSymbol mapToDestination:
                destinationSymbol = mapToDestination;
                return true;

            case DeclaringSide.Destination when arguments.Length == 1 && arguments[0].Value is INamedTypeSymbol mapFromSource:
                sourceSymbol = mapFromSource;
                return true;

            default:
                return false;
        }
    }

    // Shared by all four companion-attribute kinds below: each one's ConstructorArguments[0]
    // must match the current [MapTo]/[MapFrom]'s own other-side type before the rest of its
    // arguments are even looked at - project returns null for anything that doesn't match or
    // doesn't parse.
    private static List<T> ExtractMatching<T>(
        AttributeData[] attributes, INamedTypeSymbol otherSide, Func<AttributeData, T?> project, params int[] argumentCounts)
        where T : class
    {
        var result = new List<T>();
        var accepted = argumentCounts.Length == 0 ? new[] { 3 } : argumentCounts;

        foreach (var attribute in attributes)
        {
            // Defensive against invalid intermediate states (e.g. mid-edit in the IDE) - the
            // generator runs on every keystroke.
            if (Array.IndexOf(accepted, attribute.ConstructorArguments.Length) < 0 ||
                attribute.ConstructorArguments[0].Value is not INamedTypeSymbol candidateOtherSide ||
                !SymbolEqualityComparer.Default.Equals(otherSide, candidateOtherSide))
            {
                continue;
            }

            var item = project(attribute);
            if (item is not null)
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static ExplicitPropertyMapping? TryCreatePropertyMapping(AttributeData attribute)
    {
        var sourceProperty = attribute.ConstructorArguments[1].Value?.ToString();
        var destinationProperty = attribute.ConstructorArguments[2].Value?.ToString();

        return !string.IsNullOrWhiteSpace(sourceProperty) && !string.IsNullOrWhiteSpace(destinationProperty)
            ? new ExplicitPropertyMapping(sourceProperty!, destinationProperty!)
            : null;
    }

    private static ExplicitConditionMapping? TryCreateConditionMapping(AttributeData attribute)
    {
        var destinationProperty = attribute.ConstructorArguments[1].Value?.ToString();
        var conditionMethod = attribute.ConstructorArguments[2].Value?.ToString();

        return !string.IsNullOrWhiteSpace(destinationProperty) && !string.IsNullOrWhiteSpace(conditionMethod)
            ? new ExplicitConditionMapping(
                destinationProperty!,
                conditionMethod!,
                attribute.NamedArguments.FirstOrDefault(x => x.Key == "IncludeInProjection").Value.Value as bool? ?? false)
            : null;
    }

    private static ExplicitConverterMapping? TryCreateConverterMapping(AttributeData attribute)
    {
        var destinationProperty = attribute.ConstructorArguments[1].Value?.ToString();
        var converterMethod = attribute.ConstructorArguments[2].Value?.ToString();

        var inlineInProjection = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "InlineInProjection")
            .Value.Value as bool? ?? false;

        return !string.IsNullOrWhiteSpace(destinationProperty) && !string.IsNullOrWhiteSpace(converterMethod)
            ? new ExplicitConverterMapping(
                destinationProperty!,
                converterMethod!,
                inlineInProjection,
                attribute.NamedArguments.FirstOrDefault(x => x.Key == "ProjectUsing").Value.Value as string)
            : null;
    }

    private static ExplicitFactoryMapping? TryCreateFactoryMapping(AttributeData attribute)
    {
        var factoryMethod = attribute.ConstructorArguments[1].Value?.ToString();

        var inlineInProjection = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "InlineInProjection")
            .Value.Value as bool? ?? false;

        var projectUsing = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "ProjectUsing")
            .Value.Value as string;

        return string.IsNullOrWhiteSpace(factoryMethod)
            ? null
            : new ExplicitFactoryMapping(factoryMethod!, inlineInProjection, string.IsNullOrWhiteSpace(projectUsing) ? null : projectUsing);
    }

    private static ExplicitDefaultMapping? TryCreateDefaultMapping(AttributeData attribute)
    {
        var destinationProperty = attribute.ConstructorArguments[1].Value?.ToString();

        // The literal may be null here (an unformattable constant, e.g. an array or typeof(...))
        // - still recorded rather than dropped, so MappingResolver can report AM019 for it
        // instead of treating it as if [MapDefault] were never there.
        return !string.IsNullOrWhiteSpace(destinationProperty)
            ? new ExplicitDefaultMapping(destinationProperty!, FormatDefaultValueLiteral(attribute.ConstructorArguments[2]))
            : null;
    }

    private static string? NamedString(AttributeData attribute, string name)
        => attribute.NamedArguments.FirstOrDefault(x => x.Key == name).Value.Value is string { Length: > 0 } value ? value : null;

    private static ExplicitCollectionKeyMapping? TryCreateCollectionKeyMapping(AttributeData attribute)
    {
        var arguments = attribute.ConstructorArguments;
        var destinationProperty = arguments[1].Value?.ToString();
        var sourceElementKeys = arguments.Length == 4 ? ReadKeys(arguments[2]) : Array.Empty<string>();
        var destinationElementKeys = arguments.Length == 4 ? ReadKeys(arguments[3]) : Array.Empty<string>();

        var onUnmatched = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "OnUnmatched")
            .Value.Value as int? ?? 0;

        var matchUsing = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "MatchUsing")
            .Value.Value as string;

        var onNullSource = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "OnNullSource")
            .Value.Value as int? ?? 0;

        var duplicateKeys = attribute.NamedArguments
            .FirstOrDefault(x => x.Key == "DuplicateKeys")
            .Value.Value as int? ?? 0;

        return !string.IsNullOrWhiteSpace(destinationProperty) &&
               sourceElementKeys is not null &&
               destinationElementKeys is not null
            ? new ExplicitCollectionKeyMapping(
                destinationProperty!,
                sourceElementKeys,
                destinationElementKeys,
                RemoveUnmatched: onUnmatched == 0,
                string.IsNullOrWhiteSpace(matchUsing) ? null : matchUsing,
                TreatNullSourceAsEmpty: onNullSource == 1,
                MatchDuplicatesInOrder: duplicateKeys == 1,
                Pool: NamedString(attribute, "Pool"),
                IsNew: NamedString(attribute, "IsNew"),
                Rebuild: attribute.NamedArguments.FirstOrDefault(x => x.Key == "Rebuild").Value.Value as bool? ?? false,
                ParentProperty: NamedString(attribute, "ParentProperty"),
                OrderProperty: NamedString(attribute, "OrderProperty"))
            : null;
    }

    private static string[]? ReadKeys(TypedConstant argument)
    {
        if (argument.Kind == TypedConstantKind.Array)
        {
            if (argument.IsNull)
            {
                return null;
            }

            var keys = argument.Values.Select(v => v.Value as string ?? "").ToArray();
            return keys.All(k => k.Trim().Length > 0) ? keys : null;
        }

        return argument.Value is string key && !string.IsNullOrWhiteSpace(key) ? new[] { key } : null;
    }

    private static ExplicitIncludeMapping? TryCreateIncludeWhenMapping(AttributeData attribute, INamedTypeSymbol source)
    {
        if (attribute.ConstructorArguments[1].Value is not INamedTypeSymbol derivedDestination ||
            attribute.ConstructorArguments[2].Value is not string predicate ||
            string.IsNullOrWhiteSpace(predicate))
        {
            return null;
        }

        return new ExplicitIncludeMapping(
            TypeModel.From(source),
            TypeModel.From(derivedDestination),
            source,
            derivedDestination,
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "InheritConfiguration").Value.Value as bool? ?? false,
            predicate,
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "InlineInProjection").Value.Value as bool? ?? false);
    }

    private static ExplicitIncludeMapping? TryCreateIncludeMapping(AttributeData attribute)
    {
        if (attribute.ConstructorArguments[1].Value is not INamedTypeSymbol derivedSource ||
            attribute.ConstructorArguments[2].Value is not INamedTypeSymbol derivedDestination)
        {
            return null;
        }

        return new ExplicitIncludeMapping(
            TypeModel.From(derivedSource),
            TypeModel.From(derivedDestination),
            derivedSource,
            derivedDestination,
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "InheritConfiguration").Value.Value as bool? ?? false);
    }

    // A [MapDefault] constant is limited to what Roslyn allows as an attribute argument:
    // numeric/string/bool/char/enum, or an array/typeof/Error TypedConstant that this doesn't
    // attempt to format (rather than guessing at syntax that might not compile) - returns null
    // for those, which MappingResolver still records and reports as AM019.
    private static string? FormatDefaultValueLiteral(TypedConstant constant)
    {
        if (constant.IsNull)
        {
            return "null";
        }

        if (constant.Kind == TypedConstantKind.Primitive)
        {
            return SymbolDisplay.FormatPrimitive(constant.Value!, quoteStrings: true, useHexadecimalNumbers: false);
        }

        if (constant.Kind == TypedConstantKind.Enum && constant.Type is INamedTypeSymbol enumType)
        {
            var member = enumType.GetMembers()
                .OfType<IFieldSymbol>()
                .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, constant.Value));

            var qualifiedType = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            return member is not null
                ? $"{qualifiedType}.{member.Name}"
                : $"({qualifiedType}){constant.Value}";
        }

        return null;
    }
}
