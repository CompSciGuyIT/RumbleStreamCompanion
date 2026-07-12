namespace RumbleStreamCompanion.Services.Dedup;

/// <summary>
/// A fixed-capacity sliding window of composite keys used for event deduplication.
/// When the window reaches capacity, the oldest entries (by insertion order) are evicted.
/// Default capacity is 100 (2x the Rumble API's 50-item cap).
/// </summary>
/// <remarks>
/// This type is not thread-safe. It is designed to be called from the single-threaded
/// polling loop within <see cref="EventDiffService"/>.
/// </remarks>
public sealed class SeenKeysWindow
{
    private readonly int _capacity;
    private readonly LinkedList<string> _insertionOrder;
    private readonly HashSet<string> _keys;

    /// <summary>
    /// Creates a new <see cref="SeenKeysWindow"/> with the specified capacity.
    /// </summary>
    /// <param name="capacity">
    /// Maximum number of keys to retain. When reached, the oldest keys are evicted.
    /// Defaults to 100.
    /// </param>
    public SeenKeysWindow(int capacity = 100)
    {
        _capacity = capacity;
        _insertionOrder = new LinkedList<string>();
        _keys = new HashSet<string>(capacity, StringComparer.Ordinal);
    }

    /// <summary>The number of keys currently stored.</summary>
    public int Count => _keys.Count;

    /// <summary>
    /// Attempts to add a key. Returns <see langword="true"/> if the key was new
    /// (not a duplicate), or <see langword="false"/> if it was already seen.
    /// </summary>
    public bool TryAdd(string key)
    {
        if (_keys.Contains(key))
            return false;

        // Evict oldest if at capacity.
        while (_keys.Count >= _capacity)
        {
            var oldest = _insertionOrder.First!.Value;
            _insertionOrder.RemoveFirst();
            _keys.Remove(oldest);
        }

        _keys.Add(key);
        _insertionOrder.AddLast(key);
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> if the key has been seen (is in the window).
    /// </summary>
    public bool Contains(string key)
    {
        return _keys.Contains(key);
    }

    /// <summary>
    /// Removes all keys from the window.
    /// </summary>
    public void Clear()
    {
        _keys.Clear();
        _insertionOrder.Clear();
    }
}
