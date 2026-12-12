namespace AnvilMap;

/// <summary>
/// What a keyed collection update (<see cref="MapCollectionKeyAttribute"/>) does with an existing
/// destination item whose key has no matching source item.
/// </summary>
public enum UnmatchedItemBehavior
{
    /// <summary>Remove the item from the destination collection.</summary>
    Remove,

    /// <summary>Leave the item in the destination collection untouched.</summary>
    Keep
}
