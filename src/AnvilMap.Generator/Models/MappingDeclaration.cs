using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

// What MappingDiscovery reads off the user's attributes for one [MapTo] - unresolved,
// unvalidated. MappingResolver turns this into a MappingModel; nothing here is checked
// against the destination type yet.
internal sealed record MappingDeclaration(
    TypeModel Source,
    TypeModel Destination,
    INamedTypeSymbol SourceSymbol,
    INamedTypeSymbol DestinationSymbol,
    // The type that physically carries [MapTo]/[MapFrom] (and any companion attributes) for
    // this declaration - SourceSymbol for a [MapTo]-declared mapping, DestinationSymbol for a
    // [MapFrom]-declared one. [MapCondition]/[MapUsing] methods are looked up here, not
    // necessarily on SourceSymbol, so that a [MapFrom]-declared mapping's methods can live on
    // the destination (e.g. a DTO that's allowed to know about the entity) instead of forcing
    // the entity to know about the DTO.
    INamedTypeSymbol MethodHostSymbol,
    bool GenerateReverse,
    IReadOnlyList<ExplicitPropertyMapping> ExplicitProperties,
    IReadOnlyList<ExplicitConditionMapping> ExplicitConditions,
    IReadOnlyList<ExplicitConverterMapping> ExplicitConverters,
    IReadOnlyList<ExplicitDefaultMapping> ExplicitDefaults,
    int MaxDepth = 0,
    IReadOnlyList<ExplicitIncludeMapping>? ExplicitIncludes = null,
    IReadOnlyList<ExplicitCollectionKeyMapping>? ExplicitCollectionKeys = null,
    bool UpdateNestedInPlace = false,
    TypeModel? Context = null,
    ITypeSymbol? ContextSymbol = null,
    bool SkipNullSourceValues = false,
    IReadOnlyList<string>? ExplicitIgnores = null,
    string? CustomMethodName = null,
    string? CustomReverseMethodName = null,
    bool ReplaceOnTypeMismatch = false,
    bool? StrictProjection = null,
    Location? AttributeLocation = null,
    ExplicitFactoryMapping? ExplicitFactory = null)
{
    public string MethodName => CustomMethodName ?? "To" + Destination.SimpleName;

    // Hand-written Equals/GetHashCode, deliberately excluding SourceSymbol/DestinationSymbol/ContextSymbol/
    // MethodHostSymbol: Roslyn symbols aren't safely comparable across incremental-generator
    // runs (see TypeModel.cs's own comment - that's exactly why Source/Destination exist as a
    // TypeModel pair alongside the raw symbols here), so leaving them in the synthesized
    // record equality meant two structurally-identical declarations from two separate
    // Discover() runs almost never compared equal, defeating the incremental pipeline's own
    // per-node caching upstream of Collect() in MappingSourceGenerator.cs. The four
    // Explicit*Mapping fields are array-backed IReadOnlyList<T>s (arrays don't override
    // Equals), so those need SequenceEqual instead of the synthesized reference comparison too.
    public bool Equals(MappingDeclaration? other) =>
        other is not null
        && Source == other.Source
        && Destination == other.Destination
        && GenerateReverse == other.GenerateReverse
        && MaxDepth == other.MaxDepth
        && UpdateNestedInPlace == other.UpdateNestedInPlace
        && Context == other.Context
        && SkipNullSourceValues == other.SkipNullSourceValues
        && CustomMethodName == other.CustomMethodName
        && CustomReverseMethodName == other.CustomReverseMethodName
        && ReplaceOnTypeMismatch == other.ReplaceOnTypeMismatch
        && StrictProjection == other.StrictProjection
        && Equals(AttributeLocation, other.AttributeLocation)
        && Equals(ExplicitFactory, other.ExplicitFactory)
        && ExplicitProperties.SequenceEqual(other.ExplicitProperties)
        && ExplicitConditions.SequenceEqual(other.ExplicitConditions)
        && ExplicitConverters.SequenceEqual(other.ExplicitConverters)
        && ExplicitDefaults.SequenceEqual(other.ExplicitDefaults)
        && (ExplicitIncludes ?? Array.Empty<ExplicitIncludeMapping>())
            .SequenceEqual(other.ExplicitIncludes ?? Array.Empty<ExplicitIncludeMapping>())
        && (ExplicitCollectionKeys ?? Array.Empty<ExplicitCollectionKeyMapping>())
            .SequenceEqual(other.ExplicitCollectionKeys ?? Array.Empty<ExplicitCollectionKeyMapping>())
        && (ExplicitIgnores ?? Array.Empty<string>()).SequenceEqual(other.ExplicitIgnores ?? Array.Empty<string>());

    public override int GetHashCode() =>
        HashCombine.Combine(
            Source,
            Destination,
            GenerateReverse,
            MaxDepth,
            UpdateNestedInPlace,
            Context,
            SkipNullSourceValues,
            HashCombine.CombineSequence(ExplicitProperties),
            HashCombine.CombineSequence(ExplicitConditions),
            HashCombine.CombineSequence(ExplicitConverters),
            HashCombine.CombineSequence(ExplicitDefaults),
            HashCombine.CombineSequence(ExplicitIncludes),
            HashCombine.CombineSequence(ExplicitCollectionKeys),
            HashCombine.CombineSequence(ExplicitIgnores),
            CustomMethodName,
            CustomReverseMethodName,
            ReplaceOnTypeMismatch,
            StrictProjection,
            AttributeLocation,
            ExplicitFactory);

    // Declares each field's reversal behavior next to the record itself, so a future field
    // addition has to be a visible, greppable decision here rather than a silent gap in
    // MappingGraph's reverse-construction call site. Conditions/converters/defaults/includes
    // reset to empty - all are tied to the original source type, so a reverse mapping needs its
    // own [MapCondition]/[MapUsing]/[MapDefault]/[MapInclude]. Collection keys reset too: the
    // reverse destination property is whatever the original source collection matched by name
    // or [MapProperty], which isn't known until resolution. [MapIgnoreProperty] names reset too: they
    // name the original destination's properties. MaxDepth, UpdateNestedInPlace, Context and
    // SkipNullSourceValues carry over unchanged.
    // MethodHostSymbol is left unchanged (still the original declaring type) - inert either
    // way since the explicit collections below are wiped, but it's the closest thing to "where
    // a reverse-direction attribute would be declared" if one existed.
    public MappingDeclaration ToReverse() => this with
    {
        Source = Destination,
        Destination = Source,
        SourceSymbol = DestinationSymbol,
        DestinationSymbol = SourceSymbol,
        GenerateReverse = false,
        ExplicitProperties = ExplicitProperties
            .Select(x => new ExplicitPropertyMapping(x.DestinationProperty, x.SourceProperty))
            .ToArray(),
        ExplicitConditions = Array.Empty<ExplicitConditionMapping>(),
        ExplicitConverters = Array.Empty<ExplicitConverterMapping>(),
        ExplicitDefaults = Array.Empty<ExplicitDefaultMapping>(),
        ExplicitIncludes = Array.Empty<ExplicitIncludeMapping>(),
        ExplicitCollectionKeys = Array.Empty<ExplicitCollectionKeyMapping>(),
        ExplicitIgnores = Array.Empty<string>(),
        CustomMethodName = CustomReverseMethodName,
        CustomReverseMethodName = null,
        ExplicitFactory = null,
    };
}
