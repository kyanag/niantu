using System.Text.Json;
using Niantu.Core;

namespace Niantu.Headless;

public sealed class RunOptions
{
    /// <summary>Absolute tick to stop at, inclusive.</summary>
    public int UntilTick { get; set; } = 120;
    public WatchExpression? StopWhen { get; set; }

    /// <summary>Event breakpoint: stop after the first tick emitting an event of this type.</summary>
    public string? StopOnEventType { get; set; }

    /// <summary>Optional source filter for <see cref="StopOnEventType"/>.</summary>
    public string? StopOnEventSource { get; set; }

    /// <summary>Capture a checkpoint snapshot every N ticks (0 = none).</summary>
    public int CheckpointEvery { get; set; }
}

public sealed class RunResult
{
    public required int StartTick { get; init; }
    public required int FinalTick { get; init; }
    /// <summary>"completed", "watch" or "event".</summary>
    public required string StopReason { get; init; }
    public string? StopDetail { get; init; }
    public required WorldSnapshot FinalSnapshot { get; init; }
    public required string FinalHash { get; init; }
    /// <summary>Inputs that can affect the simulation up to FinalTick.</summary>
    public required InputScript EffectiveInputs { get; init; }
    /// <summary>Mid-run checkpoint snapshots captured during the run.</summary>
    public List<ReplayCheckpoint> Checkpoints { get; init; } = new();
}

/// <summary>
/// Owns the tick counter, seed-derived RNG and held input. Everything that can
/// affect future simulation is either in World, Rng, Tick, or InputState, and
/// all of those are part of the snapshot contract.
/// </summary>
public sealed class HeadlessSession
{
    private readonly InputScript _script;
    private readonly InputState _inputState = new();
    private readonly List<AudioCue> _pendingCues = new();
    private readonly List<MusicCommand> _pendingMusic = new();
    private readonly List<RumbleCommand> _pendingRumbles = new();

    private const int MaxPendingCues = 4096;

    public HeadlessSession(
        World world,
        Schedule schedule,
        InputScript? script = null,
        int startTick = 0,
        ulong seed = 0)
        : this(world, schedule, script, startTick, new SimRng(seed), null)
    {
    }

    private HeadlessSession(
        World world,
        Schedule schedule,
        InputScript? script,
        int startTick,
        SimRng rng,
        IEnumerable<string>? heldActions,
        int pointerX = 0,
        int pointerY = 0,
        bool pointerDown = false,
        IReadOnlyDictionary<string, byte>? analogs = null,
        IReadOnlyList<TouchSample>? touches = null,
        IReadOnlyList<PlayerInputSnapshot>? players = null)
    {
        if (startTick < 0) throw new ArgumentOutOfRangeException(nameof(startTick));
        World = world;
        Schedule = schedule;
        _script = script ?? new InputScript();
        Tick = startTick;
        Rng = rng;
        if (players is { Count: > 0 })
        {
            // Snapshot v2/v3: held actions, analogs and strengths rebuild per
            // slot. The merged analog view is restored last (its last-writer
            // values are not attributable to a slot).
            foreach (var player in players)
            {
                _inputState.Restore(player.P, player.Held);
                foreach (var pair in player.Analogs) _inputState.SetAnalog(player.P, pair.Key, pair.Value);
                foreach (var pair in player.Strengths) _inputState.SetStrength(player.P, pair.Key, pair.Value);
            }
            if (analogs is not null)
            {
                foreach (var pair in analogs) _inputState.RestoreAnalog(pair.Key, pair.Value);
            }
        }
        else
        {
            // Snapshot v1: one merged input stream, restored exactly as before.
            if (heldActions is not null) _inputState.Restore(heldActions);
            if (analogs is not null)
            {
                foreach (var pair in analogs) _inputState.SetAnalog(pair.Key, pair.Value);
            }
        }
        _inputState.SetPointer(pointerX, pointerY, pointerDown);
        if (touches is not null)
        {
            foreach (var touch in touches) _inputState.SetTouch(touch.Id, touch.X, touch.Y, touch.Pressure);
        }
    }

