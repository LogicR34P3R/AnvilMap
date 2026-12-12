namespace AnvilMap;

/// <summary>
/// Makes the two-argument <c>To{Dest}(source, destination)</c> overload update a collection
/// property in place, matching items by key, instead of replacing the whole collection.
/// Matched destination items are mapped onto with the element mapping's own two-argument
/// overload (keeping their identity, e.g. EF Core tracked entities), unmatched source items are
/// mapped and added, and destination items with no matching source item are removed or kept
/// according to <see cref="OnUnmatched"/>.
/// </summary>
/// <remarks>
/// The element pair needs its own mapping with a two-argument overload, and the destination
/// collection's declared type must support <c>Add</c> and <c>Remove</c> (e.g. <c>List&lt;T&gt;</c>,
/// <c>ICollection&lt;T&gt;</c>, <c>HashSet&lt;T&gt;</c>; not arrays or <c>ImmutableArray&lt;T&gt;</c>).
/// A <see langword="null"/> source collection leaves the destination collection untouched; a
/// <see langword="null"/> destination collection is replaced with a newly mapped one. Has no
/// effect on SQL projections, which always construct new instances.
///
/// Can also be placed on a destination type decorated with <see cref="MapFromAttribute"/>
/// instead of on the source - in that case, pass the source type as <c>destinationType</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
public sealed class MapCollectionKeyAttribute : Attribute
{
    /// <summary>
    /// Declares that <paramref name="destinationProperty"/> on <paramref name="destinationType"/>
    /// is updated by key: a source element's <paramref name="sourceElementKey"/> is matched against
    /// an existing destination element's <paramref name="destinationElementKey"/>.
    /// </summary>
    public MapCollectionKeyAttribute(
        Type destinationType,
        string destinationProperty,
        string sourceElementKey,
        string destinationElementKey)
    {
        DestinationType = destinationType;
        DestinationProperty = destinationProperty;
        SourceElementKey = sourceElementKey;
        DestinationElementKey = destinationElementKey;
    }

    /// <summary>The mapping this key applies to.</summary>
    public Type DestinationType { get; }

    /// <summary>The collection property on <see cref="DestinationType"/> that is updated by key.</summary>
    public string DestinationProperty { get; }

    /// <summary>The key property on the source collection's element type.</summary>
    public string SourceElementKey { get; }

    /// <summary>The key property on the destination collection's element type.</summary>
    public string DestinationElementKey { get; }

    /// <summary>
    /// What happens to an existing destination item with no matching source item.
    /// <see cref="UnmatchedItemBehavior.Remove"/> by default.
    /// </summary>
    public UnmatchedItemBehavior OnUnmatched { get; set; }
}
