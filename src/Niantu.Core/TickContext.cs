namespace Niantu.Core;

/// <summary>One sound cue queued by a system during a tick (transient side-effect command).</summary>
public readonly record struct AudioCue(string Cue, float Volume);

/// <summary>
/// One music command queued by a system: start/restart a track (with volume
/// and looping) or stop the music. Transient like sound cues -- the playhead
/// is host state, never snapshot or hash state.
/// </summary>
public readonly record struct MusicCommand(string Track, float Volume, bool Loop, bool Stop);

/// <summary>
/// One haptic command queued by a system: a rumble pulse on one player slot's
/// gamepad (or every pad) with low/high motor strengths, or a stop. Transient
/// like sound cues -- never in the snapshot or state hash.
/// </summary>
public readonly record struct RumbleCommand(int Player, float Low, float High, int Milliseconds, bool Stop);

public sealed class TickContext
{
    private SimRng _rng;
    private readonly List<AudioCue> _cues = new();
    private readonly List<MusicCommand> _music = new();
    private readonly List<RumbleCommand> _rumbles = new();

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

    /// <summary>
    /// Queues a gamepad rumble pulse on every connected pad: low/high motor
    /// strengths 0..1 for the given milliseconds. Transient like cues: never
    /// in the snapshot or state hash, and replaying queues the same commands.
    /// </summary>
    public void Rumble(float low, float high, int durationMs) => Rumble(-1, low, high, durationMs);

    /// <summary>
    /// Queues a gamepad rumble pulse (low/high motor strengths 0..1, duration
    /// in milliseconds) on one player slot, or every connected pad when
    /// <paramref name="player"/> is -1. Transient like cues.
    /// </summary>
    public void Rumble(int player, float low, float high, int durationMs)
    {
        if (low is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(low), "motor strength must be in [0, 1]");
        if (high is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(high), "motor strength must be in [0, 1]");
        if (durationMs < 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), "duration must be >= 0");
        if (player < -1 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(
                nameof(player), $"player slot must be -1 (every pad) or in 0..{InputState.MaxPlayers - 1}");
        _rumbles.Add(new RumbleCommand(player, low, high, durationMs, Stop: false));
    }

    /// <summary>Queues a rumble stop on one player slot (-1 = every pad).</summary>
    public void StopRumble(int player = -1)
    {
        if (player < -1 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(
                nameof(player), $"player slot must be -1 (every pad) or in 0..{InputState.MaxPlayers - 1}");
        _rumbles.Add(new RumbleCommand(player, 0f, 0f, 0, Stop: true));
    }

    /// <summary>Rumble commands queued during this tick, in call order.</summary>
    public IReadOnlyList<RumbleCommand> Rumbles => _rumbles;
}
