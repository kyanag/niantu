namespace Niantu.Core;

/// <summary>One sound cue queued by a system during a tick (transient side-effect command).</summary>
public readonly record struct AudioCue(string Cue, float Volume);

/// <summary>
/// One music command queued by a system: start/restart a track (with volume
/// and looping) or stop the music. Transient like sound cues -- the playhead
/// is host state, never snapshot or hash state.
/// </summary>
public readonly record struct MusicCommand(string Track, float Volume, bool Loop, bool Stop);

public sealed class TickContext
{
    private SimRng _rng;
    private readonly List<AudioCue> _cues = new();
    private readonly List<MusicCommand> _music = new();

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

    /// <summary>
    /// Queues a music start/restart for the host after this tick. Transient
    /// like cues: never in the snapshot or state hash. Later commands in the
    /// same tick win.
    /// </summary>
    public void PlayMusic(string track, float volume = 1f, bool loop = true)
    {
        if (string.IsNullOrWhiteSpace(track))
            throw new ArgumentException("music track is required", nameof(track));
        _music.Add(new MusicCommand(track, volume, loop, Stop: false));
    }

    /// <summary>Queues a music stop for the host after this tick.</summary>
    public void StopMusic() => _music.Add(new MusicCommand(string.Empty, 0f, false, Stop: true));

    /// <summary>Music commands queued during this tick, in call order.</summary>
    public IReadOnlyList<MusicCommand> Music => _music;
}
