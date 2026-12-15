using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// Builds ProjectTo{Dest}(): an Expression<Func<TSource, TDest>> from `new Dest { ... }`
// initializers only, never a method call (aside from [MapUsing], the caller's own
// responsibility to keep translatable) - that's what keeps it SQL-translatable, and why this
// can't reuse MappingEmitter.Imperative.cs's method-calling style.
internal static partial class MappingEmitter
{
    private static void EmitProjection(
        CodeWriter writer,
        MappingModel mapping,
        Dictionary<(string Source, string Destination), MappingModel> byPair,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable,
        HashSet<(string Source, string Destination)> mappingsWithOrphanedNestedReference,
        IReadOnlyDictionary<(string Source, string Destination), string> projectionFieldNames,
        List<ProjectionInitializer> initializers,
        List<ProjectionField> projectionFields,
        bool useNullableReferenceTypes,
        System.Action<ProjectionGap>? report)
    {
        if (unprojectable.TryGetValue((mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName), out var unprojectableReason))
        {
            report?.Invoke(new ProjectionGap(
                mapping,
                null,
                mapping.Factory is not { ProjectionTemplate: null } && unprojectableReason.StartsWith("required property ", System.StringComparison.Ordinal)
                    ? Diagnostics.RequiredPropertyNotProjectable
                    : Diagnostics.ProjectionNotGenerated,
                new object[] { mapping.Source.DisplayName, mapping.Destination.DisplayName, unprojectableReason },
                unprojectableReason));
            return;
        }

        // `visiting` guards against infinite recursion on a cyclic mapping graph; hitting an
        // already-visiting pair aborts the whole projection rather than truncating it.
        var visiting = new HashSet<(string, string)>();
        var bindTypes = new HashSet<string>();
        var body = BuildProjectionInitializer(mapping, byPair, unprojectable, "source", visiting, bindTypes, useNullableReferenceTypes, report);

        if (body is null)
        {
            // A null body isn't always an actual cycle - a Nested/Enumerable property whose own
            // mapping was dropped from byPair (AM018, already reported by
            // MappingEmitter.ReportOrphanedNestedMappings) hits the exact same code path below.
            // Only report AM002 when this mapping has no such already-explained reason.
            if (mapping.Includes is { Count: > 0 })
            {
                report?.Invoke(new ProjectionGap(
                    mapping,
                    null,
                    Diagnostics.PolymorphicProjectionUnsupported,
                    new object[] { mapping.Source.DisplayName, mapping.Destination.DisplayName },
                    "one of its [MapInclude] derived mappings, or the base mapping itself, can't be projected"));
            }
            else if (!mappingsWithOrphanedNestedReference.Contains((mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName)))
            {
                report?.Invoke(new ProjectionGap(
                    mapping,
                    null,
                    Diagnostics.ProjectionCycleSkipped,
                    new object[] { mapping.Source.DisplayName, mapping.Destination.DisplayName },
                    "the mapping graph is cyclic"));
            }

            return;
        }

        var source = mapping.Source.FullyQualifiedName;
        var destination = mapping.Destination.FullyQualifiedName;
        var fieldName = projectionFieldNames[(source, destination)];

        var group = ProjectionGroupName(initializers.Count / ProjectionsPerGroup);
        writer.WriteLine($"public static readonly Expression<Func<{source}, {destination}>> {fieldName} = {group}.{fieldName};");
        writer.WriteLine();

        initializers.Add(new ProjectionInitializer(
            fieldName,
            $"Expression<Func<{source}, {destination}>>",
            body.Contains(InlineReferencedProjectionMethod)
                ? $"{ExpandReferencedProjectionsMethod}<{source}, {destination}>(source => {body})"
                : $"source => {body}",
            bindTypes));

        writer.Summary($"Projects a queryable of <c>{CodeWriter.Escape(mapping.Source.DisplayName)}</c> to " +
            $"<c>{CodeWriter.Escape(mapping.Destination.DisplayName)}</c>, translatable by the query provider (e.g. EF Core).");
        writer.WriteLine($"public static IQueryable<{destination}> {mapping.ProjectionMethodName}(this IQueryable<{source}> source)");
        using (writer.Indent())
        {
            writer.WriteLine($"=> source.Select({fieldName});");
        }

        writer.WriteLine();

        projectionFields.Add(new ProjectionField(source, destination, fieldName));
    }

