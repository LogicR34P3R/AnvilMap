using System.Collections.Generic;
using System.Linq;

namespace AnvilMap.Generator;

internal sealed record ExplicitCollectionKeyMapping(
    string DestinationProperty,
    IReadOnlyList<string> SourceElementKeys,
    IReadOnlyList<string> DestinationElementKeys,
    bool RemoveUnmatched,
    string? MatchUsing = null,
    bool TreatNullSourceAsEmpty = false,
    bool MatchDuplicatesInOrder = false,
    string? Pool = null,
    string? IsNew = null,
    bool Rebuild = false,
    string? ParentProperty = null,
    string? OrderProperty = null)
{
    public bool WantsRebuild => Rebuild || Pool is not null || ParentProperty is not null || OrderProperty is not null;

    public bool Equals(ExplicitCollectionKeyMapping? other) =>
        other is not null
        && DestinationProperty == other.DestinationProperty
        && RemoveUnmatched == other.RemoveUnmatched
        && MatchUsing == other.MatchUsing
        && TreatNullSourceAsEmpty == other.TreatNullSourceAsEmpty
        && MatchDuplicatesInOrder == other.MatchDuplicatesInOrder
        && Pool == other.Pool
        && IsNew == other.IsNew
        && Rebuild == other.Rebuild
        && ParentProperty == other.ParentProperty
        && OrderProperty == other.OrderProperty
        && SourceElementKeys.SequenceEqual(other.SourceElementKeys)
        && DestinationElementKeys.SequenceEqual(other.DestinationElementKeys);

    public override int GetHashCode() =>
        HashCombine.Combine(
            DestinationProperty,
            RemoveUnmatched,
            MatchUsing,
            TreatNullSourceAsEmpty,
            MatchDuplicatesInOrder,
            Pool,
            IsNew,
            Rebuild,
            ParentProperty,
            OrderProperty,
            HashCombine.CombineSequence(SourceElementKeys),
            HashCombine.CombineSequence(DestinationElementKeys));
}
