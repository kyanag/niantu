namespace Niantu.Core;

/// <summary>One sound cue queued by a system during a tick (transient side-effect command).</summary>
public readonly record struct AudioCue(string Cue, float Volume);

public sealed class TickContext
{
    private SimRng _rng;
    private readonly List<AudioCue> _cues = new();

    public TickContext(int tick, InputState input, EventTrace events, SimRng rng)
    {
        Tick = tick;
        Input = input;
        Events = events;
        _rng = rng;
    }

    public int Tick { get; }
    public InputState Input { get; }
    public EventTrace Events { get; }

    /// <summary>A copy of the current PRNG state, for the runner/snapshot code.</summary>
    public SimRng Rng => _rng;

    public int RngInt(int minInclusive, int maxExclusive) =>
        _rng.NextInt(minInclusive, maxExclusive);

    public float RngFloat() => _rng.NextSingle();

    public long Emit(
        string type,
        string source,
        IReadOnlyDictionary<string, string>? data = null,
        long? causedBy = null) =>
        Events.Emit(Tick, type, source, data, causedBy);

    /// <summary>
    /// Queues a sound cue for the host to play after this tick. Cues are
    /// transient commands like draw lists: they never enter the snapshot or
    /// the state hash, and replaying the same run queues the same cues.
    /// </summary>
    public void PlayCue(string cue, float volume = 1f)
    {
        if (string.IsNullOrWhiteSpace(cue))
            throw new ArgumentException("cue name is required", nameof(cue));
        _cues.Add(new AudioCue(cue, volume));
    }

    /// <summary>Cues queued during this tick, in call order.</summary>
    public IReadOnlyList<AudioCue> Cues => _cues;
}
