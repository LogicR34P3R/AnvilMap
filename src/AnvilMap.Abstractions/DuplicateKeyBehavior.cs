namespace AnvilMap;

/// <summary>
/// What a keyed collection update (<see cref="MapCollectionKeyAttribute"/>) does when several
/// existing destination items have the same key.
/// </summary>
public enum DuplicateKeyBehavior
{
    /// <summary>Throw an <see cref="System.InvalidOperationException"/>.</summary>
    Throw,

    /// <summary>
    /// Match in collection order: each source item takes the first remaining destination item
    /// with its key, and each destination item is matched at most once. Duplicate source keys
    /// are allowed too; a source item with no remaining match is added.
    /// </summary>
    MatchInOrder
}