    public World World { get; }
    public Schedule Schedule { get; }
    public EventTrace Events { get; } = new();
    public int Tick { get; private set; }
    public SimRng Rng { get; private set; }

    public static HeadlessSession FromSnapshot(
        World world,
        Schedule schedule,
        WorldSnapshot snapshot,
        InputScript? script = null)
    {
        world.ImportState(snapshot);
        return new HeadlessSession(
            world,
            schedule,
            script,
            snapshot.Tick,
            new SimRng(snapshot.RngState),
            snapshot.HeldActions,
            snapshot.PointerX,
            snapshot.PointerY,
            snapshot.PointerDown,
            snapshot.Analogs,
            snapshot.Touches,
            snapshot.Players);
    }

    public void Step()
    {
        var nextTick = Tick + 1;
        _script.Apply(_inputState, nextTick);

        var context = new TickContext(nextTick, _inputState, Events, Rng);
        Schedule.Tick(World, context);

        foreach (var cue in context.Cues)
        {
            // Bounded like the event log: hosts should drain every frame.
            if (_pendingCues.Count >= MaxPendingCues) _pendingCues.RemoveAt(0);
            _pendingCues.Add(cue);
        }
        foreach (var command in context.Music)
        {
            if (_pendingMusic.Count >= MaxPendingCues) _pendingMusic.RemoveAt(0);
            _pendingMusic.Add(command);
        }
        foreach (var rumble in context.Rumbles)
        {
            if (_pendingRumbles.Count >= MaxPendingCues) _pendingRumbles.RemoveAt(0);
            _pendingRumbles.Add(rumble);
        }

        Rng = new SimRng(context.Rng.State);
        Tick = nextTick;
    }

    /// <summary>
    /// Sound cues queued since the last drain. Hosts forward these to
    /// <c>IAudio</c>; they are transient commands and never enter snapshots.
    /// </summary>
    public IReadOnlyList<AudioCue> DrainCues()
    {
        var cues = _pendingCues.ToArray();
        _pendingCues.Clear();
        return cues;
    }

    /// <summary>
    /// Music commands queued since the last drain (start/stop, in call
    /// order). Transient like cues: the playhead is host state.
    /// </summary>
    public IReadOnlyList<MusicCommand> DrainMusic()
    {
        var commands = _pendingMusic.ToArray();
        _pendingMusic.Clear();
        return commands;
    }

    /// <summary>
    /// Rumble commands queued since the last drain. Hosts forward these to
    /// <c>IHaptics</c>; transient like cues, never in snapshots.
    /// </summary>
    public IReadOnlyList<RumbleCommand> DrainRumbles()
    {
        var rumbles = _pendingRumbles.ToArray();
        _pendingRumbles.Clear();
        return rumbles;
    }

    public RunResult Run(RunOptions options)
    {
        if (options.UntilTick < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "UntilTick must be >= 0");

        var startTick = Tick;
        var stopReason = "completed";
        string? stopDetail = null;
        var checkpoints = new List<ReplayCheckpoint>();

        while (Tick < options.UntilTick)
        {
            var eventsBefore = Events.Events.Count;
            Step();

            if (options.CheckpointEvery > 0 && Tick % options.CheckpointEvery == 0)
            {
                var checkpointSnapshot = ExportSnapshot();
                checkpoints.Add(new ReplayCheckpoint
                {
                    Tick = Tick,
                    Hash = SnapshotSerializer.HashHex(checkpointSnapshot),
                    Snapshot = SnapshotSerializer.ToJson(checkpointSnapshot)
                });
            }

            if (options.StopWhen is not null && options.StopWhen.Evaluate(World))
            {
                stopReason = "watch";
                stopDetail = options.StopWhen.Text;
                break;
            }

            if (options.StopOnEventType is not null)
            {
                for (var i = eventsBefore; i < Events.Events.Count; i++)
                {
                    var simEvent = Events.Events[i];
                    if (!string.Equals(simEvent.Type, options.StopOnEventType, StringComparison.Ordinal)) continue;
                    if (options.StopOnEventSource is not null &&
                        !string.Equals(simEvent.Source, options.StopOnEventSource, StringComparison.Ordinal)) continue;

                    stopReason = "event";
                    stopDetail = options.StopOnEventSource is null
                        ? simEvent.Type
                        : $"{simEvent.Type}@{simEvent.Source}";
                    break;
                }

                if (stopReason == "event") break;
            }
        }

        var snapshot = ExportSnapshot();
        return new RunResult
        {
            StartTick = startTick,
            FinalTick = Tick,
            StopReason = stopReason,
            StopDetail = stopDetail,
            FinalSnapshot = snapshot,
            FinalHash = SnapshotSerializer.HashHex(snapshot),
            EffectiveInputs = _script.UpToTick(Tick),
            Checkpoints = checkpoints
        };
    }

