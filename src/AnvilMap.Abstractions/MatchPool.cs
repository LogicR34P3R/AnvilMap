namespace AnvilMap;

/// <summary>
/// Existing items indexed by key, shared by every keyed collection update in one mapping call that
/// names it in <see cref="MapCollectionKeyAttribute.Pool"/>. Lets an item that moved to another
/// collection (e.g. a node moved to another branch of a tree) be found and updated in place,
/// instead of being removed from one collection and recreated in the other.
/// </summary>
/// <remarks>
/// Fill it with every existing item of the destination graph before the update, and pass it in
/// the mapping context. Each item is taken at most once; items with the same key are taken in the
/// order they were added. Items still in <see cref="Remaining"/> afterwards weren't in the source.
/// </remarks>
public sealed class MatchPool<TKey, TItem>
    where TKey : notnull
{
    private readonly Dictionary<TKey, Queue<TItem>> _items;
    private int _count;

    /// <summary>Creates an empty pool that compares keys with the default equality comparer.</summary>
    public MatchPool()
        : this(null)
    {
    }

    /// <summary>Creates an empty pool that compares keys with <paramref name="comparer"/>.</summary>
    public MatchPool(IEqualityComparer<TKey>? comparer)
    {
        _items = new Dictionary<TKey, Queue<TItem>>(comparer ?? EqualityComparer<TKey>.Default);
    }

    /// <summary>The number of items not taken yet.</summary>
    public int Count => _count;

    /// <summary>The items not taken yet, in the order they were added per key.</summary>
    public IReadOnlyCollection<TItem> Remaining => _items.Values.SelectMany(queue => queue).ToList();

    /// <summary>Adds an existing item under <paramref name="key"/>.</summary>
    public void Add(TKey key, TItem item)
    {
        if (!_items.TryGetValue(key, out var queue))
        {
            queue = new Queue<TItem>();
            _items.Add(key, queue);
        }

        queue.Enqueue(item);
        _count++;
    }

    /// <summary>Adds every item in <paramref name="items"/> under the key <paramref name="keySelector"/> returns.</summary>
    public void AddRange(IEnumerable<TItem> items, Func<TItem, TKey> keySelector)
    {
        foreach (var item in items)
        {
            Add(keySelector(item), item);
        }
    }

    /// <summary>
    /// Takes the first remaining item with <paramref name="key"/>. Returns <see langword="false"/>
    /// when there is none left.
    /// </summary>
    public bool TryTake(TKey key, out TItem item)
    {
        if (_items.TryGetValue(key, out var queue) && queue.Count > 0)
        {
            item = queue.Dequeue();
            _count--;
            return true;
        }

        item = default!;
        return false;
    }
}
