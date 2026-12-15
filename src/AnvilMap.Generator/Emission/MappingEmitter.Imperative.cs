using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal static partial class MappingEmitter
{
    // Emits To{Dest}(source) / To{Dest}(source, destination). Four shapes:
    //   1. Plain: sequential `destination.Prop = value;` assignments. If any property is a
    //      'required' member (C# 11), it's additionally (and redundantly) set inline in the
    //      one-arg overload's `new Dest { ... }` - required is enforced on the object-creation
    //      expression itself, so a bare `new Dest()` followed by a later assignment statement
    //      still fails to compile (CS9035) even though the property does get a value.
    //   2. Self-recursive with MaxDepth: a private depth-counting overload guards a cyclic
    //      runtime graph against stack-overflowing.
    //   3. Constructor-based (e.g. a positional record): properties matched to a constructor
    //      parameter passed as constructor arguments; any other init-only or required property
    //      via object-initializer; the remainder via sequential assignment. Checked first since
    //      ConstructorParameterProperties can be set independently of whether any property
    //      happens to be init-only (see MappingResolver.TryMatchConstructor).
    //   4. Init-only (or required) destination with a parameterless constructor:
    //      object-initializer syntax for those, sequential assignment for the rest.
    //   Shapes 3 and 4 both omit the two-arg overload (AM008), since neither can assign into
    //   an already-constructed instance - unlike shape 1, both are only reached when a true
    //   init-only property forces single-method construction; a required-but-mutable property
    //   alone stays on shape 1 and keeps its two-arg overload, since assigning into an
    //   already-constructed instance is fine for required (only init-only is accessor-enforced).
    private static void EmitMapping(
        CodeWriter writer,
        MappingModel mapping,
        ConsumerCapabilities capabilities,
        System.Action<Diagnostic>? report)
    {
        var useNullableReferenceTypes = capabilities.UseNullableReferenceTypes;
        var source = mapping.Source.FullyQualifiedName;
        var destination = mapping.Destination.FullyQualifiedName;
        var methodName = mapping.MethodName;
        var (oneArgSummary, twoArgSummary) = BuildMappingSummaries(mapping);
        var contextParameter = ContextParameter(mapping);
        var contextArgument = ContextArgument(mapping);

        if (mapping.Includes is { Count: > 0 } includes)
        {
            EmitPolymorphicMapping(writer, mapping, includes, source, destination, methodName, oneArgSummary, useNullableReferenceTypes, report);
            return;
        }

        if (mapping.Factory is not null)
        {
            EmitFactoryMapping(writer, mapping, source, destination, methodName, oneArgSummary, useNullableReferenceTypes, report);
            return;
        }

        if (mapping.ConstructorParameterProperties is { Count: > 0 } constructorProperties)
        {
            EmitConstructorBasedMapping(writer, mapping, constructorProperties, source, destination, methodName, capabilities, report);
            return;
        }

        var initOnlyProperties = mapping.Properties.Where(p => p.DestinationIsInitOnly).ToList();

        if (initOnlyProperties.Count == 0)
        {
            var isSelfRecursive = mapping.MaxDepth > 0 && mapping.Properties.Any(p => IsSelfRecursive(p, mapping));
            var newDestinationExpression = BuildNewDestinationExpression(mapping, destination, useNullableReferenceTypes, report);

            writer.Summary(oneArgSummary);
            writer.WriteLine($"public static {destination} {methodName}(this {source} source{contextParameter})");
            using (writer.Indent())
            {
                writer.WriteLine($"=> source.{methodName}({newDestinationExpression}{contextArgument});");
            }

            writer.WriteLine();

            if (!isSelfRecursive)
            {
                writer.Summary(twoArgSummary);
                writer.WriteLine($"public static {destination} {methodName}(this {source} source, {destination} destination{contextParameter})");
                using (writer.Block())
                {
                    EmitAssignments(writer, mapping.Properties, useNullableReferenceTypes);
                    writer.WriteLine("return destination;");
                }

                writer.WriteLine();
                return;
            }

            // MaxDepth + self-reference: thread a depth counter through a private overload.
            writer.Summary(twoArgSummary);
            writer.WriteLine($"public static {destination} {methodName}(this {source} source, {destination} destination{contextParameter})");
            using (writer.Indent())
            {
                writer.WriteLine($"=> source.{methodName}(destination, 0{contextArgument});");
            }

            writer.WriteLine();

            writer.WriteLine($"private static {destination} {methodName}(this {source} source, {destination} destination, int depth{contextParameter})");
            using (writer.Block())
            {
                EmitAssignments(writer, mapping.Properties, useNullableReferenceTypes, mapping);
                writer.WriteLine("return destination;");
            }

            writer.WriteLine();
            return;
        }

        // Init-only properties must be set via object-initializer syntax; the two-arg overload
        // is omitted (AM008), remaining regular-`set` properties are still assigned after.
        report?.Invoke(Diagnostic.Create(
            Diagnostics.TwoArgMapperOmittedInitOnly,
            Location.None,
            mapping.Source.DisplayName,
            mapping.Destination.DisplayName,
            methodName));

        // Broadened to also pick up any required-but-mutable property alongside the init-only
        // ones - both need to land in this same object-initializer (see the class-level note).
        var initializerAssignments = BuildMustInitializeAssignments(mapping, mapping.Properties, exclude: null, useNullableReferenceTypes, report);

        var remainingProperties = mapping.Properties.Where(p => !p.DestinationIsInitOnly && !p.DestinationIsRequired).ToList();

        writer.Summary(oneArgSummary);
        writer.WriteLine($"public static {destination} {methodName}(this {source} source{contextParameter})");
        using (writer.Block())
        {
            writer.WriteLine($"var destination = new {destination} {{ {string.Join(", ", initializerAssignments)} }};");
            EmitAssignments(writer, remainingProperties, useNullableReferenceTypes);
            writer.WriteLine("return destination;");
        }

        writer.WriteLine();
    }

    private static void EmitFactoryMapping(
        CodeWriter writer,
        MappingModel mapping,
        string source,
        string destination,
        string methodName,
        string oneArgSummary,
        bool useNullableReferenceTypes,
        System.Action<Diagnostic>? report)
    {
        report?.Invoke(Diagnostic.Create(
            Diagnostics.TwoArgMapperOmittedInitOnly,
            Location.None,
            mapping.Source.DisplayName,
            mapping.Destination.DisplayName,
            methodName));

        writer.Summary(oneArgSummary);
        writer.WriteLine($"public static {destination} {methodName}(this {source} source{ContextParameter(mapping)})");
        using (writer.Block())
        {
            writer.WriteLine($"var destination = {FactoryCall(mapping)};");
            EmitAssignments(writer, mapping.Properties, useNullableReferenceTypes);
            writer.WriteLine("return destination;");
        }

        writer.WriteLine();
    }

    private static string FactoryCall(MappingModel mapping)
        => $"{mapping.Factory!.MethodHost.FullyQualifiedName}.{mapping.Factory.MethodName}(source{(mapping.Factory.AcceptsContext ? ", context" : "")})";

    private static (string OneArg, string TwoArg) BuildMappingSummaries(MappingModel mapping)
    {
        var source = CodeWriter.Escape(mapping.Source.DisplayName);
        var destination = CodeWriter.Escape(mapping.Destination.DisplayName);

        return (
            $"Maps a <c>{source}</c> to a new <c>{destination}</c>.",
            $"Maps a <c>{source}</c> onto an existing <c>{destination}</c> instance.");
    }

    // constructorProperties (in constructor-parameter order) become positional arguments;
    // any other init-only property becomes a trailing object-initializer entry; any regular
    // settable property is assigned afterward via EmitAssignments - the same three destinations
    // a property could go to in the object-initializer-only shape, just with the constructor
    // call taking some of them instead of `new Dest()`.
    private static void EmitConstructorBasedMapping(
        CodeWriter writer,
        MappingModel mapping,
        IReadOnlyList<string> constructorProperties,
        string source,
        string destination,
        string methodName,
        ConsumerCapabilities capabilities,
        System.Action<Diagnostic>? report)
    {
        var useNullableReferenceTypes = capabilities.UseNullableReferenceTypes;

        report?.Invoke(Diagnostic.Create(
            Diagnostics.TwoArgMapperOmittedInitOnly,
            Location.None,
            mapping.Source.DisplayName,
            mapping.Destination.DisplayName,
            methodName));

        var (construction, remainingProperties) = BuildConstructorBasedConstruction(
            mapping, constructorProperties, destination, useNullableReferenceTypes, report);

        var (oneArgSummary, _) = BuildMappingSummaries(mapping);
        writer.Summary(oneArgSummary);
        writer.WriteLine($"public static {destination} {methodName}(this {source} source{ContextParameter(mapping)})");
        using (writer.Block())
        {
            writer.WriteLine($"var destination = {construction};");
            EmitAssignments(writer, remainingProperties, useNullableReferenceTypes);
            writer.WriteLine("return destination;");
        }

        writer.WriteLine();
    }

    // Shape 1's `new Dest()` call has no properties routed through TryMatchConstructor and no
    // true init-only properties (both handled by other shapes already) - the only reason it
    // would ever need an object-initializer instead of a bare parameterless call is a
    // required-but-mutable property, which still has to be set within this same expression.
    private static string BuildNewDestinationExpression(
        MappingModel mapping, string destination, bool useNullableReferenceTypes, System.Action<Diagnostic>? report)
    {
        var assignments = BuildMustInitializeAssignments(mapping, mapping.Properties, exclude: null, useNullableReferenceTypes, report);

        return assignments.Count > 0
            ? $"new {destination} {{ {string.Join(", ", assignments)} }}"
            : $"new {destination}()";
    }

    private static (string Construction, List<PropertyMappingModel> RemainingProperties) BuildConstructorBasedConstruction(
        MappingModel mapping,
        IReadOnlyList<string> constructorProperties,
        string destination,
        bool useNullableReferenceTypes,
        System.Action<Diagnostic>? report)
    {
        var byName = mapping.Properties.ToDictionary(p => p.DestinationPropertyName);
        var constructorSet = new HashSet<string>(constructorProperties);

        // Every name in constructorProperties is guaranteed present, unconditioned, and
        // resolvable - MappingResolver.TryMatchConstructor only returns a match when that
        // holds for all of them.
        var constructorArgs = constructorProperties
            .Select(name => BuildValueExpression(byName[name], useNullableReferenceTypes)!);

        var initializerAssignments = BuildMustInitializeAssignments(mapping, mapping.Properties, constructorSet, useNullableReferenceTypes, report);

        var remainingProperties = mapping.Properties
            .Where(p => !p.DestinationIsInitOnly && !p.DestinationIsRequired && !constructorSet.Contains(p.DestinationPropertyName))
            .ToList();

        var constructorCall = $"new {destination}({string.Join(", ", constructorArgs)})";
        var construction = initializerAssignments.Count > 0
            ? $"{constructorCall} {{ {string.Join(", ", initializerAssignments)} }}"
            : constructorCall;

        return (construction, remainingProperties);
    }

    private static (string Construction, List<PropertyMappingModel> RemainingProperties) BuildInitOnlyConstruction(
        MappingModel mapping, string destination, bool useNullableReferenceTypes, System.Action<Diagnostic>? report)
    {
        var initializerAssignments = BuildMustInitializeAssignments(mapping, mapping.Properties, exclude: null, useNullableReferenceTypes, report);
        var remainingProperties = mapping.Properties.Where(p => !p.DestinationIsInitOnly && !p.DestinationIsRequired).ToList();
        var construction = $"new {destination} {{ {string.Join(", ", initializerAssignments)} }}";

        return (construction, remainingProperties);
    }

    // Emits a public one-arg dispatcher (`source switch { Dog d => d.ToDogDto(), ..., _ =>
    // source.ToAnimalDtoBase() }`) plus a private base-case helper (none for an abstract destination),
    // and a two-arg overload when every derived mapping has one (else AM027). Self-recursion
    // (MaxDepth) isn't threaded through the base helper; see AM020.
    private static void EmitPolymorphicMapping(
        CodeWriter writer,
        MappingModel mapping,
        IReadOnlyList<PolymorphicIncludeModel> includes,
        string source,
        string destination,
        string methodName,
        string oneArgSummary,
        bool useNullableReferenceTypes,
        System.Action<Diagnostic>? report)
    {
        if (!mapping.SupportsUpdateInPlace)
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.TwoArgMapperOmittedPolymorphic,
                Location.None,
                mapping.Source.DisplayName,
                mapping.Destination.DisplayName,
                methodName));
        }

        var baseMethodName = $"{methodName}Base";
        var baseContext = mapping.Context is null ? "" : "context";
        var noInclude = $"throw new global::System.InvalidOperationException(\"No {(includes.Any(i => i.Predicate is not null) ? "[MapInclude] or [MapIncludeWhen]" : "[MapInclude]")} on the mapping from '{EscapeString(mapping.Source.DisplayName)}' to '{EscapeString(mapping.Destination.DisplayName)}' covers '\" + source.GetType() + \"'.\")";

        writer.Summary(oneArgSummary);
        writer.WriteLine($"public static {destination} {methodName}(this {source} source{ContextParameter(mapping)})");
        using (writer.Indent())
        {
            writer.WriteLine("=> source switch");
            using (writer.Block(closeSuffix: ";"))
            {
                foreach (var include in includes)
                {
                    writer.WriteLine(include.Predicate is { } predicate
                        ? $"_ when {predicate.Call("source")} => source.{include.MethodName}({(include.PassContext ? "context" : "")}),"
                        : $"{include.DerivedSource.FullyQualifiedName} d => d.{include.MethodName}({(include.PassContext ? "context" : "")}),");
                }

                writer.WriteLine(mapping.DestinationIsAbstract
                    ? $"_ => {noInclude}"
                    : $"_ => source.{baseMethodName}({baseContext})");
            }
        }

        writer.WriteLine();

        if (mapping.SupportsUpdateInPlace)
        {
            EmitPolymorphicUpdateInPlace(writer, mapping, includes, source, destination, methodName, baseMethodName, noInclude, useNullableReferenceTypes);
        }

        if (!mapping.DestinationIsAbstract)
        {
            EmitPolymorphicBaseMethod(writer, mapping, source, destination, baseMethodName, useNullableReferenceTypes, report);
        }
    }

    private static void EmitPolymorphicUpdateInPlace(
        CodeWriter writer,
        MappingModel mapping,
        IReadOnlyList<PolymorphicIncludeModel> includes,
        string source,
        string destination,
        string methodName,
        string baseMethodName,
        string noInclude,
        bool useNullableReferenceTypes)
    {
        var (_, twoArgSummary) = BuildMappingSummaries(mapping);
        var baseContext = mapping.Context is null ? "" : "context";

        writer.Summary(twoArgSummary + (mapping.ReplaceOnTypeMismatch
            ? " If the instance isn't of the type the source maps to, returns a new instance of that type instead."
            : " Throws <see cref=\"global::System.InvalidOperationException\"/> if the instance isn't of the type the source maps to."));
        writer.WriteLine($"public static {destination} {methodName}(this {source} source, {destination} destination{ContextParameter(mapping)})");
        using (writer.Block())
        {
            writer.WriteLine("switch (source)");
            using (writer.Block())
            {
                for (var i = 0; i < includes.Count; i++)
                {
                    var include = includes[i];
                    var derivedSource = include.DerivedSource.FullyQualifiedName;
                    var derivedDestination = include.DerivedDestination.FullyQualifiedName;
                    var exactType = include.DerivedIsPolymorphic ? "" : $" && destination.GetType() == typeof({derivedDestination})";
                    var context = include.PassContext ? ", context" : "";

                    writer.WriteLine(include.Predicate is { } predicate
                        ? $"case var source{i} when {predicate.Call($"source{i}")}:"
                        : $"case {derivedSource} source{i}:");
                    using (writer.Indent())
                    {
                        writer.WriteLine($"if (destination is {derivedDestination} destination{i}{exactType})");
                        using (writer.Indent())
                        {
                            writer.WriteLine($"return source{i}.{include.MethodName}(destination{i}{context});");
                        }

                        writer.WriteLine(mapping.ReplaceOnTypeMismatch
                            ? $"return source{i}.{include.MethodName}({(include.PassContext ? "context" : "")});"
                            : TypeMismatchThrow(derivedDestination));
                    }
                }

                writer.WriteLine("default:");
                using (writer.Indent())
                {
                    if (mapping.DestinationIsAbstract)
                    {
                        writer.WriteLine($"{noInclude};");
                    }
                    else
                    {
                        writer.WriteLine($"if (destination.GetType() != typeof({destination}))");
                        using (writer.Indent())
                        {
                            writer.WriteLine(mapping.ReplaceOnTypeMismatch
                                ? $"return source.{baseMethodName}({baseContext});"
                                : TypeMismatchThrow(destination));
                        }

                        EmitAssignments(writer, mapping.Properties, useNullableReferenceTypes);
                        writer.WriteLine("return destination;");
                    }
                }
            }
        }

        writer.WriteLine();
    }

    private static string TypeMismatchThrow(string expectedDestination)
        => $"throw new global::System.InvalidOperationException(\"Can't update a '\" + destination.GetType() + \"' from a '\" + source.GetType() + \"', which maps to '\" + typeof({expectedDestination}) + \"'. Map to a new instance, or set OnTypeMismatch = TypeMismatchBehavior.Replace to have one returned.\");";

    private static string EscapeString(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static void EmitPolymorphicBaseMethod(
        CodeWriter writer,
        MappingModel mapping,
        string source,
        string destination,
        string baseMethodName,
        bool useNullableReferenceTypes,
        System.Action<Diagnostic>? report)
    {
        string construction;
        List<PropertyMappingModel> remainingProperties;

        if (mapping.Factory is not null)
        {
            construction = FactoryCall(mapping);
            remainingProperties = mapping.Properties.ToList();
        }
        else if (mapping.ConstructorParameterProperties is { Count: > 0 } constructorProperties)
        {
            (construction, remainingProperties) = BuildConstructorBasedConstruction(
                mapping, constructorProperties, destination, useNullableReferenceTypes, report);
        }
        else if (mapping.Properties.Any(p => p.DestinationIsInitOnly))
        {
            (construction, remainingProperties) = BuildInitOnlyConstruction(mapping, destination, useNullableReferenceTypes, report);
        }
        else
        {
            construction = BuildNewDestinationExpression(mapping, destination, useNullableReferenceTypes, report);
            remainingProperties = mapping.Properties.ToList();
        }

        writer.WriteLine($"private static {destination} {baseMethodName}(this {source} source{ContextParameter(mapping)})");
        using (writer.Block())
        {
            writer.WriteLine($"var destination = {construction};");
            EmitAssignments(writer, remainingProperties, useNullableReferenceTypes);
            writer.WriteLine("return destination;");
        }

        writer.WriteLine();
    }

    // Builds `Name = value` entries for every property that must be set within the same
    // object-initializer/constructor-call expression that constructs the destination: true
    // init-only properties (their accessor kind enforces it) and 'required' properties (C#
    // enforces this on the object-creation expression itself, regardless of accessor kind - a
    // later statement doesn't count, see the class-level note above). MappingResolver already
    // guarantees a 'required' property here never has an active [MapCondition] (AM014); a
    // non-required init-only property still might, and is reported (AM007) and left out of the
    // initializer - safe for init-only (merely optional), which is why only that combination is
    // still allowed to reach this point.
    private static List<string> BuildMustInitializeAssignments(
        MappingModel mapping,
        IEnumerable<PropertyMappingModel> properties,
        HashSet<string>? exclude,
        bool useNullableReferenceTypes,
        System.Action<Diagnostic>? report)
    {
        var assignments = new List<string>();

        foreach (var property in properties)
        {
            if (!(property.DestinationIsInitOnly || property.DestinationIsRequired))
            {
                continue;
            }

            if (exclude is not null && exclude.Contains(property.DestinationPropertyName))
            {
                continue;
            }

            if (property.ConditionMethodName is not null)
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.ConditionOnInitOnlyPropertyUnsupported,
                    Location.None,
                    property.DestinationPropertyName,
                    mapping.Source.DisplayName,
                    mapping.Destination.DisplayName));
                continue;
            }

            var value = BuildValueExpression(property, useNullableReferenceTypes);

            if (value is not null)
            {
                assignments.Add($"{property.DestinationPropertyName} = {value}");
            }
        }

        return assignments;
    }

    // Depth guard and [MapCondition] guard are ANDed into one `if` when both apply - either
    // being false means the same thing: leave the property at its default.
    private static void EmitAssignments(
        CodeWriter writer,
        IEnumerable<PropertyMappingModel> properties,
        bool useNullableReferenceTypes,
        MappingModel? recursionContext = null)
    {
        foreach (var property in properties)
        {
            var isRecursive = recursionContext is not null && IsSelfRecursive(property, recursionContext);

            if (!isRecursive && property.CollectionKey is not null)
            {
                EmitGuarded(writer, BuildStatementGuard(property), () => EmitKeyedCollectionUpdate(writer, property, useNullableReferenceTypes));
                continue;
            }

            if (!isRecursive && property.UpdateNestedInPlace)
            {
                EmitGuarded(writer, BuildStatementGuard(property), () => EmitNestedUpdateInPlace(writer, property, useNullableReferenceTypes));
                continue;
            }

            if (!isRecursive && ShouldUseLoopMaterialization(property))
            {
                EmitLoopMaterializedAssignment(writer, property);
                continue;
            }

            if (property.SkipNullConvertedValue)
            {
                EmitGuarded(writer, BuildConditionGuard(property), () => EmitSkipNullConvertedAssignment(writer, property));
                continue;
            }

            var value = isRecursive
                ? BuildRecursiveValueExpression(property, useNullableReferenceTypes)
                : BuildValueExpression(property, useNullableReferenceTypes);

            if (value is null)
            {
                continue;
            }

            var guards = new List<string>();

            if (isRecursive)
            {
                guards.Add($"depth < {recursionContext!.MaxDepth}");
            }

            if (BuildPropertyGuard(property) is { } propertyGuard)
            {
                guards.Add(propertyGuard);
            }

            if (guards.Count == 0)
            {
                writer.WriteLine($"destination.{property.DestinationPropertyName} = {value};");
                continue;
            }

            writer.WriteLine($"if ({string.Join(" && ", guards)})");
            using (writer.Indent())
            {
                writer.WriteLine($"destination.{property.DestinationPropertyName} = {value};");
            }
        }
    }

    // A presized loop instead of `source.Prop.Select(x => x.ToDto()).ToList()` - skips the
    // Select iterator allocation and its per-element delegate/enumerator indirection. Only
    // reachable for a non-recursive Enumerable property whose source Count/Length is cheap
    // (List<T>/array - see SourceCountAccessor) and whose destination is List<T>/T[]; every
    // other shape (same element type, HashSet/ImmutableArray/ObservableCollection, a nullable
    // source, the self-recursive MaxDepth case) still goes through BuildValueExpression/
    // BuildRecursiveValueExpression unchanged.
    private static bool ShouldUseLoopMaterialization(PropertyMappingModel property)
        => property.Kind == PropertyMappingKind.Enumerable &&
           !property.DestinationIsInitOnly &&
           !property.SourceIsNullable &&
           property.NullGuardedSourcePaths is null &&
           property.SourceCountAccessor != SourceCountAccessor.None &&
           property.DestinationCollectionShape is CollectionShape.List or CollectionShape.Array &&
           property.ElementSourceType is not null &&
           property.ElementDestinationType is not null &&
           property.ElementSourceType.FullyQualifiedName != property.ElementDestinationType.FullyQualifiedName;

    private static void EmitLoopMaterializedAssignment(CodeWriter writer, PropertyMappingModel property)
    {
        var countExpr = $"source.{property.SourcePropertyName}.{(property.SourceCountAccessor == SourceCountAccessor.Length ? "Length" : "Count")}";
        var elementType = property.ElementDestinationType!.FullyQualifiedName;
        var elementValue = $"source.{property.SourcePropertyName}[i].{property.ElementMethodName}({ContextOnly(property)})";
        var destinationProperty = property.DestinationPropertyName;

        EmitGuarded(writer, BuildPropertyGuard(property), () =>
        {
            if (property.DestinationCollectionShape == CollectionShape.Array)
            {
                writer.WriteLine($"destination.{destinationProperty} = new {elementType}[{countExpr}];");
                writer.WriteLine($"for (var i = 0; i < {countExpr}; i++)");
                using (writer.Indent())
                {
                    writer.WriteLine($"destination.{destinationProperty}[i] = {elementValue};");
                }
            }
            else
            {
                writer.WriteLine($"destination.{destinationProperty} = new List<{elementType}>({countExpr});");
                writer.WriteLine($"for (var i = 0; i < {countExpr}; i++)");
                using (writer.Indent())
                {
                    writer.WriteLine($"destination.{destinationProperty}.Add({elementValue});");
                }
            }
        });
    }

    private static string? BuildConditionGuard(PropertyMappingModel property)
        => property.ConditionMethodName is null
            ? null
            : $"{property.MethodHostType!.FullyQualifiedName}.{property.ConditionMethodName}(source{(property.ConditionAcceptsDestination ? ", destination" : "")}{(property.ConditionAcceptsContext ? ", context" : "")})";

    private static string? BuildSkipNullGuard(PropertyMappingModel property)
        => property.SkipNullSourcePaths is { Count: > 0 } paths
            ? string.Join(" && ", paths.Select(path => $"source.{path} != null"))
            : null;

    // An update in place leaves the destination alone when a nullable segment of its source path is null.
    private static string? BuildStatementGuard(PropertyMappingModel property)
    {
        var guards = new[] { NullPathCheck(property, "source") is { } check ? $"!({check})" : null, BuildPropertyGuard(property) }
            .Where(guard => guard is not null)
            .ToList();

        return guards.Count > 0 ? string.Join(" && ", guards) : null;
    }

    private static string? BuildPropertyGuard(PropertyMappingModel property)
    {
        var guards = new[] { BuildSkipNullGuard(property), BuildConditionGuard(property) }
            .Where(guard => guard is not null)
            .ToList();

        return guards.Count > 0 ? string.Join(" && ", guards) : null;
    }

    private static void EmitSkipNullConvertedAssignment(CodeWriter writer, PropertyMappingModel property)
    {
        var local = $"converted{property.DestinationPropertyName}";
        writer.WriteLine($"var {local} = {ConverterCall(property, "source")};");
        writer.WriteLine($"if ({local} != null)");
        using (writer.Indent())
        {
            writer.WriteLine($"destination.{property.DestinationPropertyName} = {local};");
        }
    }

    // Real braces, not writer.Indent(): a multi-statement body would otherwise only have its
    // first line gated.
    private static void EmitGuarded(CodeWriter writer, string? guard, System.Action emitBody)
    {
        if (guard is null)
        {
            emitBody();
            return;
        }

        writer.WriteLine($"if ({guard})");
        using (writer.Block())
        {
            emitBody();
        }
    }

    private static bool IsSelfRecursive(PropertyMappingModel property, MappingModel mapping)
        => property.Kind switch
        {
            PropertyMappingKind.Nested =>
                property.SourceType.FullyQualifiedName == mapping.Source.FullyQualifiedName &&
                property.DestinationType.FullyQualifiedName == mapping.Destination.FullyQualifiedName,

            PropertyMappingKind.Enumerable =>
                property.ElementSourceType?.FullyQualifiedName == mapping.Source.FullyQualifiedName &&
                property.ElementDestinationType?.FullyQualifiedName == mapping.Destination.FullyQualifiedName,

            _ => false
        };

    // Calls the private (source, destination, depth) overload directly with depth + 1 - the
    // public entry point would reset the counter each hop. The trailing `!` suppresses a
    // nullable warning; dropped entirely (not just no-op'd) when useNullableReferenceTypes is
    // false, since the `!` syntax itself needs C# 8+.
    private static string? BuildRecursiveValueExpression(PropertyMappingModel property, bool useNullableReferenceTypes)
        => WithNullPathCheck(property, BuildRecursiveValueExpressionCore(property, useNullableReferenceTypes), useNullableReferenceTypes);

    private static string? BuildRecursiveValueExpressionCore(PropertyMappingModel property, bool useNullableReferenceTypes)
        => property.Kind switch
        {
            PropertyMappingKind.Nested =>
                property.SourceIsNullable
                    ? $"source.{property.SourcePropertyName}?.{property.NestedMethodName}(new {property.DestinationType.FullyQualifiedName}(), depth + 1{ContextSuffix(property)}){(useNullableReferenceTypes ? "!" : "")}"
                    : $"source.{property.SourcePropertyName}.{property.NestedMethodName}(new {property.DestinationType.FullyQualifiedName}(), depth + 1{ContextSuffix(property)})",

            PropertyMappingKind.Enumerable when property.ElementDestinationType is not null =>
                property.DestinationCollectionShape switch
                {
                    CollectionShape.ObservableCollection => BuildRecursiveObservableCollectionValue(property),
                    CollectionShape.ImmutableArray => BuildRecursiveImmutableArrayValue(property),
                    _ => $"source.{property.SourcePropertyName}{(property.SourceIsNullable ? "?." : ".")}Select(x => x.{property.ElementMethodName}(new {property.ElementDestinationType.FullyQualifiedName}(), depth + 1{ContextSuffix(property)})).{MaterializeCall(property.DestinationCollectionShape)}"
                },

            _ => null
        };

    private static string BuildRecursiveObservableCollectionValue(PropertyMappingModel property)
    {
        var elements = $"source.{property.SourcePropertyName}.Select(x => x.{property.ElementMethodName}(new {property.ElementDestinationType!.FullyQualifiedName}(), depth + 1{ContextSuffix(property)}))";
        var construction = $"new {property.DestinationType.FullyQualifiedName}({elements})";

        return property.SourceIsNullable
            ? $"source.{property.SourcePropertyName} is null ? null! : {construction}"
            : construction;
    }

    private static string BuildRecursiveImmutableArrayValue(PropertyMappingModel property)
    {
        var materialized = $"source.{property.SourcePropertyName}.Select(x => x.{property.ElementMethodName}(new {property.ElementDestinationType!.FullyQualifiedName}(), depth + 1{ContextSuffix(property)})).ToImmutableArray()";

        return property.SourceIsNullable
            ? $"source.{property.SourcePropertyName} is null ? global::System.Collections.Immutable.ImmutableArray<{property.ElementDestinationType.FullyQualifiedName}>.Empty : {materialized}"
            : materialized;
    }

    private static string? BuildValueExpression(PropertyMappingModel property, bool useNullableReferenceTypes)
        => WithNullPathCheck(property, BuildValueExpressionCore(property, useNullableReferenceTypes), useNullableReferenceTypes);

    private static string? WithNullPathCheck(PropertyMappingModel property, string? value, bool useNullableReferenceTypes)
        => value is null || NullPathCheck(property, "source") is not { } check
            ? value
            : $"({check} ? {NullPathFallback(property, useNullableReferenceTypes)} : {value})";

    // SkipNullSourceValues already guards every nullable segment of an assignment, leaving the
    // destination unchanged; a projection builds a new object, so it always needs the check.
    private static string? NullPathCheck(PropertyMappingModel property, string sourceExpr, bool evenWithSkipNull = false)
        => property.NullGuardedSourcePaths is { Count: > 0 } paths && (evenWithSkipNull || property.SkipNullSourcePaths is null)
            ? string.Join(" || ", paths.Select(path => $"{sourceExpr}.{path} == null"))
            : null;

    private static string NullPathFallback(PropertyMappingModel property, bool useNullableReferenceTypes)
        => property.DefaultValueLiteral ?? $"default({property.DestinationType.FullyQualifiedName}){(useNullableReferenceTypes && !property.DestinationType.FullyQualifiedName.EndsWith("?") ? "!" : "")}";

    private static string? BuildValueExpressionCore(PropertyMappingModel property, bool useNullableReferenceTypes)
    {
        var value = property.Kind switch
        {
            PropertyMappingKind.Direct =>
                $"source.{property.SourcePropertyName}",

            PropertyMappingKind.Nested =>
                property.SourceIsNullable
                    ? $"source.{property.SourcePropertyName}?.{property.NestedMethodName}({ContextOnly(property)}){(useNullableReferenceTypes ? "!" : "")}"
                    : $"source.{property.SourcePropertyName}.{property.NestedMethodName}({ContextOnly(property)})",

            PropertyMappingKind.Enumerable =>
                EmitEnumerableImperativeValue(property),

            PropertyMappingKind.Converted =>
                ConverterCall(property, "source"),

            PropertyMappingKind.EnumConversion =>
                property.EnumConversion == EnumConversionKind.ToUnderlyingType
                    ? $"({property.DestinationType.FullyQualifiedName})source.{property.SourcePropertyName}"
                    : $"source.{property.SourcePropertyName}.ToString()",

            _ => null
        };

        // Set only for Direct/Converted (see PropertyMappingModel) - [MapDefault]'s substitute
        // value, applied via `??` rather than assigned unconditionally.
        return value is not null && property.DefaultValueLiteral is not null
            ? $"{value} ?? {property.DefaultValueLiteral}"
            : value;
    }

    private static string? EmitEnumerableImperativeValue(PropertyMappingModel property)
    {
        if (property.ElementSourceType is null || property.ElementDestinationType is null)
        {
            return null;
        }

        if (property.DestinationCollectionShape == CollectionShape.ObservableCollection)
        {
            return BuildObservableCollectionValue(property);
        }

        if (property.DestinationCollectionShape == CollectionShape.ImmutableArray)
        {
            return BuildImmutableArrayValue(property);
        }

        var accessor = property.SourceIsNullable ? "?." : ".";
        var materialize = MaterializeCall(property.DestinationCollectionShape);

        if (property.ElementSourceType.FullyQualifiedName == property.ElementDestinationType.FullyQualifiedName)
        {
            return $"source.{property.SourcePropertyName}{accessor}{materialize}";
        }

        return $"source.{property.SourcePropertyName}{accessor}Select(x => x.{property.ElementMethodName}({ContextOnly(property)})).{materialize}";
    }

    // No BCL extension materializes into ObservableCollection<T> - needs a wrapping constructor
    // call instead of a suffix, so a nullable source needs an explicit null check rather than
    // `?.` (which can't chain into a `new` expression).
    private static string BuildObservableCollectionValue(PropertyMappingModel property)
    {
        var elements = property.ElementSourceType!.FullyQualifiedName == property.ElementDestinationType!.FullyQualifiedName
            ? $"source.{property.SourcePropertyName}"
            : $"source.{property.SourcePropertyName}.Select(x => x.{property.ElementMethodName}({ContextOnly(property)}))";

        var construction = $"new {property.DestinationType.FullyQualifiedName}({elements})";

        return property.SourceIsNullable
            ? $"source.{property.SourcePropertyName} is null ? null! : {construction}"
            : construction;
    }

    // ImmutableArray<T> is a value type - `source.Prop?.ToImmutableArray()` on a nullable source
    // produces ImmutableArray<T>? (a genuinely different, incompatible type), not just an NRT
    // warning the way a reference-type shape would get. Falls back to ImmutableArray<T>.Empty
    // (not `default`, an uninitialized ImmutableArray that throws on most member access).
    private static string BuildImmutableArrayValue(PropertyMappingModel property)
    {
        var elements = property.ElementSourceType!.FullyQualifiedName == property.ElementDestinationType!.FullyQualifiedName
            ? $"source.{property.SourcePropertyName}"
            : $"source.{property.SourcePropertyName}.Select(x => x.{property.ElementMethodName}({ContextOnly(property)}))";

        var materialized = $"{elements}.ToImmutableArray()";

        return property.SourceIsNullable
            ? $"source.{property.SourcePropertyName} is null ? global::System.Collections.Immutable.ImmutableArray<{property.ElementDestinationType.FullyQualifiedName}>.Empty : {materialized}"
            : materialized;
    }
}
