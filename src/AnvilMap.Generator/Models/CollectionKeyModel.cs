using System.Collections.Generic;

namespace AnvilMap.Generator;

internal sealed record CollectionKeyModel(
    IReadOnlyList<CollectionKeyPart> Parts,
    bool RemoveUnmatched,
    string? MatchMethodName = null,
    TypeModel? MatchMethodHost = null,
    bool MatchAcceptsContext = false,
    bool TreatNullSourceAsEmpty = false,
    bool MatchDuplicatesInOrder = false,
    CollectionRebuildModel? Rebuild = null);

internal sealed record CollectionRebuildModel(
    string? PoolMember,
    string? IsNewMethodName,
    TypeModel? IsNewMethodHost,
    bool IsNewAcceptsContext,
    string? ParentProperty,
    string? OrderProperty,
    string EmptyCollection);

// KeyNullable: the destination key type can hold null, which Dictionary<TKey,_> rejects as a key.
internal sealed record CollectionKeyPart(
    string SourceElementKey,
    string DestinationElementKey,
    TypeModel KeyType,
    bool KeyNullable);
