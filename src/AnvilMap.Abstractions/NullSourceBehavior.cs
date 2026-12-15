namespace AnvilMap;

/// <summary>
/// What a keyed collection update (<see cref="MapCollectionKeyAttribute"/>) does when the source
/// collection is <see langword="null"/>.
/// </summary>
public enum NullSourceBehavior
{
    /// <summary>Leave the destination collection untouched.</summary>
    LeaveUnchanged,

    /// <summary>
    /// Update as if the source collection were empty: every existing item is unmatched, so it's
    /// removed one by one, or kept with <see cref="UnmatchedItemBehavior.Keep"/>. The destination
    /// collection object itself is kept.
    /// </summary>
    TreatAsEmpty
}
