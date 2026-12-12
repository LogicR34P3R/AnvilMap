namespace AnvilMap.Generator;

internal sealed record ExplicitCollectionKeyMapping(
    string DestinationProperty,
    string SourceElementKey,
    string DestinationElementKey,
    bool RemoveUnmatched);