    private const int ProjectionsPerGroup = 50;

    private static string ProjectionGroupName(int index) => $"ProjectionGroup{index}";

    private static void EmitProjectionGroups(CodeWriter writer, IReadOnlyList<ProjectionInitializer> initializers, bool canSuppressTrimWarnings)
    {
        for (var start = 0; start < initializers.Count; start += ProjectionsPerGroup)
        {
            var group = initializers.Skip(start).Take(ProjectionsPerGroup).ToList();
            var className = ProjectionGroupName(start / ProjectionsPerGroup);

            using (writer.Block($"private static class {className}"))
            {
                foreach (var initializer in group)
                {
                    writer.WriteLine($"internal static readonly {initializer.FieldType} {initializer.FieldName};");
                }

                writer.WriteLine();

                var bindTypes = group.SelectMany(i => i.BindTypes).Distinct().ToList();

                if (canSuppressTrimWarnings && bindTypes.Count > 0)
                {
                    foreach (var bindType in bindTypes)
                    {
                        writer.WriteLine($"[System.Diagnostics.CodeAnalysis.DynamicDependency(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties, typeof({bindType}))]");
                    }

                    writer.WriteLine("[System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(\"Trimming\", \"IL2026\", Justification = \"The [DynamicDependency] attributes above already guarantee every destination property Expression.Bind reflects over here is kept.\")]");
                }

                using (writer.Block($"static {className}()"))
                {
                    foreach (var initializer in group)
                    {
                        writer.WriteLine($"{initializer.FieldName} = {initializer.Expression};");
                    }
                }
            }

            writer.WriteLine();
        }
    }

    private static Dictionary<(string Source, string Destination), string> AssignProjectionFieldNames(
        IReadOnlyCollection<MappingModel> mappings)
    {
        var keys = mappings
            .Select(m => (Source: m.Source.FullyQualifiedName, Destination: m.Destination.FullyQualifiedName))
            .ToList();

        var preferred = mappings.ToDictionary(
            m => (m.Source.FullyQualifiedName, m.Destination.FullyQualifiedName),
            m => $"{m.Source.SimpleName}To{m.Destination.SimpleName}Projection");

        var collidingNames = new HashSet<string>(preferred.Values
            .GroupBy(name => name)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key));

        var result = new Dictionary<(string Source, string Destination), string>();
        var used = new HashSet<string>(preferred.Values.Where(name => !collidingNames.Contains(name)));

        foreach (var key in keys)
        {
            var name = preferred[key];
            if (!collidingNames.Contains(name))
            {
                result[key] = name;
                continue;
            }

            var qualified = $"{ToIdentifier(key.Source)}To{ToIdentifier(key.Destination)}Projection";
            var candidate = qualified;
            for (var suffix = 2; !used.Add(candidate); suffix++)
            {
                candidate = $"{qualified}{suffix}";
            }

            result[key] = candidate;
        }

