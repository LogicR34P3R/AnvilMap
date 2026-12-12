namespace AnvilMap.Generator;

// KeyNullable: the destination key type can hold null, which Dictionary<TKey,_> rejects as a key.
internal sealed record CollectionKeyModel(
    string SourceElementKey,
    string DestinationElementKey,
    TypeModel KeyType,
    bool KeyNullable,
    bool RemoveUnmatched);
