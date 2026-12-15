using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// IDs are assigned in implementation order, not renumbered (AM008 came after AM009). IDs are
// never reused, only retired - see AnalyzerReleases.Shipped.md.
internal static class Diagnostics
{
    public static readonly DiagnosticDescriptor UnmappedDestinationProperty = new(
        id: "AM001",
        title: "Destination property has no matching source",
        messageFormat: "Property '{0}' on '{1}' has no matching source property and was left at its default value. Add a [MapProperty] override or a [MapIgnore] to silence this.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    // Same AM001 - picked over the above only when NameSuggestion finds a close source property.
    public static readonly DiagnosticDescriptor UnmappedDestinationPropertyWithSuggestion = new(
        id: "AM001",
        title: "Destination property has no matching source",
        messageFormat: "Property '{0}' on '{1}' has no matching source property and was left at its default value. Did you mean '{2}'? Add a [MapProperty] override or a [MapIgnore] to silence this.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ProjectionCycleSkipped = new(
        id: "AM002",
        title: "Projection skipped due to mapping cycle",
        messageFormat: "A SQL projection for '{0}' -> '{1}' could not be generated because the mapping graph is cyclic. The imperative mapping method is still available; use it after materializing results from the database.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor IncompatiblePropertyTypes = new(
        id: "AM003",
        title: "Incompatible property types",
        messageFormat: "Cannot map '{0}.{1}' ({2}) to '{3}.{4}' ({5}): no implicit conversion exists and no nested mapping is declared. Add a [MapProperty] with a compatible source, declare a [MapTo] between the two property types, or add [MapIgnore].",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ConditionMethodNotFound = new(
        id: "AM004",
        title: "Condition method not found or has an invalid signature",
        messageFormat: "The [MapCondition] on '{0}' for destination property '{1}' references '{2}'. No accessible 'static bool {2}({0})' or 'static bool {2}({0}, {3}?)' method was found.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ConditionalPropertyExcludedFromProjection = new(
        id: "AM005",
        title: "Property excluded from SQL projection due to [MapCondition]",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' has a [MapCondition] and was left out of the SQL projection (it will be left at its default value there). The condition is still honored by the imperative mapper.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoParameterlessConstructor = new(
        id: "AM006",
        title: "Destination has no accessible parameterless constructor",
        messageFormat: "Mapping from '{0}' to '{1}' was skipped entirely because the destination has no accessible parameterless constructor and no constructor whose parameters could all be matched to mapped, unconditioned properties: {2}. Add a parameterless constructor, map the missing property, or make every constructor parameter resolvable.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ConditionOnInitOnlyPropertyUnsupported = new(
        id: "AM007",
        title: "[MapCondition] on an init-only destination property is not supported",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' combines [MapCondition] with an init-only destination setter, which isn't supported — the property was left out of the generated mapping. Remove the condition or change the destination setter to a regular 'set'.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ConverterMethodNotFound = new(
        id: "AM009",
        title: "Converter method not found or has an invalid signature",
        messageFormat: "The [MapUsing] on '{0}' for destination property '{1}' references '{2}'. No accessible 'static {3} {2}({0})' method (or one returning a type implicitly convertible to '{3}') was found.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TwoArgMapperOmittedInitOnly = new(
        id: "AM008",
        title: "Two-argument mapper omitted for a destination that can't be populated after construction",
        messageFormat: "The two-argument '{2}(source, destination)' overload (and the IMapper .Map(source, destination) overload) were omitted for '{0}' -> '{1}' because the destination has init-only properties or is built through a constructor or a [MapFactory] method, so its mapped values can't be assigned into an existing instance. Use '{2}(source)' or Map<TDestination>(source) instead.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousFlattenedMapping = new(
        id: "AM010",
        title: "Ambiguous naming-convention flattening match",
        messageFormat: "Destination property '{0}' on '{1}' has no matching source property, and its name matches more than one possible chain of nested source properties (naming-convention flattening), so it was left unmapped rather than guessing. Add a [MapProperty] naming the specific dotted path (e.g. \"HomeAddress.City\") to state which one, or [MapIgnore] to silence this.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateMappingDeclaration = new(
        id: "AM011",
        title: "Duplicate mapping declaration",
        messageFormat: "The mapping from '{0}' to '{1}' is declared more than once (via [MapTo] and/or [MapFrom], including one implied by [GenerateReverse]). Only the last one encountered is used - remove all but one, or make sure they agree.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AttributeOnIgnoredProperty = new(
        id: "AM012",
        title: "An attribute override targets a property excluded by [MapIgnore]",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' has {3} configured, but a [MapIgnore] already excludes it from this mapping, so the configuration is never consulted and the property is always left at its default value here. Remove it, or scope the [MapIgnore] to a different source type.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor RequiredPropertyUnmapped = new(
        id: "AM013",
        title: "Required destination property has no resolved mapping",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' is declared 'required' but has no resolved mapping and was left unset. The generated mapping method will fail to compile (CS9035, 'required member must be set'). Add a matching source property, a [MapProperty] override, a [MapDefault], or remove the 'required' modifier.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ConditionOnRequiredPropertyUnsupported = new(
        id: "AM014",
        title: "[MapCondition] on a required destination property is not supported",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' combines [MapCondition] with a 'required' destination property, which isn't supported - a required member has to be set unconditionally wherever the destination is constructed, so it can't also be left unmapped based on a runtime check. The property was left out of the generated mapping (see AM013). Remove the [MapCondition], or remove 'required' from the property.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIgnoreSourceTypeNeverMapped = new(
        id: "AM015",
        title: "[MapIgnore] source type doesn't match any declared mapping",
        messageFormat: "The [MapIgnore(typeof({0}))] on '{1}.{2}' doesn't match any declared mapping into '{1}' - '{0}' is never actually a source for this destination, so this [MapIgnore] has no effect. Check for a typo, or remove it if it's stale.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor RedundantMapIgnore = new(
        id: "AM016",
        title: "Redundant [MapIgnore] attributes",
        messageFormat: "Property '{0}' on '{1}' has redundant [MapIgnore] attributes - {2}",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicatePropertyAttribute = new(
        id: "AM017",
        title: "Duplicate property-level attribute declaration",
        messageFormat: "The destination property '{0}' on '{1}' is targeted by {2} more than once in this mapping - only the last one encountered is used. Remove all but one, or make sure they agree.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedMappingSkipped = new(
        id: "AM018",
        title: "Nested or element mapping was itself skipped",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' maps via a nested/element mapping from '{3}' to '{4}', but that mapping was itself skipped (see its own diagnostic, e.g. AM006) and has no generated method - the generated code for '{1}' -> '{2}' will fail to compile. Fix whatever skipped '{3}' -> '{4}', or add a [MapIgnore] to '{0}' here.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapDefaultHasNoEffect = new(
        id: "AM019",
        title: "[MapDefault] has no effect here",
        messageFormat: "The [MapDefault] for property '{0}' on '{1}' -> '{2}' has no effect: {3}. Remove it, or see MapDefaultAttribute's documentation for what it supports.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MaxDepthHasNoEffect = new(
        id: "AM020",
        title: "[MaxDepth] has no effect here",
        messageFormat: "The MaxDepth on '{0}' -> '{1}' has no effect: {2}. Remove it, or see MapToAttribute.MaxDepth's documentation for what it guards against.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapPropertySourceNotFound = new(
        id: "AM021",
        title: "[MapProperty] source doesn't exist",
        messageFormat: "The [MapProperty] on '{1}' for destination property '{0}' names '{2}' as the source, but {3}. '{0}' was left at its default value - check for a typo, or update the [MapProperty] if the source was renamed.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EnumToStringExcludedFromProjection = new(
        id: "AM022",
        title: "Property excluded from SQL projection due to an enum-to-string conversion",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' converts a [Flags] enum, or one whose members share a value, to string. A projection can't reproduce .ToString() for it, so it was left out of the SQL projection (it will be left at its default value there). The imperative mapper still emits it via .ToString().",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CollectionShapeExcludedFromProjection = new(
        id: "AM023",
        title: "Property excluded from SQL projection due to an unsupported collection shape",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' materializes into '{3}', which isn't confirmed translatable by SQL query providers, and was left out of the SQL projection (it will be left at its default value there). The imperative mapper still handles it.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor GenerateReverseWithMapIncludeUnsupported = new(
        id: "AM024",
        title: "GenerateReverse is not supported on a [MapInclude] mapping",
        messageFormat: "'{0}' -> '{1}' combines GenerateReverse with [MapInclude], which isn't supported - reversing a polymorphic type-switch has no runtime-type signal to switch back on without a discriminator property. The forward mapping is still generated; declare a separate reverse [MapTo]/[MapFrom] manually if one is needed, or remove GenerateReverse.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIncludeNotDerived = new(
        id: "AM025",
        title: "[MapInclude] type isn't derived from the base mapping's source/destination",
        messageFormat: "The [MapInclude] naming '{0}' / '{1}' requires them to derive from '{2}' / '{3}' respectively - this include was skipped",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIncludeMissingOwnMapping = new(
        id: "AM026",
        title: "[MapInclude] derived pair has no mapping of its own",
        messageFormat: "The [MapInclude] naming '{0}' -> '{1}' was skipped because that pair has no [MapTo]/[MapFrom] declaration of its own - declare one, or remove this [MapInclude]",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TwoArgMapperOmittedPolymorphic = new(
        id: "AM027",
        title: "Two-argument mapper omitted for a polymorphic [MapInclude] mapping",
        messageFormat: "The two-argument '{2}(source, destination)' overload (and the IMapper .Map(source, destination) overload) were omitted for '{0}' -> '{1}' because it's a polymorphic [MapInclude] mapping and one of its derived mappings (or the base mapping itself) has no two-argument overload to delegate to - its destination has init-only properties or is built through a constructor. Use '{2}(source)' or Map<TDestination>(source) instead.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor PolymorphicProjectionUnsupported = new(
        id: "AM028",
        title: "SQL projection not generated for a polymorphic [MapInclude] mapping",
        messageFormat: "A SQL projection for '{0}' -> '{1}' was not generated because one of its [MapInclude] derived mappings (or the base mapping itself) can't be projected. The imperative mapping method is still available; use it after materializing results from the database.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateMapInclude = new(
        id: "AM029",
        title: "Duplicate [MapInclude] for the same derived source type",
        messageFormat: "'{0}' -> '{1}' has more than one [MapInclude] naming '{2}' as the derived source - only the last one encountered is used. Two switch arms for the same derived type would fail to compile (CS8510, unreachable pattern); remove all but one, or make sure they agree.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapUsingInlineNotEligible = new(
        id: "AM030",
        title: "[MapUsing] InlineInProjection couldn't inline the converter's body",
        messageFormat: "The [MapUsing] on '{1}' for destination property '{0}' sets InlineInProjection = true, but {2} - falling back to a method call in the projection instead (translatability then depends on the query provider recognizing that call, same as a [MapUsing] without InlineInProjection)",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapCollectionKeyNotApplicable = new(
        id: "AM031",
        title: "[MapCollectionKey] can't be applied",
        messageFormat: "The [MapCollectionKey] for destination property '{0}' on '{1}' -> '{2}' can't be applied: {3}. Fix the declaration, or remove the [MapCollectionKey] to have the two-argument overload replace the collection instead.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NestedUpdateInPlaceNotApplicable = new(
        id: "AM032",
        title: "Nested property replaced instead of updated in place",
        messageFormat: "'{1}' -> '{2}' sets UpdateNestedInPlace, but nested property '{0}' is replaced rather than updated in place: {3}",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ContextNotSupplied = new(
        id: "AM033",
        title: "A called mapping needs a context this mapping can't supply",
        messageFormat: "{4} on '{0}' -> '{1}' uses the mapping '{2}' -> '{3}', which takes a '{5}' context, but {6}. Give '{0}' -> '{1}' a compatible Context, or remove the Context from '{2}' -> '{3}'.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ContextConverterExcludedFromProjection = new(
        id: "AM034",
        title: "Property excluded from SQL projection because its converter takes the mapping context",
        messageFormat: "Property '{0}' was left out of the SQL projection for '{1}' -> '{2}' because its [MapUsing] converter takes the mapping context, which a projection has no value for",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapConditionProjectionNotEligible = new(
        id: "AM037",
        title: "[MapCondition] IncludeInProjection couldn't be applied",
        messageFormat: "The [MapCondition] for destination property '{0}' on '{1}' sets IncludeInProjection = true, but its method '{2}' can't be projected: {3}. The property is left out of the SQL projection instead (AM005).",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MethodNotAccessibleFromGeneratedCode = new(
        id: "AM038",
        title: "Converter or condition method isn't accessible from generated code",
        messageFormat: "'{0}', used for destination property '{1}' on '{2}' -> '{3}', can't be called from the generated mapping code because it or a type containing it is private or protected. Make it internal or public. The property was skipped.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIgnorePropertyNotFound = new(
        id: "AM039",
        title: "[MapIgnoreProperty] names a property that doesn't exist",
        messageFormat: "The [MapIgnoreProperty] for '{0}' on '{1}' -> '{2}' has no effect: '{2}' has no settable property with that name",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ReferencedMappingExcludedFromProjection = new(
        id: "AM040",
        title: "Property excluded from SQL projection because its referenced mapping has no projection",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' uses a mapping from a referenced project ('{3}') that has no SQL projection of its own, so it's left out of this SQL projection too. The imperative mapper still maps it.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidMethodName = new(
        id: "AM041",
        title: "MethodName isn't a valid C# identifier",
        messageFormat: "The {0} '{1}' for '{2}' -> '{3}' isn't a valid C# identifier, so the default name '{4}' is used instead",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MethodNameConflict = new(
        id: "AM042",
        title: "Two mappings from the same source generate the same method name",
        messageFormat: "'{0}' -> '{1}' and '{0}' -> '{2}' would both generate '{3}()' on '{0}', which C# can't tell apart. Set MethodName (or ReverseMethodName for a GenerateReverse mapping) on one of them. '{0}' -> '{1}' was skipped.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ReverseMethodNameWithoutReverse = new(
        id: "AM043",
        title: "ReverseMethodName has no effect without GenerateReverse",
        messageFormat: "The ReverseMethodName '{0}' for '{1}' -> '{2}' has no effect because GenerateReverse isn't set",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DefaultOverridesSkipNull = new(
        id: "AM036",
        title: "[MapDefault] takes precedence over SkipNullSourceValues",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' has a [MapDefault], so a null source value is replaced by the default instead of being skipped by SkipNullSourceValues",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIncludeDerivedMappingSkipped = new(
        id: "AM044",
        title: "[MapInclude] derived mapping wasn't generated",
        messageFormat: "The [MapInclude] naming '{0}' -> '{1}' on '{2}' -> '{3}' was skipped because the '{0}' -> '{1}' mapping itself wasn't generated (see the diagnostic reported for it), so a '{0}' would not map to a '{1}'",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
    public static readonly DiagnosticDescriptor StrictProjectionPropertyExcluded = new(
        id: "AM045",
        title: "Property left out of a strict SQL projection",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' is left out of the SQL projection{3}: {4}. StrictProjection makes this an error. Fix the cause, or set StrictProjection = false on the mapping to accept it.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor StrictProjectionNotGenerated = new(
        id: "AM046",
        title: "SQL projection not generated for a strict mapping",
        messageFormat: "No SQL projection was generated for '{0}' -> '{1}'{2}: {3}. StrictProjection makes this an error. Fix the cause, or set StrictProjection = false on the mapping to accept it.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor RequiredPropertyNotProjectable = new(
        id: "AM047",
        title: "SQL projection not generated because a required property can't be projected",
        messageFormat: "No SQL projection was generated for '{0}' -> '{1}': {2}. A projection without it wouldn't compile (CS9035). The in-memory mapping still sets it. Give the property a value a projection can express (e.g. [MapUsing] with ProjectUsing, or a converter without the context), or remove 'required'.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CalledMappingHasNoProjection = new(
        id: "AM048",
        title: "Property excluded from SQL projection because its mapping has no projection",
        messageFormat: "Property '{0}' on '{1}' -> '{2}' is left out of the SQL projection because its mapping '{3}' -> '{4}' has no SQL projection (see its AM047 or AM050). The imperative mapper still maps it.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapFactoryIgnored = new(
        id: "AM049",
        title: "[MapFactory] method can't be used",
        messageFormat: "The [MapFactory] for '{0}' -> '{1}' was ignored: {2}. The mapping falls back to the destination's constructor.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ProjectionNotGenerated = new(
        id: "AM050",
        title: "SQL projection not generated",
        messageFormat: "No SQL projection was generated for '{0}' -> '{1}': {2}. The in-memory mapping is unaffected.",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MapIncludeWhenInvalid = new(
        id: "AM051",
        title: "[MapIncludeWhen] can't be used",
        messageFormat: "The [MapIncludeWhen] naming '{0}' on '{1}' -> '{2}' was skipped: {3}",
        category: "AnvilMap",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
