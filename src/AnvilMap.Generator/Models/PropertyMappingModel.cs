using System.Collections.Generic;

namespace AnvilMap.Generator;

// One resolved destination property. A flat record covering every Kind, so several fields
// are only meaningful for specific Kind values (Element*/DestinationCollectionShape for
// Enumerable, ConverterMethodName for Converted). MappingResolver only sets what applies;
// every `Kind` switch in MappingEmitter.*.cs depends on that holding. DefaultValueLiteral is
// only ever set for Direct/Converted - MappingResolver already checked the value's type can
// hold null, so MappingEmitter just splices it into a `?? literal` suffix unconditionally.
internal sealed record PropertyMappingModel(
    string SourcePropertyName,
    string DestinationPropertyName,
    PropertyMappingKind Kind,
    TypeModel SourceType,
    TypeModel DestinationType,
    TypeModel? ElementSourceType = null,
    TypeModel? ElementDestinationType = null,
    bool SourceIsNullable = false,
    string? ConditionMethodName = null,
    bool ConditionAcceptsDestination = false,
    bool DestinationIsInitOnly = false,
    bool DestinationIsRequired = false,
    CollectionShape DestinationCollectionShape = CollectionShape.List,
    string? ConverterMethodName = null,
    string? DefaultValueLiteral = null,
    // Converter body text with its parameter replaced by a placeholder; null falls back to a
    // plain method call. Set only when InlineInProjection was eligible.
    string? InlinedConverterProjectionTemplate = null,
    // The type ConditionMethodName/ConverterMethodName is actually declared on - the source
    // type for a [MapTo]-declared mapping, but possibly the destination type for a
    // [MapFrom]-declared one. Set whenever either method name is set; MappingEmitter qualifies
    // the generated call with this instead of assuming the mapping's source type.
    TypeModel? MethodHostType = null,
    // Set only for Kind == EnumConversion - which built-in conversion to emit.
    EnumConversionKind? EnumConversion = null,
    // Set only for Kind == Enumerable - None unless the source property's own declared type is
    // exactly List<T> or an array, whose Count/Length is cheap without enumerating.
    SourceCountAccessor SourceCountAccessor = SourceCountAccessor.None,
    // Set only for Kind == Enumerable with a validated [MapCollectionKey].
    CollectionKeyModel? CollectionKey = null,
    // Set only for Kind == Nested, when the mapping opted into UpdateNestedInPlace.
    bool UpdateNestedInPlace = false,
    // The nested/element mapping this property calls takes the context, so it's passed on.
    bool PassContext = false,
    bool ConverterAcceptsContext = false,
    bool ConditionAcceptsContext = false,
    // Source paths (the property itself, or each nullable segment of a flattened path) that are
    // null-checked before assigning, so a null leaves the destination unchanged.
    IReadOnlyList<string>? SkipNullSourcePaths = null,
    bool SkipNullConvertedValue = false,
    // Set only for Kind == Converted with [MapUsing(ProjectUsing = ...)] - called by the projection instead.
    string? ProjectionConverterMethodName = null,
    // Set only with [MapCondition(IncludeInProjection = true)] and an inlinable one-arg condition.
    string? InlinedConditionProjectionTemplate = null,
    // Set only for Kind == Nested/Enumerable when the called mapping was generated in a referenced project.
    ReferencedMapping? ReferencedMapping = null,
    string? CalledMethodName = null,
    // The nested/element two-arg overload can return a new instance (OnTypeMismatch = Replace).
    bool UpdateInPlaceMayReplace = false,
    // Flattened-path prefixes that are nullable references, null-checked before reading the path.
    IReadOnlyList<string>? NullGuardedSourcePaths = null,
    string? EnumToStringProjection = null,
    bool DestinationIsConstructorOnly = false)
{
    public string NestedMethodName => CalledMethodName ?? "To" + DestinationType.SimpleName;

    public string ElementMethodName => CalledMethodName ?? "To" + ElementDestinationType!.SimpleName;
}
