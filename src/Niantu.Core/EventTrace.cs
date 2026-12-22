namespace Niantu.Core;

public sealed class SimEvent
{
    public long Id { get; init; }
    public int Tick { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public long? CausedBy { get; init; }
    public Dictionary<string, string> Data { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Structured game events plus parent links. This is the causal trace behind
/// commands such as `why-died`: no text log parsing required.
/// </summary>
public sealed class EventTrace
{
    private readonly List<SimEvent> _events = new();
    private long _nextId = 1;
    private long _dropped;

    public IReadOnlyList<SimEvent> Events => _events;
    public int Capacity { get; set; } = 100_000;

    /// <summary>Events discarded by the capacity ring since the last Clear.</summary>
    public long DroppedCount => _dropped;

    public long Emit(
        int tick,
        string type,
        string source,
        IReadOnlyDictionary<string, string>? data = null,
        long? causedBy = null)
    {
        var simEvent = new SimEvent
        {
            Id = _nextId++,
            Tick = tick,
            Type = type,
            Source = source,
            CausedBy = causedBy,
            Data = data is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(data, StringComparer.Ordinal)
        };

        _events.Add(simEvent);
        if (_events.Count > Capacity)
        {
            var removed = _events.Count - Capacity;
            _events.RemoveRange(0, removed);
            _dropped += removed;
        }

        return simEvent.Id;
    }

    public SimEvent? Find(long id) => _events.FirstOrDefault(e => e.Id == id);

    /// <summary>Root cause first, then each effect, ending at the requested event.</summary>
    public IReadOnlyList<SimEvent> Chain(long id)
    {
        var chain = new List<SimEvent>();
        var current = Find(id);
        var guard = 0;
        while (current is not null && guard++ < 1_000)
        {
            chain.Add(current);
            current = current.CausedBy is { } parent ? Find(parent) : null;
        }
        chain.Reverse();
        return chain;
    }

    public void Clear()
    {
        _events.Clear();
        _nextId = 1;
        _dropped = 0;
    }
}
