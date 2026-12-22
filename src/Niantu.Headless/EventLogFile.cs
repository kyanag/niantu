using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Niantu.Core;

namespace Niantu.Headless;

/// <summary>
/// A persisted event log: game, tick range, aggregate counts and every event in
/// emission order. The hash is FNV-1a 64 (same recipe as the snapshot hash)
/// over the canonical compact JSON of <see cref="Events"/>, so two runs that
/// emit the same events carry the same 16-hex hash and a log can be frozen as a
/// behavior baseline. Events stay diagnostics: they are not part of the
/// simulation snapshot or its hash.
/// Format is additive: version 1 is the first shape.
/// </summary>
public sealed class EventLogFile
{
    public int Version { get; set; } = 1;
    public string Game { get; set; } = string.Empty;
    public int FinalTick { get; set; }
    public int EventCount { get; set; }
    /// <summary>Events discarded by the capacity ring before export.</summary>
    public long DroppedCount { get; set; }
    /// <summary>16-hex FNV-1a over the canonical JSON of <see cref="Events"/>.</summary>
    public string Hash { get; set; } = string.Empty;
    public Dictionary<string, int> ByType { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> BySource { get; set; } = new(StringComparer.Ordinal);
    public List<SimEvent> Events { get; set; } = new();

    /// <summary>Builds the file from a live trace, sorting aggregate keys for canonical output.</summary>
    public static EventLogFile FromTrace(string game, int finalTick, EventTrace trace)
    {
        var byType = new Dictionary<string, int>(StringComparer.Ordinal);
        var bySource = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var simEvent in trace.Events)
        {
            byType[simEvent.Type] = byType.TryGetValue(simEvent.Type, out var typeCount) ? typeCount + 1 : 1;
            bySource[simEvent.Source] = bySource.TryGetValue(simEvent.Source, out var sourceCount) ? sourceCount + 1 : 1;
        }

        return new EventLogFile
        {
            Game = game,
            FinalTick = finalTick,
            EventCount = trace.Events.Count,
            DroppedCount = trace.DroppedCount,
            Hash = ComputeHash(trace.Events),
            ByType = SortedCopy(byType),
            BySource = SortedCopy(bySource),
            Events = trace.Events.ToList()
        };
    }

    private static Dictionary<string, int> SortedCopy(Dictionary<string, int> counts)
    {
        var copy = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            copy[pair.Key] = pair.Value;
        return copy;
    }

    public string ToJson() => JsonSerializer.Serialize(this, NiantuJsonContext.Indented.EventLogFile);

    public static EventLogFile FromJson(string json, string source = "<memory>")
    {
        var log = JsonSerializer.Deserialize(json, NiantuJsonContext.Indented.EventLogFile)
            ?? throw new InvalidDataException($"{source}: events JSON is empty");

        if (log.Version != 1)
            throw new InvalidDataException($"{source}: events.version must be 1 (got {log.Version})");
        if (string.IsNullOrWhiteSpace(log.Game))
            throw new InvalidDataException($"{source}: events.game is required");
        if (log.FinalTick < 0)
            throw new InvalidDataException($"{source}: events.finalTick must be >= 0");
        if (log.EventCount != log.Events.Count)
            throw new InvalidDataException(
                $"{source}: events.eventCount says {log.EventCount} but the file holds {log.Events.Count}");
        if (log.Hash.Length != 16 || !log.Hash.All(Uri.IsHexDigit))
            throw new InvalidDataException($"{source}: events.hash must be 16 hex characters");

        return log;
    }

    /// <summary>FNV-1a 64 over the canonical compact JSON of the events array.</summary>
    public static string ComputeHash(IReadOnlyList<SimEvent> events)
    {
        var info = (JsonTypeInfo<SimEvent[]>)NiantuJsonContext.Compact.GetTypeInfo(typeof(SimEvent[]))!;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(events.ToArray(), info));
        var hash = 14695981039346656037UL;
        foreach (var value in bytes)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Compares a live run's events against this baseline; returns the first
    /// divergence or null when the logs are identical.
    /// </summary>
    public static EventLogDivergence? Compare(IReadOnlyList<SimEvent> actual, EventLogFile baseline)
    {
        var expected = baseline.Events;
        var shared = Math.Min(actual.Count, expected.Count);
        for (var i = 0; i < shared; i++)
        {
            if (!Matches(expected[i], actual[i]))
                return new EventLogDivergence { Index = i, Expected = expected[i], Actual = actual[i], Reason = "event" };
        }

        if (actual.Count != expected.Count)
        {
            return new EventLogDivergence
            {
                Index = shared,
                Expected = expected.Count > shared ? expected[shared] : null,
                Actual = actual.Count > shared ? actual[shared] : null,
                Reason = "count"
            };
        }

        return null;
    }

    private static bool Matches(SimEvent expected, SimEvent actual) =>
        expected.Tick == actual.Tick &&
        string.Equals(expected.Type, actual.Type, StringComparison.Ordinal) &&
        string.Equals(expected.Source, actual.Source, StringComparison.Ordinal) &&
        expected.CausedBy == actual.CausedBy &&
        expected.Data.Count == actual.Data.Count &&
        expected.Data.All(pair => actual.Data.TryGetValue(pair.Key, out var value) && value == pair.Value);
}

/// <summary>Where two event logs first differ.</summary>
public sealed class EventLogDivergence
{
    /// <summary>0-based event index of the first difference (or of the length mismatch).</summary>
    public int Index { get; init; }
    public SimEvent? Expected { get; init; }
    public SimEvent? Actual { get; init; }
    /// <summary>"event" (content differs) or "count" (different lengths).</summary>
    public string Reason { get; init; } = "event";
}
