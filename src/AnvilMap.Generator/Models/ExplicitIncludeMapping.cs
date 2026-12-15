using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator;

internal sealed record ExplicitIncludeMapping(
    TypeModel DerivedSourceType,
    TypeModel DerivedDestinationType,
    INamedTypeSymbol DerivedSourceSymbol,
    INamedTypeSymbol DerivedDestinationSymbol,
    bool InheritConfiguration = false,
    string? Predicate = null,
    bool InlineInProjection = false)
{
    public bool Equals(ExplicitIncludeMapping? other) =>
        other is not null
        && DerivedSourceType == other.DerivedSourceType
        && DerivedDestinationType == other.DerivedDestinationType
        && InheritConfiguration == other.InheritConfiguration
        && Predicate == other.Predicate
        && InlineInProjection == other.InlineInProjection;

    public override int GetHashCode() => HashCombine.Combine(DerivedSourceType, DerivedDestinationType, InheritConfiguration, Predicate, InlineInProjection);
}