    public WorldSnapshot ExportSnapshot()
    {
        var snapshot = World.ExportState(Tick, Rng.State);
        snapshot.HeldActions = _inputState.HeldActions.ToList();
        snapshot.PointerX = _inputState.PointerX;
        snapshot.PointerY = _inputState.PointerY;
        snapshot.PointerDown = _inputState.PointerDown;
        foreach (var channel in _inputState.AnalogChannels)
            snapshot.Analogs[channel] = _inputState.GetAnalog(channel);
        snapshot.Touches = _inputState.Touches.ToList();

        // Per-player input state (snapshot v2 / v3) only when a gamepad slot
        // beyond the shared one holds state or a press strength is non-default.
        // Every slot with state is written explicitly -- including slot 0, so
        // held actions shared by several slots rebuild exactly -- and
        // single-player snapshots keep their v1 bytes untouched. Strengths
        // mark the snapshot Version 3.
        var slots = _inputState.Players;
        var hasStrength = slots.Any(player => _inputState.StrengthsOf(player).Count > 0);
        if (slots.Any(player => player != 0) || hasStrength)
        {
            snapshot.Version = hasStrength ? 3 : 2;
            foreach (var player in slots)
            {
                var entry = new PlayerInputSnapshot { P = player };
                entry.Held.AddRange(_inputState.HeldActionsOf(player));
                foreach (var channel in _inputState.AnalogChannelsOf(player))
                    entry.Analogs[channel] = _inputState.GetAnalog(player, channel);
                foreach (var pair in _inputState.StrengthsOf(player))
                    entry.Strengths[pair.Key] = pair.Value;
                snapshot.Players.Add(entry);
            }
        }
        return snapshot;
    }
}

/// <summary>A bug reproduction file: seed + inputs + expected final hash.</summary>
/// <summary>One mid-run checkpoint: a frozen state at an absolute tick.</summary>
public sealed class ReplayCheckpoint
{
    public int Tick { get; set; }
    /// <summary>16-hex FNV-1a hash of the canonical snapshot below.</summary>
    public string Hash { get; set; } = string.Empty;
    /// <summary>Canonical snapshot JSON at <see cref="Tick"/>.</summary>
    public string Snapshot { get; set; } = string.Empty;
}

/// <summary>
/// A recorded run: game, start state (seed for tick 0, or a canonical
/// snapshot for mid-run starts), every input stream at absolute ticks and the
/// expected final hash. Mid-run checkpoints let replay verify the state as it
/// passes, not just at the end, and let tools resume from a frozen state.
/// Format is additive: files written before pointer/analog inputs and
/// checkpoints keep parsing and replaying unchanged.
/// </summary>
public sealed class ReplayFile
{
    public string Game { get; set; } = string.Empty;
    public ulong Seed { get; set; }
    public int StartTick { get; set; }
    /// <summary>Canonical snapshot JSON at <see cref="StartTick"/>; required when StartTick &gt; 0.</summary>
    public string? StartSnapshot { get; set; }
    public int FinalTick { get; set; }
    public string? StoppedBy { get; set; }
    public string FinalHash { get; set; } = string.Empty;
    /// <summary>Explicit system list (null = the game's default schedule).</summary>
    public List<string>? Systems { get; set; }
    public List<InputEvent> Inputs { get; set; } = new();
    public List<InputPointerEvent> PointerInputs { get; set; } = new();
    public List<InputAnalogEvent> AnalogInputs { get; set; } = new();
    public List<InputTouchEvent> TouchInputs { get; set; } = new();
    public List<InputStrengthEvent> StrengthInputs { get; set; } = new();
    public List<InputRelativeEvent> RelativeInputs { get; set; } = new();
    public List<InputTextEvent> TextInputs { get; set; } = new();
    public List<ReplayCheckpoint> Checkpoints { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, NiantuJsonContext.Indented.ReplayFile);

