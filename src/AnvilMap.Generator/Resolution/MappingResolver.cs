using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// Matches a MappingDeclaration's properties against the destination type, producing a
// MappingModel with one PropertyMappingModel per matched property; unmatched properties
// become diagnostics instead. MappingEmitter never re-validates this. Split by concern across
// MappingResolver.Kind.cs (type-compatibility), .Condition.cs ([MapCondition]),
// .Converter.cs ([MapUsing]), and .Flattening.cs (naming-convention flattening) - this file
// holds the orchestrating Resolve loop and constructor-matching only.
internal static partial class MappingResolver
{
    public static MappingModel Resolve(
        Compilation compilation,
        MappingGraph graph,
        MappingDeclaration declaration,
        Action<Diagnostic>? report = null)
    {
        var source = declaration.SourceSymbol;
        var destination = declaration.DestinationSymbol;

        // AllowMultiple attributes naming the same destination property: last-declared wins
        // (see BuildExplicitConfiguration) and AM017 flags the ambiguity.
        ReportDuplicates(declaration.ExplicitProperties.GroupBy(x => x.DestinationProperty).ToArray(), "[MapProperty]", declaration.MethodHostSymbol, destination, report);
        ReportDuplicates(declaration.ExplicitConditions.GroupBy(x => x.DestinationProperty).ToArray(), "[MapCondition]", declaration.MethodHostSymbol, destination, report);
        ReportDuplicates(declaration.ExplicitConverters.GroupBy(x => x.DestinationProperty).ToArray(), "[MapUsing]", declaration.MethodHostSymbol, destination, report);
        ReportDuplicates(declaration.ExplicitDefaults.GroupBy(x => x.DestinationProperty).ToArray(), "[MapDefault]", declaration.MethodHostSymbol, destination, report);
        ReportDuplicates((declaration.ExplicitCollectionKeys ?? Array.Empty<ExplicitCollectionKeyMapping>()).GroupBy(x => x.DestinationProperty).ToArray(), "[MapCollectionKey]", declaration.MethodHostSymbol, destination, report);
        ReportDuplicates((declaration.ExplicitIgnores ?? Array.Empty<string>()).GroupBy(x => x).ToArray(), "[MapIgnoreProperty]", declaration.MethodHostSymbol, destination, report);

        var includesReport = report;

        // An abstract destination with includes is never built itself, so its own property
        // diagnostics would only repeat what each derived mapping reports.
        if (destination.IsAbstract && declaration.ExplicitIncludes is { Count: > 0 })
        {
            report = null;
        }

        var configuration = BuildExplicitConfiguration(graph, declaration);
        var explicitMappings = configuration.Properties;
        var explicitConditions = configuration.Conditions;
        var explicitConverters = configuration.Converters;
        var explicitDefaults = configuration.Defaults;
        var explicitCollectionKeys = configuration.CollectionKeys;
        var visitedDestinationProperties = new HashSet<string>();

        // Write-only properties (no getter) can't be a mapping source, so excluded here.
        // GetInstanceProperties (not source.GetMembers() directly) also picks up properties
        // inherited from a base class - load-bearing for [MapInclude]'s polymorphic pairs, whose
        // whole premise is a derived source type reusing its base's shared properties.
        var sourceProperties = GetInstanceProperties(source)
            .Where(p => p.GetMethod is not null)
            .ToDictionary(p => p.Name);

        var properties = new List<PropertyMappingModel>();
        var factory = ResolveFactory(compilation, declaration, report);
        var constructorOnlyCandidates = factory is null ? ConstructorOnlyCandidates(destination) : new HashSet<string>();

        // Tries each strategy in order: [MapUsing] converter, name match, kind resolution,
        // then [MapCondition] gate. Unmatched properties are reported (AM001/AM003/AM004/
        // AM009) and left out.
        foreach (var destinationProperty in GetInstanceProperties(destination))
        {
            var isConstructorOnly = destinationProperty.SetMethod is null;

            if (isConstructorOnly && !constructorOnlyCandidates.Contains(destinationProperty.Name))
            {
                continue;
            }

            visitedDestinationProperties.Add(destinationProperty.Name);

            if (factory is not null && (IsInitOnlyOrGetOnly(destinationProperty) || destinationProperty.IsRequired))
            {
                continue;
            }
            var owner = configuration.OwnerOf(destinationProperty.Name, declaration);

            var mapIgnoreAttributes = destinationProperty.GetAttributes()
                .Where(a => a.AttributeClass?.ToDisplayString() == GeneratorConstants.MapIgnoreAttribute)
                .ToArray();

            // No constructor argument means "ignore for every source"; a typeof(...) argument
            // scopes the exclusion to mappings whose source is that exact type, so the same
            // property can be ignored for one source and still mapped normally for another
            // (repeat the attribute once per source to ignore).
            if (configuration.Ignores.ContainsKey(destinationProperty.Name) ||
                mapIgnoreAttributes.Any(a =>
                a.ConstructorArguments.Length == 0 ||
                (a.ConstructorArguments[0].Value is INamedTypeSymbol ignoredSource &&
                    (SymbolEqualityComparer.Default.Equals(ignoredSource, source) || configuration.IgnoresForInheritedSource(destinationProperty.Name, ignoredSource)))))
            {
                // The property is always skipped below regardless, but any of these four
                // per-property overrides configured against it for this exact mapping would
                // otherwise be silently dead - MapIgnore wins first, so none of them are ever
                // consulted.
                var deadOverrides = new List<string>(4);

                if (explicitConditions.ContainsKey(destinationProperty.Name))
                {
                    deadOverrides.Add("[MapCondition]");
                }

                if (explicitConverters.ContainsKey(destinationProperty.Name))
                {
                    deadOverrides.Add("[MapUsing]");
                }

                if (explicitDefaults.ContainsKey(destinationProperty.Name))
                {
                    deadOverrides.Add("[MapDefault]");
                }

                if (explicitMappings.ContainsKey(destinationProperty.Name))
                {
                    deadOverrides.Add("[MapProperty]");
                }

                if (explicitCollectionKeys.ContainsKey(destinationProperty.Name))
                {
                    deadOverrides.Add("[MapCollectionKey]");
                }

                if (deadOverrides.Count > 0)
                {
                    report?.Invoke(Diagnostic.Create(
                        Diagnostics.AttributeOnIgnoredProperty,
                        destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                        destinationProperty.Name,
                        source.ToDisplayString(),
                        destination.ToDisplayString(),
                        string.Join(" and ", deadOverrides)));
                }

                continue;
            }

            if (explicitConverters.TryGetValue(destinationProperty.Name, out var explicitConverter))
            {
                if (explicitCollectionKeys.ContainsKey(destinationProperty.Name))
                {
                    ReportCollectionKeyNotApplicable(declaration, destinationProperty.Name, "it's computed by a [MapUsing] converter", report);
                }

                var converter = ResolveConverter(compilation, owner.MethodHostSymbol, owner.SourceSymbol, destinationProperty, explicitConverter.ConverterMethodName, declaration.ContextSymbol, report);

                if (converter is null)
                {
                    continue;
                }

                // [MapCondition] can still gate a [MapUsing]-converted property; independent.
                var converterCondition = ResolveCondition(compilation, owner.MethodHostSymbol, owner.SourceSymbol, owner.DestinationSymbol, destinationProperty, explicitConditions, declaration.ContextSymbol, report);

                if (!converterCondition.Success)
                {
                    continue;
                }

                // A 'required' member has to be set unconditionally wherever the destination is
                // constructed (object-initializer/constructor-call), so a condition that might
                // leave it unset can't be honored - see MappingEmitter.Imperative.cs. Excluded
                // here rather than silently emitted, so it surfaces as AM013 (unmapped required
                // property) instead of failing to compile with no explanation.
                if (destinationProperty.IsRequired && converterCondition.MethodName is not null)
                {
                    report?.Invoke(Diagnostic.Create(
                        Diagnostics.ConditionOnRequiredPropertyUnsupported,
                        destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                        destinationProperty.Name,
                        source.ToDisplayString(),
                        destination.ToDisplayString()));
                    continue;
                }

                var converterDefault = ResolveDefault(
                    destinationProperty, PropertyMappingKind.Converted, destinationProperty.Type,
                    explicitDefaults, source, destination, report);

                var converterAcceptsContext = converter.Parameters.Length == 2;

                IMethodSymbol? projectionConverter = null;

                if (explicitConverter.ProjectionMethodName is { } projectionMethodName)
                {
                    // No context: a projection has none to pass.
                    projectionConverter = ResolveConverter(compilation, owner.MethodHostSymbol, owner.SourceSymbol, destinationProperty, projectionMethodName, null, report);

                    if (projectionConverter is null)
                    {
                        continue;
                    }
                }

                var projectedConverter = projectionConverter ?? converter;
                var inlinedProjectionTemplate = explicitConverter.InlineInProjection && projectedConverter.Parameters.Length == 1
                    ? TryInlineConverterForProjection(compilation, projectedConverter, destinationProperty, source, destination, report)
                    : null;

                properties.Add(new PropertyMappingModel(
                    string.Empty,
                    destinationProperty.Name,
                    PropertyMappingKind.Converted,
                    TypeModel.From(destinationProperty.Type),
                    TypeModel.From(destinationProperty.Type),
                    ConditionMethodName: converterCondition.MethodName,
                    ConditionAcceptsDestination: converterCondition.AcceptsDestination,
                    DestinationIsInitOnly: IsInitOnlyOrGetOnly(destinationProperty),
                    DestinationIsRequired: destinationProperty.IsRequired,
                    ConverterMethodName: converter.Name,
                    DefaultValueLiteral: converterDefault,
                    MethodHostType: TypeModel.From(owner.MethodHostSymbol),
                    InlinedConverterProjectionTemplate: inlinedProjectionTemplate,
                    ConverterAcceptsContext: converterAcceptsContext,
                    ConditionAcceptsContext: converterCondition.AcceptsContext,
                    SkipNullConvertedValue: ResolveSkipNullConvertedValue(declaration, destinationProperty, converter, converterDefault, report),
                    ProjectionConverterMethodName: projectionConverter?.Name,
                    InlinedConditionProjectionTemplate: TryInlineConditionForProjection(compilation, converterCondition, destinationProperty, source, destination, report),
                    DestinationIsConstructorOnly: isConstructorOnly));

                continue;
            }

            var hasExplicitOverride = explicitMappings.TryGetValue(
                destinationProperty.Name,
                out var explicitSource);
            var sourceName = hasExplicitOverride ? explicitSource : destinationProperty.Name;

            IPropertySymbol? sourceProperty = null;
            string? flattenedSourcePath = null;
            IReadOnlyList<IPropertySymbol>? sourcePath = null;
            string? explicitPathFailureReason = null;

            if (sourceProperties.TryGetValue(sourceName, out var directMatch))
            {
                sourceProperty = directMatch;
            }
            else if (hasExplicitOverride && sourceName!.Contains('.'))
            {
                // An explicit [MapProperty] naming a dotted path - every segment is already
                // given literally, so this walks it directly rather than searching PascalCase
                // split points like TryResolveFlattenedPath does for the default name-matching
                // path below.
                var path = TryResolveExplicitPath(source, sourceName, out explicitPathFailureReason);

                if (path is not null)
                {
                    sourceProperty = path[path.Count - 1];
                    flattenedSourcePath = sourceName;
                    sourcePath = path;
                }
            }
            else if (!hasExplicitOverride)
            {
                // Naming-convention flattening fallback - only for the default name-matching
                // path; an explicit [MapProperty] naming a single (non-dotted) segment must
                // still be an exact top-level property name, handled above.
                var path = TryResolveFlattenedPath(source, destinationProperty.Name, out var ambiguous);

                if (ambiguous)
                {
                    report?.Invoke(Diagnostic.Create(
                        Diagnostics.AmbiguousFlattenedMapping,
                        destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                        destinationProperty.Name,
                        destination.ToDisplayString()));
                    continue;
                }

                if (path is not null)
                {
                    sourceProperty = path[path.Count - 1];
                    flattenedSourcePath = string.Join(".", path.Select(p => p.Name));
                    sourcePath = path;
                }
            }

            if (sourceProperty is null)
            {
                if (hasExplicitOverride)
                {
                    report?.Invoke(Diagnostic.Create(
                        Diagnostics.MapPropertySourceNotFound,
                        destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                        destinationProperty.Name,
                        source.ToDisplayString(),
                        sourceName!,
                        explicitPathFailureReason ?? $"'{source.ToDisplayString()}' has no accessible property called '{sourceName}'"));
                }
                else if (!isConstructorOnly)
                {
                    var suggestion = NameSuggestion.FindClosest(destinationProperty.Name, sourceProperties.Keys);
                    var location = destinationProperty.Locations.FirstOrDefault() ?? Location.None;

                    report?.Invoke(suggestion is not null
                        ? Diagnostic.Create(Diagnostics.UnmappedDestinationPropertyWithSuggestion, location, destinationProperty.Name, destination.ToDisplayString(), suggestion)
                        : Diagnostic.Create(Diagnostics.UnmappedDestinationProperty, location, destinationProperty.Name, destination.ToDisplayString()));
                }

                continue;
            }

            var resolution = ResolveKind(
                compilation,
                graph,
                sourceProperty.Type,
                destinationProperty.Type);

            if (resolution.Kind is null)
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.IncompatiblePropertyTypes,
                    destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                    source.ToDisplayString(),
                    flattenedSourcePath ?? sourceProperty.Name,
                    sourceProperty.Type.ToDisplayString(),
                    destination.ToDisplayString(),
                    destinationProperty.Name,
                    destinationProperty.Type.ToDisplayString()));
                continue;
            }

            var condition = ResolveCondition(compilation, owner.MethodHostSymbol, owner.SourceSymbol, owner.DestinationSymbol, destinationProperty, explicitConditions, declaration.ContextSymbol, report);

            if (!condition.Success)
            {
                continue;
            }

            var passContext = false;

            if (FindCalledMapping(graph, resolution, sourceProperty.Type, destinationProperty.Type) is { } callee &&
                !TryResolveContextPassing(compilation, declaration, callee, $"Property '{destinationProperty.Name}'", report, out passContext))
            {
                continue;
            }

            var conditionMethodName = condition.MethodName;
            var conditionAcceptsDestination = condition.AcceptsDestination;

            // A 'required' member has to be set unconditionally wherever the destination is
            // constructed (object-initializer/constructor-call), so a condition that might
            // leave it unset can't be honored - see MappingEmitter.Imperative.cs. Excluded here
            // rather than silently emitted, so it surfaces as AM013 (unmapped required property)
            // instead of failing to compile with no explanation.
            if (destinationProperty.IsRequired && conditionMethodName is not null)
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.ConditionOnRequiredPropertyUnsupported,
                    destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                    destinationProperty.Name,
                    source.ToDisplayString(),
                    destination.ToDisplayString()));
                continue;
            }

            var propertyDefault = ResolveDefault(
                destinationProperty, resolution.Kind.Value, sourceProperty.Type,
                explicitDefaults, source, destination, report);

            var collectionKey = explicitCollectionKeys.TryGetValue(destinationProperty.Name, out var explicitCollectionKey)
                ? ResolveCollectionKey(compilation, declaration, destinationProperty, owner.MethodHostSymbol, explicitCollectionKey, resolution, report)
                : null;

            var updateNestedInPlace = declaration.UpdateNestedInPlace &&
                resolution.Kind == PropertyMappingKind.Nested &&
                !IsInitOnlyOrGetOnly(destinationProperty);

            if (updateNestedInPlace && destinationProperty.Type.IsValueType)
            {
                ReportNestedReplaced(declaration, destinationProperty.Name, $"'{destinationProperty.Type.ToDisplayString()}' is a value type, so there's no existing instance to update", report);
                updateNestedInPlace = false;
            }

            properties.Add(new PropertyMappingModel(
                flattenedSourcePath ?? sourceProperty.Name,
                destinationProperty.Name,
                resolution.Kind.Value,
                TypeModel.From(sourceProperty.Type),
                TypeModel.From(destinationProperty.Type),
                resolution.ElementSource is null ? null : TypeModel.From(resolution.ElementSource),
                resolution.ElementDestination is null ? null : TypeModel.From(resolution.ElementDestination),
                sourceProperty.Type.NullableAnnotation == NullableAnnotation.Annotated
                    || sourceProperty.Type.IsValueType && sourceProperty.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T,
                conditionMethodName,
                conditionAcceptsDestination,
                IsInitOnlyOrGetOnly(destinationProperty),
                destinationProperty.IsRequired,
                resolution.DestinationShape,
                DefaultValueLiteral: propertyDefault,
                MethodHostType: conditionMethodName is null ? null : TypeModel.From(owner.MethodHostSymbol),
                EnumConversion: resolution.EnumConversion,
                SourceCountAccessor: resolution.SourceCountAccessor,
                CollectionKey: collectionKey,
                UpdateNestedInPlace: updateNestedInPlace,
                PassContext: passContext,
                ConditionAcceptsContext: condition.AcceptsContext,
                SkipNullSourcePaths: collectionKey is { TreatNullSourceAsEmpty: true } ? null : ResolveSkipNullSourcePaths(declaration, destinationProperty, sourcePath ?? new[] { sourceProperty }, propertyDefault, report),
                InlinedConditionProjectionTemplate: TryInlineConditionForProjection(compilation, condition, destinationProperty, source, destination, report),
                NullGuardedSourcePaths: NullGuardedPrefixes(sourcePath),
                EnumToStringProjection: resolution.EnumConversion == EnumConversionKind.ToString ? EnumToStringProjectionTemplate(sourceProperty.Type) : null,
                DestinationIsConstructorOnly: isConstructorOnly));
        }

        foreach (var unknownKeyProperty in explicitCollectionKeys.Keys.Where(name => !visitedDestinationProperties.Contains(name)))
        {
            ReportCollectionKeyNotApplicable(
                declaration,
                unknownKeyProperty,
                $"'{destination.ToDisplayString()}' has no settable property with that name (get-only collection properties aren't mapped)",
                report);
        }

        foreach (var unknownIgnore in (declaration.ExplicitIgnores ?? Array.Empty<string>()).Distinct().Where(name => !visitedDestinationProperties.Contains(name)))
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.MapIgnorePropertyNotFound,
                declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                unknownIgnore,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName));
        }

        // A 'required' destination property that never made it into `properties` above (for
        // any reason - no matching source, [MapIgnore], a failed [MapCondition]/[MapUsing]
        // lookup, ambiguous flattening, ...) is worse than just "left at its default": the
        // generated `new Dest()`/object-initializer call will fail to compile with CS9035,
        // since the required member is never set anywhere in that expression. Every other
        // reason a property gets skipped only reports an Info/Warning; this is reported
        // regardless, as an Error, since it's a guaranteed downstream compile failure.
        var mappedPropertyNames = new HashSet<string>(properties.Select(p => p.DestinationPropertyName));

        foreach (var destinationProperty in GetInstanceProperties(destination))
        {
            if (destinationProperty.SetMethod is null)
            {
                continue;
            }

            if (factory is null && destinationProperty.IsRequired && !mappedPropertyNames.Contains(destinationProperty.Name))
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.RequiredPropertyUnmapped,
                    destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                    destinationProperty.Name,
                    source.ToDisplayString(),
                    destination.ToDisplayString()));
            }
        }

        MarkReferencedMappings(graph, properties);

        var destinationIsAbstract = destination.IsAbstract;
        var hasParameterlessConstructor = !destinationIsAbstract && destination.InstanceConstructors
            .Any(c => c.Parameters.Length == 0);

        // No parameterless constructor (e.g. a positional record): try to find a constructor
        // whose parameters all correspond to properties already resolved above, so
        // MappingEmitter can build `new Dest(args...)` instead of skipping the mapping (AM006).
        var (constructorParameterProperties, constructorMismatchReason) = hasParameterlessConstructor || destinationIsAbstract || factory is not null
            ? (null, null)
            : TryMatchConstructor(compilation, destination, properties);

        var constructorArguments = new HashSet<string>(constructorParameterProperties ?? Array.Empty<string>());
        properties.RemoveAll(p => p.DestinationIsConstructorOnly && !constructorArguments.Contains(p.DestinationPropertyName));

        var includes = ResolveIncludes(compilation, graph, declaration, includesReport);

        return new MappingModel(
            declaration.Source,
            declaration.Destination,
            properties,
            hasParameterlessConstructor,
            declaration.MaxDepth,
            constructorParameterProperties,
            includes,
            declaration.Context,
            declaration.CustomMethodName,
            destinationIsAbstract,
            declaration.ReplaceOnTypeMismatch,
            StrictProjection: declaration.StrictProjection,
            ConstructorMismatchReason: constructorMismatchReason,
            Factory: factory,
            Location: declaration.AttributeLocation is { SourceTree: { } attributeTree } attributeLocation && compilation.ContainsSyntaxTree(attributeTree) ? attributeLocation : null);
    }

    // Flags a destination property named by more than one instance of the same property-level
    // attribute kind within one mapping - the caller still takes group.Last() to resolve it
    // (unchanged, crash-avoiding behavior), this only makes the ambiguity visible instead of
    // resolving it silently.
    private static void ReportDuplicates<T>(
        IEnumerable<IGrouping<string, T>> grouped,
        string attributeName,
        INamedTypeSymbol methodHost,
        INamedTypeSymbol destination,
        Action<Diagnostic>? report)
    {
        foreach (var group in grouped)
        {
            if (group.Count() <= 1)
            {
                continue;
            }

            report?.Invoke(Diagnostic.Create(
                Diagnostics.DuplicatePropertyAttribute,
                methodHost.Locations.FirstOrDefault() ?? Location.None,
                group.Key,
                destination.ToDisplayString(),
                attributeName));
        }
    }

    private static (IReadOnlyList<string>? PropertyNames, string? MismatchReason) TryMatchConstructor(
        Compilation compilation,
        INamedTypeSymbol destination,
        IReadOnlyList<PropertyMappingModel> properties)
    {
        var resolvedByName = properties.ToDictionary(p => p.DestinationPropertyName);
        var destinationProperties = GetInstanceProperties(destination).Where(p => !p.IsIndexer).ToList();
        string? firstMismatch = null;

        foreach (var constructor in PublicConstructorCandidates(destination))
        {
            var propertyNames = new List<string>(constructor.Parameters.Length);
            string? mismatch = null;

            foreach (var parameter in constructor.Parameters)
            {
                var property = FindPropertyForParameter(destinationProperties, parameter.Name, out var ambiguous);

                mismatch = property switch
                {
                    null when ambiguous => "matches several properties that differ only by case",
                    null => $"has no property named '{parameter.Name}' (ignoring case)",
                    { } p when !resolvedByName.ContainsKey(p.Name) => $"matches property '{p.Name}', which isn't mapped from the source",
                    { } p when resolvedByName[p.Name].ConditionMethodName is not null => $"matches property '{p.Name}', which has a [MapCondition]",
                    { } p when !IsImplicitlyConvertible(compilation, p.Type, parameter.Type) => $"is '{parameter.Type.ToDisplayString()}', and property '{p.Name}' is '{p.Type.ToDisplayString()}'",
                    _ => null
                };

                if (mismatch is not null)
                {
                    mismatch = $"parameter '{parameter.Name}' of '{constructor.ToDisplayString()}' {mismatch}";
                    break;
                }

                propertyNames.Add(property!.Name);
            }

            if (mismatch is null)
            {
                return (propertyNames, null);
            }

            firstMismatch ??= mismatch;
        }

        return (null, firstMismatch ?? "it has no public constructor with parameters");
    }

    private static IEnumerable<IMethodSymbol> PublicConstructorCandidates(INamedTypeSymbol destination)
        => destination.InstanceConstructors
            .Where(c => c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length > 0)
            .Where(c => !(c.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, destination)))
            .OrderByDescending(c => c.Parameters.Length);

    private static IPropertySymbol? FindPropertyForParameter(IReadOnlyList<IPropertySymbol> properties, string parameterName, out bool ambiguous)
    {
        ambiguous = false;
        var exact = properties.FirstOrDefault(p => p.Name == parameterName);

        if (exact is not null)
        {
            return exact;
        }

        var matches = properties.Where(p => string.Equals(p.Name, parameterName, StringComparison.OrdinalIgnoreCase)).ToList();
        ambiguous = matches.Count > 1;
        return matches.Count == 1 ? matches[0] : null;
    }

    private static bool IsImplicitlyConvertible(Compilation compilation, ITypeSymbol from, ITypeSymbol to)
        => SymbolEqualityComparer.Default.Equals(from, to) || compilation.ClassifyCommonConversion(from, to).IsImplicit;

    private static bool IsInitOnlyOrGetOnly(IPropertySymbol property)
        => property.SetMethod is null || property.SetMethod.IsInitOnly;

    private static HashSet<string> ConstructorOnlyCandidates(INamedTypeSymbol destination)
    {
        var candidates = new HashSet<string>();

        if (destination.IsAbstract || destination.InstanceConstructors.Any(c => c.Parameters.Length == 0))
        {
            return candidates;
        }

        var parameterNames = new HashSet<string>(
            PublicConstructorCandidates(destination).SelectMany(c => c.Parameters).Select(p => p.Name),
            StringComparer.OrdinalIgnoreCase);

        foreach (var property in GetInstanceProperties(destination))
        {
            if (property.SetMethod is null && property.GetMethod is not null && !property.IsIndexer && parameterNames.Contains(property.Name))
            {
                candidates.Add(property.Name);
            }
        }

        return candidates;
    }

    // [MapDefault] only ever applies to a Direct or Converted property whose coalesce-against
    // type can hold null - every other combination reports AM019 instead of resolving silently.
    // `coalesceAgainst` is the source property's type for a Direct match, or the destination
    // property's type for a Converted one (the converter's return type - there's no "source"
    // value to coalesce against there).
    private static string? ResolveDefault(
        IPropertySymbol destinationProperty,
        PropertyMappingKind kind,
        ITypeSymbol coalesceAgainst,
        IReadOnlyDictionary<string, string?> explicitDefaults,
        INamedTypeSymbol source,
        INamedTypeSymbol destination,
        Action<Diagnostic>? report)
    {
        if (!explicitDefaults.TryGetValue(destinationProperty.Name, out var literal))
        {
            return null;
        }

        string? reason = kind switch
        {
            not PropertyMappingKind.Direct and not PropertyMappingKind.Converted =>
                "the property isn't mapped as a plain value (it's a nested or enumerable mapping), so there's no expression to coalesce a literal against",
            _ when literal is null =>
                "its value isn't a literal Roslyn can express as an attribute constant (e.g. an array or typeof(...))",
            _ when !CanCoalesceNull(coalesceAgainst) =>
                $"'{coalesceAgainst.ToDisplayString()}' can't be null, so there's nothing for the default to substitute for",
            _ => null
        };

        if (reason is not null)
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.MapDefaultHasNoEffect,
                destinationProperty.Locations.FirstOrDefault() ?? Location.None,
                destinationProperty.Name,
                source.ToDisplayString(),
                destination.ToDisplayString(),
                reason));
            return null;
        }

        return literal;
    }

    // `??` only compiles against a reference type or Nullable<T> - a plain value type (int,
    // a non-nullable struct) can never be null.
    private static bool CanCoalesceNull(ITypeSymbol type)
        => type.IsReferenceType || (type.IsValueType && type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);

    // GetMembers() alone only returns members declared directly on `type`, not ones inherited
    // from a base class - walking the chain here is needed for an ordinary mapping whose source
    // or destination has a base class at all, and load-bearing for [MapInclude]'s polymorphic
    // pairs specifically, whose whole premise is a derived type reusing shared properties
    // declared on the common base rather than redeclaring them. Deduplicated by name,
    // most-derived declaration wins (mirrors ordinary member-hiding semantics).
    private static IEnumerable<IPropertySymbol> GetInstanceProperties(INamedTypeSymbol type)
    {
        var seen = new HashSet<string>();

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (!property.IsStatic && seen.Add(property.Name))
                {
                    yield return property;
                }
            }
        }

        if (type.TypeKind != TypeKind.Interface)
        {
            yield break;
        }

        foreach (var inherited in type.AllInterfaces)
        {
            foreach (var property in inherited.GetMembers().OfType<IPropertySymbol>())
            {
                if (!property.IsStatic && seen.Add(property.Name))
                {
                    yield return property;
                }
            }
        }
    }

    // Compilation.GetTypeByMetadataName's expected format: '+' between nested types, '.'
    // between namespace segments - unlike ToDisplayString, which uses '.' for both. Shared by
    // ResolveCondition and ResolveConverter (MappingResolver.Condition.cs / .Converter.cs) to
    // populate the diagnostic Properties AnvilMap.CodeFixes reads.
    private static string GetMetadataName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;

        for (var containing = type.ContainingType; containing is not null; containing = containing.ContainingType)
        {
            name = containing.MetadataName + "+" + name;
        }

        return type.ContainingNamespace is { IsGlobalNamespace: false } ns
            ? ns.ToDisplayString() + "." + name
            : name;
    }
}
