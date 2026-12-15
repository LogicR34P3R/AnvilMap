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
/// Items are matched in one of three ways: by a single key property on each side, by several key
/// properties compared together (a composite key), or by a method named in <see cref="MatchUsing"/>
/// for anything that isn't plain equality. Prefer keys: they're looked up in a dictionary, while
/// <see cref="MatchUsing"/> compares every source item against every remaining destination item.
///
/// The element pair needs its own mapping with a two-argument overload, and the destination
/// collection's declared type must support <c>Add</c> and <c>Remove</c> (e.g. <c>List&lt;T&gt;</c>,
/// <c>ICollection&lt;T&gt;</c>, <c>HashSet&lt;T&gt;</c>; not arrays or <c>ImmutableArray&lt;T&gt;</c>).
/// A <see langword="null"/> source collection leaves the destination collection untouched, unless
/// <see cref="OnNullSource"/> says to treat it as empty; a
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
        : this(destinationType, destinationProperty, new[] { sourceElementKey }, new[] { destinationElementKey })
    {
    }

    /// <summary>
    /// Declares that <paramref name="destinationProperty"/> on <paramref name="destinationType"/>
    /// is updated by a composite key: an item matches when every property in
    /// <paramref name="sourceElementKeys"/> equals the property at the same position in
    /// <paramref name="destinationElementKeys"/>. Both arrays must have the same length.
    /// </summary>
    public MapCollectionKeyAttribute(
        Type destinationType,
        string destinationProperty,
        string[] sourceElementKeys,
        string[] destinationElementKeys)
    {
        DestinationType = destinationType;
        DestinationProperty = destinationProperty;
        SourceElementKeys = sourceElementKeys;
        DestinationElementKeys = destinationElementKeys;
    }

    /// <summary>
    /// Declares that <paramref name="destinationProperty"/> on <paramref name="destinationType"/>
    /// is updated by matching items with the method named in <see cref="MatchUsing"/>, which must
    /// then be set.
    /// </summary>
    public MapCollectionKeyAttribute(Type destinationType, string destinationProperty)
        : this(destinationType, destinationProperty, new string[0], new string[0])
    {
    }

    /// <summary>The mapping this key applies to.</summary>
    public Type DestinationType { get; }

    /// <summary>The collection property on <see cref="DestinationType"/> that is updated by key.</summary>
    public string DestinationProperty { get; }

    /// <summary>The key properties on the source collection's element type. Empty with <see cref="MatchUsing"/>.</summary>
    public string[] SourceElementKeys { get; }

    /// <summary>The key properties on the destination collection's element type. Empty with <see cref="MatchUsing"/>.</summary>
    public string[] DestinationElementKeys { get; }

    /// <summary>
    /// The name of a <c>static bool</c> method that decides whether a source item and an existing
    /// destination item are the same item, for matches that aren't plain key equality (e.g.
    /// case-insensitive codes, overlapping date ranges, or one key or another). Signature:
    /// <c>bool Method(TSourceElement source, TDestinationElement existing)</c>, optionally with
    /// the mapping's context as a third parameter. Declared on the same type as the attribute.
    /// Each source item takes the first remaining destination item the method accepts, and each
    /// destination item is matched at most once. Can't be combined with key properties.
    /// </summary>
    public string? MatchUsing { get; set; }

    /// <summary>
    /// What happens to an existing destination item with no matching source item.
    /// <see cref="UnmatchedItemBehavior.Remove"/> by default.
    /// </summary>
    public UnmatchedItemBehavior OnUnmatched { get; set; }

    /// <summary>
    /// What happens when the source collection is <see langword="null"/>.
    /// <see cref="NullSourceBehavior.LeaveUnchanged"/> by default.
    /// </summary>
    public NullSourceBehavior OnNullSource { get; set; }

    /// <summary>
    /// What happens when several existing destination items have the same key.
    /// <see cref="DuplicateKeyBehavior.Throw"/> by default. Has no effect with
    /// <see cref="MatchUsing"/>, which always matches in collection order.
    /// </summary>
    public DuplicateKeyBehavior DuplicateKeys { get; set; }

    /// <summary>
    /// The name of a <see cref="MatchPool{TKey, TItem}"/> property or field on the mapping's
    /// context, keyed by the destination key, that existing items are taken from instead of from
    /// this collection alone. A source item that isn't new (see <see cref="IsNew"/>) updates the
    /// item taken from the pool, wherever it was before, and an unknown key throws
    /// <see cref="InvalidOperationException"/>. Needs a single key property and a <c>Context</c>,
    /// and implies <see cref="Rebuild"/>; <see cref="OnUnmatched"/> doesn't apply.
    /// </summary>
    public string? Pool { get; set; }

    /// <summary>
    /// With <see cref="Pool"/>: the name of a <c>static bool</c> method taking the source element
    /// (optionally with the context) that returns <see langword="true"/> for an item to create
    /// rather than look up. Without it, an item whose key is the key type's default (e.g. 0) is new.
    /// </summary>
    public string? IsNew { get; set; }

    /// <summary>
    /// Clear the destination collection and re-add the items in source order, instead of keeping
    /// matched items where they are and appending new ones. Unmatched items kept by
    /// <see cref="UnmatchedItemBehavior.Keep"/> go after them.
    /// </summary>
    public bool Rebuild { get; set; }

    /// <summary>
    /// A property on the destination element that is set to the object owning the collection.
    /// Implies <see cref="Rebuild"/>.
    /// </summary>
    public string? ParentProperty { get; set; }

    /// <summary>
    /// An <see cref="int"/> property on the destination element that is set to the item's
    /// 0-based position. Implies <see cref="Rebuild"/>.
    /// </summary>
    public string? OrderProperty { get; set; }
}