    public static ReplayFile FromJson(string json, string source = "<memory>")
    {
        var replay = JsonSerializer.Deserialize(json, NiantuJsonContext.Indented.ReplayFile)
            ?? throw new InvalidDataException($"{source}: replay JSON is empty");

        if (string.IsNullOrWhiteSpace(replay.Game))
            throw new InvalidDataException($"{source}: replay.game is required");
        if (replay.StartTick < 0)
            throw new InvalidDataException($"{source}: replay.startTick must be >= 0");
        if (replay.StartTick == 0 && replay.StartSnapshot is not null)
            throw new InvalidDataException($"{source}: replay.startSnapshot is only allowed when startTick > 0 (tick 0 replays carry a seed)");
        if (replay.StartTick > 0)
        {
            if (string.IsNullOrWhiteSpace(replay.StartSnapshot))
                throw new InvalidDataException($"{source}: replay.startSnapshot is required when startTick is {replay.StartTick}");
            try
            {
                var startSnapshot = SnapshotSerializer.FromJson(replay.StartSnapshot!);
                if (startSnapshot.Tick != replay.StartTick)
                    throw new InvalidDataException(
                        $"{source}: replay.startSnapshot is at tick {startSnapshot.Tick}, expected {replay.StartTick}");
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new InvalidDataException($"{source}: replay.startSnapshot cannot be parsed: {exception.Message}");
            }
        }
        if (replay.FinalTick < replay.StartTick)
            throw new InvalidDataException($"{source}: replay.finalTick must be >= startTick");
        if (string.IsNullOrWhiteSpace(replay.FinalHash))
            throw new InvalidDataException($"{source}: replay.finalHash is required");

        var script = new InputScript
        {
            Events = replay.Inputs,
            PointerEvents = replay.PointerInputs,
            AnalogEvents = replay.AnalogInputs,
            TouchEvents = replay.TouchInputs,
            StrengthEvents = replay.StrengthInputs,
            RelativeEvents = replay.RelativeInputs,
            TextEvents = replay.TextInputs
        };
        script.Validate($"{source}: replay.inputs");

        var previousTick = replay.StartTick;
        for (var i = 0; i < replay.Checkpoints.Count; i++)
        {
            var checkpoint = replay.Checkpoints[i];
            if (checkpoint is null)
                throw new InvalidDataException($"{source}: replay.checkpoints[{i}] is null");
            if (checkpoint.Tick <= previousTick || checkpoint.Tick > replay.FinalTick)
                throw new InvalidDataException(
                    $"{source}: replay.checkpoints[{i}].tick must be > {previousTick} and <= {replay.FinalTick} (got {checkpoint.Tick})");
            if (checkpoint.Hash.Length != 16 || !checkpoint.Hash.All(Uri.IsHexDigit))
                throw new InvalidDataException($"{source}: replay.checkpoints[{i}].hash must be 16 hex characters");
            if (string.IsNullOrWhiteSpace(checkpoint.Snapshot))
                throw new InvalidDataException($"{source}: replay.checkpoints[{i}].snapshot is required");
            previousTick = checkpoint.Tick;
        }

        return replay;
    }

    public InputScript ToInputScript() => new()
    {
        Events = Inputs,
        PointerEvents = PointerInputs,
        AnalogEvents = AnalogInputs,
        TouchEvents = TouchInputs,
        StrengthEvents = StrengthInputs,
        RelativeEvents = RelativeInputs,
        TextEvents = TextInputs
    };
}
