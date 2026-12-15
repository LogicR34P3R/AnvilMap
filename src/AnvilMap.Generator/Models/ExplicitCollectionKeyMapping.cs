using System.Collections.Generic;
using System.Linq;

namespace AnvilMap.Generator;

internal sealed record ExplicitCollectionKeyMapping(
    string DestinationProperty,
    IReadOnlyList<string> SourceElementKeys,
    IReadOnlyList<string> DestinationElementKeys,
    bool RemoveUnmatched,
    string? MatchUsing = null,
    bool TreatNullSourceAsEmpty = false)
{
    public bool Equals(ExplicitCollectionKeyMapping? other) =>
        other is not null
        && DestinationProperty == other.DestinationProperty
        && RemoveUnmatched == other.RemoveUnmatched
        && MatchUsing == other.MatchUsing
        && TreatNullSourceAsEmpty == other.TreatNullSourceAsEmpty
        && SourceElementKeys.SequenceEqual(other.SourceElementKeys)
        && DestinationElementKeys.SequenceEqual(other.DestinationElementKeys);

    public override int GetHashCode() =>
        HashCombine.Combine(
            DestinationProperty,
            RemoveUnmatched,
            MatchUsing,
            TreatNullSourceAsEmpty,
            HashCombine.CombineSequence(SourceElementKeys),
            HashCombine.CombineSequence(DestinationElementKeys));
}