        return result;
    }

    private static string ToIdentifier(string fullyQualifiedName)
    {
        var name = fullyQualifiedName.Replace("global::", "");
        var builder = new System.Text.StringBuilder(name.Length);
        var lastWasSeparator = false;
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                builder.Append(c);
                lastWasSeparator = false;
            }
            else if (!lastWasSeparator)
            {
                builder.Append('_');
                lastWasSeparator = true;
            }
        }

        return builder.ToString().TrimEnd('_');
    }

    private static string? BuildProjectionInitializer(
        MappingModel mapping,
        Dictionary<(string Source, string Destination), MappingModel> byPair,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable,
        string sourceExpr,
        HashSet<(string, string)> visiting,
        HashSet<string> destinationTypesUsingBind,
        bool useNullableReferenceTypes,
        System.Action<ProjectionGap>? report)
    {
        var pairKey = (mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName);

        if (mapping.Includes is { Count: > 0 } includes)
        {
            return BuildPolymorphicProjection(mapping, includes, byPair, unprojectable, sourceExpr, visiting, destinationTypesUsingBind, useNullableReferenceTypes, report);
        }

        if (!visiting.Add(pairKey))
        {
            return null;
        }

        // Non-null only for a destination without a parameterless constructor (e.g. a
        // positional record) - see MappingResolver.TryMatchConstructor. Every name in it is
        // guaranteed unconditioned, so none of them can hit the AM005 branch below.
        var constructorSet = mapping.ConstructorParameterProperties is { Count: > 0 } names
            ? new HashSet<string>(names)
            : null;

        var valueByProperty = new Dictionary<string, string>();
        var assignments = new List<string>();

        foreach (var property in mapping.Properties)
        {
            if (StaticPropertyGap(mapping, property, unprojectable) is { } gap)
            {
                report?.Invoke(gap);
                continue;
            }

            string? valueExpr = property.Kind switch
            {
                PropertyMappingKind.Direct =>
                    $"{sourceExpr}.{property.SourcePropertyName}",

                PropertyMappingKind.Nested =>
                    NullGuarded(
                        property,
                        $"{sourceExpr}.{property.SourcePropertyName}",
                        BuildNestedProjection(property, byPair, unprojectable, $"{sourceExpr}.{property.SourcePropertyName}", visiting, destinationTypesUsingBind, useNullableReferenceTypes, report),
                        useNullableReferenceTypes),

                PropertyMappingKind.Enumerable =>
                    BuildEnumerableProjection(property, byPair, unprojectable, sourceExpr, visiting, destinationTypesUsingBind, useNullableReferenceTypes, report),

                // Splice the converter's body in place of a call when eligible for inlining.
                PropertyMappingKind.Converted =>
                    property.InlinedConverterProjectionTemplate is { } template
                        ? template.Replace(MappingResolver.InlineConverterSourcePlaceholder, $"({sourceExpr})")
                        : $"{property.MethodHostType!.FullyQualifiedName}.{property.ProjectionConverterMethodName ?? property.ConverterMethodName}({sourceExpr})",

                PropertyMappingKind.EnumConversion =>
                    property.EnumToStringProjection is { } enumToString
                        ? enumToString.Replace(MappingResolver.InlineConverterSourcePlaceholder, $"{sourceExpr}.{property.SourcePropertyName}")
                        : $"({property.DestinationType.FullyQualifiedName}){sourceExpr}.{property.SourcePropertyName}",

                _ => null
            };

            if (valueExpr is null)
            {
                visiting.Remove(pairKey);
                return null;
            }


            // Set only for Direct/Converted (see PropertyMappingModel) - [MapDefault]'s
            // substitute value. `??` is Expression.Coalesce, translated as SQL COALESCE.
            if (property.DefaultValueLiteral is not null)
            {
                valueExpr = $"{valueExpr} ?? {property.DefaultValueLiteral}";
            }
            if (NullPathCheck(property, sourceExpr, evenWithSkipNull: true) is { } nullPath)
            {
                // Null-state tracking doesn't follow a cast like ((Derived)source).Nav, so the
                // already-checked segments are marked explicitly.
                if (useNullableReferenceTypes)
                {
                    foreach (var path in property.NullGuardedSourcePaths!.OrderByDescending(p => p.Length))
                    {
                        valueExpr = valueExpr.Replace($"{sourceExpr}.{path}.", $"{sourceExpr}.{path}!.");
                    }
                }

                valueExpr = $"({nullPath} ? {NullPathFallback(property, useNullableReferenceTypes)} : {valueExpr})";
            }

            // A false condition falls back to the [MapDefault] value, else default(T).
            if (property.InlinedConditionProjectionTemplate is { } conditionTemplate)
            {
                var condition = conditionTemplate.Replace(MappingResolver.InlineConverterSourcePlaceholder, $"({sourceExpr})");
                var fallback = property.DefaultValueLiteral
                    ?? $"default({property.DestinationType.FullyQualifiedName}){(useNullableReferenceTypes ? "!" : "")}";
                valueExpr = $"({condition}) ? {valueExpr} : {fallback}";
            }

            if (constructorSet is not null && constructorSet.Contains(property.DestinationPropertyName))
            {
                valueByProperty[property.DestinationPropertyName] = valueExpr;
            }
            else
            {
                assignments.Add($"{property.DestinationPropertyName} = {valueExpr}");
            }
        }

        visiting.Remove(pairKey);

        // A trailing `{ Prop = value }` block is what compiles to Expression.Bind calls; a pure
        // Expression.New(ctor, args) with none left over doesn't, so needs no trim protection.
        if (assignments.Count > 0)
        {
            destinationTypesUsingBind.Add(mapping.Destination.FullyQualifiedName);
        }

        if (mapping.Factory is not null)
        {
            return BuildFactoryProjection(mapping, mapping.Factory, sourceExpr, assignments, destinationTypesUsingBind);
        }

        if (constructorSet is null)
        {
            return $"new {mapping.Destination.FullyQualifiedName} {{ {string.Join(", ", assignments)} }}";
        }

        var constructorArgs = new List<string>(mapping.ConstructorParameterProperties!.Count);

        // A constructor argument left out of the projection above gets its default, same as an
        // excluded initializer property.
        var byName = mapping.Properties.ToDictionary(p => p.DestinationPropertyName);
        foreach (var name in mapping.ConstructorParameterProperties!)
        {
            constructorArgs.Add(valueByProperty.TryGetValue(name, out var value)
                ? value
                : $"default({byName[name].DestinationType.FullyQualifiedName}){(useNullableReferenceTypes ? "!" : "")}");
        }

        var constructorCall = $"new {mapping.Destination.FullyQualifiedName}({string.Join(", ", constructorArgs)})";
        return assignments.Count > 0 ? $"{constructorCall} {{ {string.Join(", ", assignments)} }}" : constructorCall;
    }

    private static string? BuildFactoryProjection(
        MappingModel mapping,
        FactoryModel factory,
        string sourceExpr,
        List<string> assignments,
        HashSet<string> destinationTypesUsingBind)
    {
        if (factory.ProjectionTemplate is null)
        {
            return null;
        }

        var created = factory.ProjectionTemplate.Replace(MappingResolver.InlineConverterSourcePlaceholder, $"({sourceExpr})");

        if (factory.ProjectionTemplateHasInitializer)
        {
            destinationTypesUsingBind.Add(mapping.Destination.FullyQualifiedName);
        }

        if (assignments.Count == 0)
        {
            return created;
        }

        if (!factory.ProjectionTemplateHasInitializer)
        {
            return $"{created} {{ {string.Join(", ", assignments)} }}";
        }

        var beforeClose = created.Substring(0, created.LastIndexOf('}')).TrimEnd();
        var separator = beforeClose.EndsWith("{") ? " " : ", ";
        return $"{beforeClose}{separator}{string.Join(", ", assignments)} }}";
    }

    private static string? NullGuarded(PropertyMappingModel property, string sourceValue, string? projection, bool useNullableReferenceTypes)
        => projection is null || !property.SourceIsNullable
            ? projection
            : $"({sourceValue} == null ? default({property.DestinationType.FullyQualifiedName}){(useNullableReferenceTypes ? "!" : "")} : {projection})";

    // `source is Dog ? (AnimalDto)new DogDto { ... } : new AnimalDto { ... }`: type tests, casts
    // and conditionals are all valid in an expression tree, unlike a switch or a pattern
    // variable. Arms come most-derived first (the include order), each reading through a cast.
    private static string? BuildPolymorphicProjection(
        MappingModel mapping,
        IReadOnlyList<PolymorphicIncludeModel> includes,
        Dictionary<(string Source, string Destination), MappingModel> byPair,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable,
        string sourceExpr,
        HashSet<(string, string)> visiting,
        HashSet<string> destinationTypesUsingBind,
        bool useNullableReferenceTypes,
        System.Action<ProjectionGap>? report)
    {
        var pairKey = (mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName);

        if (!visiting.Add(pairKey))
        {
            return null;
        }

        var arms = new List<(string Test, string Body)>(includes.Count);

        foreach (var include in includes)
        {
            var derivedSource = include.DerivedSource.FullyQualifiedName;
            var predicateTemplate = include.Predicate?.ProjectionTemplate;

            if (include.Predicate is not null && predicateTemplate is null)
            {
                visiting.Remove(pairKey);
                return null;
            }

            var armSource = predicateTemplate is null ? $"(({derivedSource}){sourceExpr})" : sourceExpr;
            var armBody = byPair.TryGetValue((derivedSource, include.DerivedDestination.FullyQualifiedName), out var derivedMapping)
                ? BuildProjectionInitializer(derivedMapping, byPair, unprojectable, armSource, visiting, destinationTypesUsingBind, useNullableReferenceTypes, report)
                : null;

            if (armBody is null)
            {
                visiting.Remove(pairKey);
                return null;
            }

            var test = predicateTemplate is null
                ? $"{sourceExpr} is {derivedSource}"
                : $"({predicateTemplate.Replace(MappingResolver.InlineConverterSourcePlaceholder, $"({sourceExpr})")})";

            arms.Add((test, $"({mapping.Destination.FullyQualifiedName})({armBody})"));
        }

        visiting.Remove(pairKey);

        var fallback = mapping.DestinationIsAbstract
            ? $"default({mapping.Destination.FullyQualifiedName}){(useNullableReferenceTypes ? "!" : "")}"
            : BuildProjectionInitializer(mapping with { Includes = null }, byPair, unprojectable, sourceExpr, visiting, destinationTypesUsingBind, useNullableReferenceTypes, report);

        if (fallback is null)
        {
            return null;
        }

        var chain = fallback;

        for (var i = arms.Count - 1; i >= 0; i--)
        {
            chain = $"{arms[i].Test} ? {arms[i].Body} : {chain}";
        }

        return $"({chain})";
    }

    private static string? BuildNestedProjection(
        PropertyMappingModel property,
        Dictionary<(string Source, string Destination), MappingModel> byPair,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable,
        string sourceExpr,
        HashSet<(string, string)> visiting,
        HashSet<string> destinationTypesUsingBind,
        bool useNullableReferenceTypes,
        System.Action<ProjectionGap>? report)
    {
        if (property.ReferencedMapping is { ProjectionField: { } referencedField })
        {
            return ReferencedProjectionCall(property.ReferencedMapping, referencedField, sourceExpr);
        }

        if (!byPair.TryGetValue((property.SourceType.FullyQualifiedName, property.DestinationType.FullyQualifiedName), out var nested))
        {
            return null;
        }

        return BuildProjectionInitializer(nested, byPair, unprojectable, sourceExpr, visiting, destinationTypesUsingBind, useNullableReferenceTypes, report);
    }

    private static string? BuildEnumerableProjection(
        PropertyMappingModel property,
        Dictionary<(string Source, string Destination), MappingModel> byPair,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable,
        string outerSourceExpr,
        HashSet<(string, string)> visiting,
        HashSet<string> destinationTypesUsingBind,
        bool useNullableReferenceTypes,
        System.Action<ProjectionGap>? report)
    {
        if (property.ElementSourceType is null || property.ElementDestinationType is null)
        {
            return null;
        }

        var elementAccess = $"{outerSourceExpr}.{property.SourcePropertyName}";
        var materialize = MaterializeCall(property.DestinationCollectionShape);

        // Same element type on both sides: no `.Select(...)` projection needed, just
        // materialize the source collection directly into the destination's shape.
        if (property.ElementSourceType.FullyQualifiedName == property.ElementDestinationType.FullyQualifiedName)
        {
            return $"{elementAccess}.{materialize}";
        }

        if (property.ReferencedMapping is { ProjectionField: { } referencedField })
        {
            return $"{elementAccess}.Select(x => {ReferencedProjectionCall(property.ReferencedMapping, referencedField, "x")}).{materialize}";
        }

        if (!byPair.TryGetValue(
                (property.ElementSourceType.FullyQualifiedName, property.ElementDestinationType.FullyQualifiedName),
                out var elementMapping))
        {
            return null;
        }

        var elementInitializer = BuildProjectionInitializer(elementMapping, byPair, unprojectable, "x", visiting, destinationTypesUsingBind, useNullableReferenceTypes, report);

        if (elementInitializer is null)
        {
            return null;
        }

        return $"{elementAccess}.Select(x => {elementInitializer}).{materialize}";
    }
    private const string InlineReferencedProjectionMethod = "InlineReferencedProjection";

    private const string ExpandReferencedProjectionsMethod = "ExpandReferencedProjections";

    private static string ReferencedProjectionCall(ReferencedMapping referenced, string field, string sourceExpr)
        => $"{InlineReferencedProjectionMethod}({referenced.MappingsClass}.{field}, {sourceExpr})";


    private static ProjectionGap? StaticPropertyGap(
        MappingModel mapping,
        PropertyMappingModel property,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable)
    {
        if (property is { ConditionMethodName: not null, InlinedConditionProjectionTemplate: null })
        {
            return PropertyGap(
                mapping,
                property,
                Diagnostics.ConditionalPropertyExcludedFromProjection,
                "it has a [MapCondition] without IncludeInProjection = true");
        }

        if (property is { Kind: PropertyMappingKind.EnumConversion, EnumConversion: EnumConversionKind.ToString, EnumToStringProjection: null })
        {
            return PropertyGap(
                mapping,
                property,
                Diagnostics.EnumToStringExcludedFromProjection,
                "it converts a [Flags] enum, or one whose members share a value, to string, which a projection can't reproduce");
        }

        if (property.ReferencedMapping is { ProjectionField: null })
        {
            var referencedClass = property.ReferencedMapping.MappingsClass.Replace("global::", "");
            return PropertyGap(
                mapping,
                property,
                Diagnostics.ReferencedMappingExcludedFromProjection,
                $"it uses a mapping from a referenced project ('{referencedClass}') that has no SQL projection",
                referencedClass);
        }

        if (property is { Kind: PropertyMappingKind.Converted, ConverterAcceptsContext: true, ProjectionConverterMethodName: null })
        {
            return PropertyGap(
                mapping,
                property,
                Diagnostics.ContextConverterExcludedFromProjection,
                "its [MapUsing] converter takes the mapping context, which a projection has no value for");
        }

        if (property is { Kind: PropertyMappingKind.Enumerable, DestinationCollectionShape: CollectionShape.ImmutableArray or CollectionShape.ObservableCollection })
        {
            return PropertyGap(
                mapping,
                property,
                Diagnostics.CollectionShapeExcludedFromProjection,
                $"it materializes into '{property.DestinationType.DisplayName}', which isn't confirmed translatable by SQL query providers",
                property.DestinationType.DisplayName);
        }

        if (property.ReferencedMapping is null &&
            CalledPair(property) is { } called &&
            unprojectable.ContainsKey(called))
        {
            var calledName = $"{called.Source.Replace("global::", "")}' -> '{called.Destination.Replace("global::", "")}";
            return PropertyGap(
                mapping,
                property,
                Diagnostics.CalledMappingHasNoProjection,
                $"its mapping '{calledName}' has no SQL projection",
                called.Source.Replace("global::", ""),
                called.Destination.Replace("global::", ""));
        }

        return null;
    }

    private static (string Source, string Destination)? CalledPair(PropertyMappingModel property)
        => property.Kind switch
        {
            PropertyMappingKind.Nested => (property.SourceType.FullyQualifiedName, property.DestinationType.FullyQualifiedName),
            PropertyMappingKind.Enumerable when property.ElementSourceType is { } elementSource && property.ElementDestinationType is { } elementDestination
                && elementSource.FullyQualifiedName != elementDestination.FullyQualifiedName =>
                (elementSource.FullyQualifiedName, elementDestination.FullyQualifiedName),
            _ => null
        };

    private static Dictionary<(string Source, string Destination), string> FindUnprojectableMappings(IReadOnlyCollection<MappingModel> mappings)
    {
        var unprojectable = new Dictionary<(string Source, string Destination), string>();
        bool changed;

        do
        {
            changed = false;

            foreach (var mapping in mappings)
            {
                var pair = (mapping.Source.FullyQualifiedName, mapping.Destination.FullyQualifiedName);

                if (unprojectable.ContainsKey(pair))
                {
                    continue;
                }

                if (UnprojectableReason(mapping, unprojectable) is { } reason)
                {
                    unprojectable[pair] = reason;
                    changed = true;
                }
            }
        }
        while (changed);

        return unprojectable;
    }

    private static string? UnprojectableReason(
        MappingModel mapping,
        IReadOnlyDictionary<(string Source, string Destination), string> unprojectable)
    {
        if (mapping.Factory is { ProjectionTemplate: null } factory)
        {
            return factory.ProjectionFailureReason ?? "it's built by a [MapFactory] method that can't be inlined";
        }

        foreach (var property in mapping.Properties)
        {
            if (property.DestinationIsRequired && StaticPropertyGap(mapping, property, unprojectable) is { } gap)
            {
                return $"required property '{property.DestinationPropertyName}' can't be set in a projection, because {gap.Reason}";
            }
        }

        foreach (var include in mapping.Includes ?? System.Array.Empty<PolymorphicIncludeModel>())
        {
            if (include.Predicate is { ProjectionTemplate: null } predicate)
            {
                return predicate.ProjectionFailureReason;
            }

            if (unprojectable.ContainsKey((include.DerivedSource.FullyQualifiedName, include.DerivedDestination.FullyQualifiedName)))
            {
                return $"its [MapInclude] mapping '{include.DerivedSource.DisplayName}' -> '{include.DerivedDestination.DisplayName}' has no SQL projection";
            }
        }

        return null;
    }
    private static ProjectionGap PropertyGap(
        MappingModel mapping,
        PropertyMappingModel property,
        DiagnosticDescriptor descriptor,
        string reason,
        params object[] extraArguments)
        => new(
            mapping,
            property.DestinationPropertyName,
            descriptor,
            new object[] { property.DestinationPropertyName, mapping.Source.DisplayName, mapping.Destination.DisplayName }
                .Concat(extraArguments)
                .ToArray(),
            reason);

    private static void ReportProjectionGaps(
        IEnumerable<(MappingModel Root, ProjectionGap Gap)> gaps,
        System.Action<Diagnostic>? report)
    {
        if (report is null)
        {
            return;
        }

        var groups = gaps.GroupBy(g => (
            g.Gap.Descriptor.Id,
            g.Gap.Owner.Source.FullyQualifiedName,
            g.Gap.Owner.Destination.FullyQualifiedName,
            g.Gap.PropertyName));

        foreach (var group in groups)
        {
            var gap = group.First().Gap;
            var owner = gap.Owner;
            var strictRoot = owner.StrictProjection == true
                ? owner
                : group.Select(g => g.Root).FirstOrDefault(root => root.StrictProjection == true);

            if (strictRoot is null)
            {
                report(Diagnostic.Create(gap.Descriptor, owner.Location ?? Location.None, gap.Arguments));
                continue;
            }

            var through = ReferenceEquals(strictRoot, owner)
                ? ""
                : $" projected by '{strictRoot.Source.DisplayName}' -> '{strictRoot.Destination.DisplayName}'";
            var location = strictRoot.Location ?? owner.Location ?? Location.None;

            report(gap.PropertyName is null
                ? Diagnostic.Create(
                    Diagnostics.StrictProjectionNotGenerated,
                    location,
                    owner.Source.DisplayName,
                    owner.Destination.DisplayName,
                    through,
                    gap.Reason)
                : Diagnostic.Create(
                    Diagnostics.StrictProjectionPropertyExcluded,
                    location,
                    gap.PropertyName,
                    owner.Source.DisplayName,
                    owner.Destination.DisplayName,
                    through,
                    gap.Reason));
        }
    }
    private static void EmitReferencedProjectionExpander(CodeWriter writer, string mappingsClass)
    {
        writer.WriteLine($"private static TDestination {InlineReferencedProjectionMethod}<TSource, TDestination>(Expression<Func<TSource, TDestination>> projection, TSource source)");
        using (writer.Indent())
        {
            writer.WriteLine("=> throw new global::System.NotSupportedException(\"Only valid inside a projection expression.\");");
        }

        writer.WriteLine();
        writer.WriteLine($"private static Expression<Func<TSource, TDestination>> {ExpandReferencedProjectionsMethod}<TSource, TDestination>(Expression<Func<TSource, TDestination>> projection)");
        using (writer.Indent())
        {
            writer.WriteLine("=> (Expression<Func<TSource, TDestination>>)new ReferencedProjectionExpander().Visit(projection);");
        }

        writer.WriteLine();
        using (writer.Block("private sealed class ReferencedProjectionExpander : ExpressionVisitor"))
        {
            using (writer.Block("protected override Expression VisitMethodCall(MethodCallExpression node)"))
            {
                writer.WriteLine($"if (node.Method.DeclaringType != typeof({mappingsClass}) || node.Method.Name != \"{InlineReferencedProjectionMethod}\")");
                using (writer.Block())
                {
                    writer.WriteLine("return base.VisitMethodCall(node);");
                }

                writer.WriteLine("var field = (node.Arguments[0] as MemberExpression)?.Member as global::System.Reflection.FieldInfo;");
                writer.WriteLine("var projection = field?.GetValue(null) as LambdaExpression;");
                writer.WriteLine("if (projection == null)");
                using (writer.Block())
                {
                    writer.WriteLine("throw new global::System.InvalidOperationException(\"A referenced projection couldn't be read.\");");
                }

                writer.WriteLine();
                writer.WriteLine("return new ParameterReplacer(projection.Parameters[0], Visit(node.Arguments[1])).Visit(projection.Body);");
            }
        }

        writer.WriteLine();
        using (writer.Block("private sealed class ParameterReplacer : ExpressionVisitor"))
        {
            writer.WriteLine("private readonly ParameterExpression _parameter;");
            writer.WriteLine("private readonly Expression _replacement;");
            writer.WriteLine();
            using (writer.Block("public ParameterReplacer(ParameterExpression parameter, Expression replacement)"))
            {
                writer.WriteLine("_parameter = parameter;");
                writer.WriteLine("_replacement = replacement;");
            }

            writer.WriteLine();
            writer.WriteLine("protected override Expression VisitParameter(ParameterExpression node)");
            using (writer.Indent())
            {
                writer.WriteLine("=> node == _parameter ? _replacement : base.VisitParameter(node);");
            }
        }

        writer.WriteLine();
    }
}
