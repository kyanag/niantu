namespace Niantu.Content;

/// <summary>One table row: its id plus the game-owned value read from it.</summary>
public readonly record struct ContentEntry<T>(string Id, T Value);

/// <summary>
/// A loaded content table: game-owned rows in file order plus id lookup.
/// Content is environment, not state -- tables never enter snapshots or
/// hashes (like fonts, textures and audio); game state references rows by
/// string id. A table is read-only after loading; changing content means
/// reloading (a new run).
/// </summary>
public sealed class ContentTable<T>
{
    private readonly ContentEntry<T>[] _entries;
    private readonly Dictionary<string, T> _byId;

    internal ContentTable(string source, List<ContentEntry<T>> entries)
    {
        Source = source;
        _entries = entries.ToArray();
        _byId = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var entry in _entries) _byId.Add(entry.Id, entry.Value);
    }

    /// <summary>The file (or label) this table was loaded from; error context.</summary>
    public string Source { get; }

    /// <summary>Rows as id/value entries in file order (definition order).</summary>
    public IReadOnlyList<ContentEntry<T>> Entries => _entries;

    public int Count => _entries.Length;

    /// <summary>Row by id; a missing id throws (it means broken references).</summary>
    public T Get(string id) =>
        _byId.TryGetValue(id, out var value)
            ? value
            : throw new KeyNotFoundException($"{Source}: no row with id '{id}'");

    /// <summary>Row by id, or false when the table has no such row.</summary>
    public bool TryGet(string id, out T value)
    {
        if (_byId.TryGetValue(id, out var found))
        {
            value = found!;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>Whether the table has a row with this id.</summary>
    public bool Contains(string id) => _byId.ContainsKey(id);
}
