using System.Text;
using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Debug;

/// <summary>An application error with a stable code (the protocol maps it to a JSON-RPC error).</summary>
public sealed class DebugException : Exception
{
    public DebugException(string code, string message, int rpcCode = -32000) : base(message)
    {
        Code = code;
        RpcCode = rpcCode;
    }

    public string Code { get; }
    public int RpcCode { get; }
}

/// <summary>
/// One long-lived simulation session exposed through the debug protocol.
/// Everything runs at tick boundaries using the fixed watch expression
/// language; this object holds no hidden state beyond the session itself.
/// </summary>
public sealed class DebugSession
{
    private readonly List<WatchExpression> _watches = new();
    private readonly IGame _game;

    private World _world = null!;
    private HeadlessSession _session = null!;
    private InputScript _inputs = new();

    public DebugSession(IGame? game = null) => _game = game ?? GameCatalog.Default;

    /// <summary>Host texture assets for frame extraction (null = flat colours only).</summary>
    public TextureStore? Textures { get; set; }

    /// <summary>Host atlas fonts for frame extraction (null = the 8x8 text path only).</summary>
    public FontStore? Fonts { get; set; }

    /// <summary>Id of the bound game (sessions are game-bound).</summary>
    public string GameId => _game.Id;

    public string Game => _game.Id;
    public ulong Seed { get; private set; }
    public bool Started { get; private set; }
    public int Tick => Started ? _session.Tick : 0;

    /// <summary>Starts a fresh session. Any previous session state is discarded.</summary>
    public Dictionary<string, object?> Start(ulong seed, InputScript? inputs = null)
    {
        Seed = seed;
        _inputs = inputs ?? new InputScript();
        _world = _game.CreateWorld();
        _game.Populate(_world);
        _session = new HeadlessSession(_world, _game.CreateSchedule(), _inputs, startTick: 0, seed: seed);
        _watches.Clear();
        Started = true;
        return State();
    }

    /// <summary>Restores a session from a snapshot and continues from its tick.</summary>
    public Dictionary<string, object?> Restore(WorldSnapshot snapshot, InputScript? inputs = null)
    {
        _inputs = inputs ?? new InputScript();
        _world = _game.CreateWorld();
        _session = HeadlessSession.FromSnapshot(_world, _game.CreateSchedule(), snapshot, _inputs);
        Seed = 0;
        _watches.Clear();
        Started = true;
        return State();
    }

    /// <summary>Current session summary without stepping.</summary>
    public Dictionary<string, object?> State()
    {
        RequireStarted();
        var snapshot = _session.ExportSnapshot();
        return Summary(
            _session.Tick,
            SnapshotSerializer.HashHex(snapshot),
            ticksExecuted: 0,
            stopReason: null,
            stopDetail: null);
    }

    /// <summary>Advances a fixed number of ticks (default 1).</summary>
    public Dictionary<string, object?> Step(int ticks = 1)
    {
        RequireStarted();
        if (ticks < 0) throw new DebugException("invalid_params", "ticks must be >= 0", -32602);

        var startTick = _session.Tick;
        for (var i = 0; i < ticks; i++) _session.Step();

        return Summary(
            _session.Tick,
            SnapshotSerializer.HashHex(_session.ExportSnapshot()),
            ticksExecuted: _session.Tick - startTick,
            stopReason: "stepped",
            stopDetail: null);
    }

    /// <summary>
    /// Runs until the next tick boundary where a watch (registered or passed
    /// here) holds, or until <c>untilTick</c>. Watches are evaluated with the
    /// fixed <c>path op number</c> expression language after every tick.
    /// </summary>
    public Dictionary<string, object?> Continue(
        int? untilTick = null,
        string? stopWhen = null,
        string? stopOnEvent = null,
        string? stopOnEventSource = null)
    {
        RequireStarted();
        if (untilTick is null && stopWhen is null && stopOnEvent is null && _watches.Count == 0)
            throw new DebugException(
                "invalid_params",
                "continue needs untilTick, stopWhen, stopOnEvent or a registered watch",
                -32602);
        var stopWhenExpression = stopWhen is null ? null : ParseWatch(stopWhen);

        var startTick = _session.Tick;
        var stopReason = untilTick is null ? "no-watch" : "tick-limit";
        string? stopDetail = null;

        while (untilTick is null || _session.Tick < untilTick)
        {
            var eventsBefore = _session.Events.Events.Count;
            _session.Step();

            if (stopWhenExpression is not null && stopWhenExpression.Evaluate(_world))
            {
                stopReason = "watch";
                stopDetail = stopWhenExpression.Text;
                break;
            }

            foreach (var watch in _watches)
            {
                if (watch.Evaluate(_world))
                {
                    stopReason = "watch";
                    stopDetail = watch.Text;
                    break;
                }
            }

            if (stopReason == "watch") break;

            if (stopOnEvent is not null)
            {
                for (var i = eventsBefore; i < _session.Events.Events.Count; i++)
                {
                    var simEvent = _session.Events.Events[i];
                    if (!string.Equals(simEvent.Type, stopOnEvent, StringComparison.Ordinal)) continue;
                    if (stopOnEventSource is not null &&
                        !string.Equals(simEvent.Source, stopOnEventSource, StringComparison.Ordinal)) continue;

                    stopReason = "event";
                    stopDetail = stopOnEventSource is null
                        ? simEvent.Type
                        : $"{simEvent.Type}@{simEvent.Source}";
                    break;
                }

                if (stopReason == "event") break;
            }
        }

        return Summary(
            _session.Tick,
            SnapshotSerializer.HashHex(_session.ExportSnapshot()),
            ticksExecuted: _session.Tick - startTick,
            stopReason,
            stopDetail);
    }

    public Dictionary<string, object?> Query(string path)
    {
        RequireStarted();
        try
        {
            var value = _world.GetPathValue(path);
            return new Dictionary<string, object?>
            {
                ["path"] = path,
                ["value"] = value,
                ["type"] = value?.GetType().Name ?? "null"
            };
        }
        catch (GameQueryException exception)
        {
            throw new DebugException("query_failed", exception.Message);
        }
    }

    public Dictionary<string, object?> AddWatch(string expression)
    {
        RequireStarted();
        _watches.Add(ParseWatch(expression));
        return Watches();
    }

    public Dictionary<string, object?> RemoveWatch(string expression)
    {
        RequireStarted();
        var removed = _watches.RemoveAll(watch => watch.Text == expression);
        if (removed == 0)
            throw new DebugException("unknown_watch", $"no watch registered as '{expression}'");
        return Watches();
    }

    public Dictionary<string, object?> Watches()
    {
        RequireStarted();
        return new Dictionary<string, object?>
        {
            ["watches"] = _watches.Select(watch => (object?)watch.Text).ToList()
        };
    }

    /// <summary>
    /// Recent events (last matching first when capped). limit: null keeps the
    /// debug surface's bounded 50-row default; callers that need a true count
    /// (graders, budgets) must pass an explicit unbounded limit — a null here
    /// once silently capped eval's event counts at 50.
    /// </summary>
    public List<Dictionary<string, object?>> Events(int? limit = null, string? type = null, string? source = null)
    {
        RequireStarted();
        var filtered = _session.Events.Events
            .Where(e => type is null || e.Type == type)
            .Where(e => source is null || e.Source == source)
            .ToList();

        var take = limit ?? 50;
        if (take < 0) throw new DebugException("invalid_params", "limit must be >= 0", -32602);
        if (filtered.Count > take) filtered = filtered.Skip(filtered.Count - take).ToList();

        return filtered.Select(EventToDictionary).ToList();
    }

    /// <summary>Causal chain (root cause first) for one event.</summary>
    public List<Dictionary<string, object?>> Explain(int eventId)
    {
        RequireStarted();
        SimEvent? target = null;
        foreach (var simEvent in _session.Events.Events)
        {
            if (simEvent.Id == eventId) target = simEvent;
        }

        if (target is null)
            throw new DebugException("unknown_event", $"no event with id {eventId}");

        return _session.Events.Chain(target.Id).Select(EventToDictionary).ToList();
    }

    /// <summary>Causal chain (root cause first) for the latest death of a target.</summary>
    public List<Dictionary<string, object?>> WhyDied(string target = "player")
    {
        RequireStarted();
        var chain = CausalChain.WhyDied(_session.Events, target);
        if (chain is null)
            throw new DebugException("no_death", $"no 'died' event recorded for '{target}'");
        return chain.Select(EventToDictionary).ToList();
    }

    public Dictionary<string, object?> WhyNotVisible(string entityName)
    {
        RequireStarted();
        var frame = _game.ExtractFrame(_world, Textures, Fonts);
        var report = _game.DiagnoseVisibility(_world, frame, entityName);
        return new Dictionary<string, object?>
        {
            ["entity"] = report.EntityName,
            ["drawn"] = report.Drawn,
            ["code"] = report.Code,
            ["message"] = report.Message
        };
    }

    public Dictionary<string, object?> WhatAt(int x, int y)
    {
        RequireStarted();
        var frame = _game.ExtractFrame(_world, Textures, Fonts);
        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);
        var hit = renderer.HitAt(x, y);
        return new Dictionary<string, object?>
        {
            ["x"] = x,
            ["y"] = y,
            ["entityId"] = hit.EntityId,
            ["entityName"] = hit.EntityName,
            ["background"] = hit.EntityId == 0
        };
    }

    /// <summary>
    /// Renders the current frame with the reference renderer and reports its
    /// diagnostics: deterministic counts (draw calls, commands, text) plus the
    /// submit time (informational) and the 16-hex frame hash.
    /// </summary>
    public Dictionary<string, object?> FrameStats()
    {
        RequireStarted();
        var frame = _game.ExtractFrame(_world, Textures, Fonts);
        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);
        var stats = renderer.LastStats;
        return new Dictionary<string, object?>
        {
            ["tick"] = _session.Tick,
            ["commands"] = stats.Commands,
            ["texturedQuads"] = stats.TexturedQuads,
            ["textRuns"] = stats.TextRuns,
            ["glyphRects"] = stats.GlyphRects,
            ["drawCalls"] = stats.DrawCalls,
            ["submitMs"] = Math.Round(stats.SubmitMilliseconds, 3),
            ["gpuMs"] = Math.Round(stats.GpuMilliseconds, 3),
            ["frameHash"] = renderer.ComputeFrameHash()
        };
    }

    /// <summary>
    /// Frame comparison between two snapshots (either side defaults to the
    /// current session state): both render through the reference renderer and
    /// the report lists the changed pixel count, their bounding box and up to
    /// ten sample differences. Rendering uses this session's game. The
    /// comparison is presentation-level: it never touches simulation state.
    /// </summary>
    public Dictionary<string, object?> FrameDiff(WorldSnapshot? a, WorldSnapshot? b)
    {
        RequireStarted();
        var frameA = RenderSnapshot(a ?? _session.ExportSnapshot());
        var frameB = RenderSnapshot(b ?? _session.ExportSnapshot());

        var changed = 0;
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = -1;
        var maxY = -1;
        var samples = new List<object?>();
        for (var i = 0; i < frameA.Pixels.Length; i++)
        {
            if (frameA.Pixels[i] == frameB.Pixels[i]) continue;
            changed++;
            var x = i % frameA.Width;
            var y = i / frameA.Width;
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
            if (samples.Count < 10)
            {
                samples.Add(new Dictionary<string, object?>
                {
                    ["x"] = x,
                    ["y"] = y,
                    ["a"] = frameA.Pixels[i].ToString("x8"),
                    ["b"] = frameB.Pixels[i].ToString("x8")
                });
            }
        }

        return new Dictionary<string, object?>
        {
            ["game"] = _game.Id,
            ["width"] = frameA.Width,
            ["height"] = frameA.Height,
            ["frameHashA"] = FrameHash.Compute(frameA.Pixels),
            ["frameHashB"] = FrameHash.Compute(frameB.Pixels),
            ["changedPixels"] = changed,
            ["bounds"] = changed == 0
                ? null
                : new Dictionary<string, object?>
                {
                    ["x"] = minX,
                    ["y"] = minY,
                    ["width"] = maxX - minX + 1,
                    ["height"] = maxY - minY + 1
                },
            ["samples"] = samples
        };
    }

    private (int Width, int Height, uint[] Pixels) RenderSnapshot(WorldSnapshot snapshot)
    {
        var world = _game.CreateWorld();
        world.ImportState(snapshot);
        var frame = _game.ExtractFrame(world, Textures, Fonts);
        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);
        return (frame.Width, frame.Height, renderer.Pixels.ToArray());
    }

    /// <summary>
    /// Verifies many replay files at once (regression sweeps). Results are in
    /// input order; one bad file never hides the others.
    /// </summary>
    public static Dictionary<string, object?> VerifyReplayBatch(
        IReadOnlyList<KeyValuePair<string, ReplayFile>> replays)
    {
        var results = new List<object?>();
        var passed = 0;
        foreach (var pair in replays)
        {
            try
            {
                var verified = VerifyReplay(pair.Value);
                verified["file"] = pair.Key;
                if ((bool)verified["hashMatches"]!) passed++;
                results.Add(verified);
            }
            catch (Exception exception) when (
                exception is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                results.Add(new Dictionary<string, object?>
                {
                    ["file"] = pair.Key,
                    ["ok"] = false,
                    ["error"] = exception.Message
                });
            }
        }

        return new Dictionary<string, object?>
        {
            ["ok"] = passed == replays.Count,
            ["total"] = replays.Count,
            ["passed"] = passed,
            ["failed"] = replays.Count - passed,
            ["results"] = results
        };
    }

    public Dictionary<string, object?> Snapshot()
    {
        RequireStarted();
        var snapshot = _session.ExportSnapshot();
        return new Dictionary<string, object?>
        {
            ["tick"] = snapshot.Tick,
            ["hash"] = SnapshotSerializer.HashHex(snapshot),
            ["snapshot"] = System.Text.Json.JsonDocument.Parse(SnapshotSerializer.ToJson(snapshot)).RootElement.Clone()
        };
    }

    /// <summary>Replays a replay file in a fresh session and verifies its final hash.</summary>
    public static Dictionary<string, object?> VerifyReplay(ReplayFile replay)
    {
        var game = GameCatalog.Find(replay.Game);
        var world = game.CreateWorld();
        HeadlessSession session;
        if (replay.StartSnapshot is not null)
        {
            var snapshot = SnapshotSerializer.FromJson(replay.StartSnapshot);
            session = HeadlessSession.FromSnapshot(world, game.CreateSchedule(), snapshot, replay.ToInputScript());
        }
        else
        {
            game.Populate(world);
            session = new HeadlessSession(world, game.CreateSchedule(), replay.ToInputScript(), startTick: replay.StartTick, seed: replay.Seed);
        }
        var result = session.Run(new RunOptions { UntilTick = replay.FinalTick });

        return new Dictionary<string, object?>
        {
            ["game"] = replay.Game,
            ["seed"] = replay.Seed,
            ["finalTick"] = result.FinalTick,
            ["expectedHash"] = replay.FinalHash,
            ["actualHash"] = result.FinalHash,
            ["hashMatches"] = result.FinalHash == replay.FinalHash
        };
    }

    /// <summary>Schema discovery: what this game is made of.</summary>
    public Dictionary<string, object?> Describe()
    {
        var world = _game.CreateWorld();
        var catalog = world.Catalog;
        return new Dictionary<string, object?>
        {
            ["game"] = _game.Id,
            ["viewport"] = new Dictionary<string, object?>
            {
                ["width"] = _game.ViewportWidth,
                ["height"] = _game.ViewportHeight
            },
            ["components"] = catalog.Components
                .Select(component => (object?)new Dictionary<string, object?>
                {
                    ["name"] = component.Name,
                    ["clrType"] = component.ClrType.Name,
                    ["fields"] = component.Fields
                        .Select(field =>
                        {
                            var entry = new Dictionary<string, object?>
                            {
                                ["name"] = field.Name,
                                ["type"] = field.Type
                            };
                            if (field.Doc is not null) entry["doc"] = field.Doc;
                            return entry;
                        })
                        .ToList()
                })
                .ToList(),
            ["resources"] = world.ResourceSchemas
                .Select(resource => (object?)new Dictionary<string, object?>
                {
                    ["name"] = resource.Name,
                    ["type"] = resource.ClrType.Name
                })
                .ToList(),
            ["systems"] = _game.CreateSchedule().Systems.Select(system => (object?)system.Name).ToList(),
            ["actions"] = _game.Actions.Select(action => (object?)action).ToList(),
            ["querySyntax"] = "entity.Component.field (example: player.Health.Hp)",
            ["watchSyntax"] = "entity.Component.field <op> number (ops: < <= > >= == !=)"
        };
    }

    /// <summary>Crash bundle: snapshot + inputs + events + version info in one JSON object.</summary>
    public Dictionary<string, object?> CrashBundle()
    {
        RequireStarted();
        return CrashBundleBuilder.Build(
            _session,
            _game,
            Seed,
            _watches.Select(watch => watch.Text).ToList(),
            _inputs.UpToTick(_session.Tick).Events);
    }

    private WatchExpression ParseWatch(string expression)
    {
        try
        {
            return WatchExpression.Parse(expression);
        }
        catch (FormatException exception)
        {
            throw new DebugException("invalid_expression", exception.Message, -32602);
        }
    }

    private void RequireStarted()
    {
        if (!Started)
            throw new DebugException("no_session", "no active session; call debug/start or debug/restore first");
    }

    private Dictionary<string, object?> Summary(
        int tick,
        string hash,
        int ticksExecuted,
        string? stopReason,
        string? stopDetail)
    {
        var output = new Dictionary<string, object?>
        {
            ["game"] = Game,
            ["seed"] = Seed,
            ["tick"] = tick,
            ["ticksExecuted"] = ticksExecuted,
            ["hash"] = hash,
            ["entityCount"] = _world.EntityCount,
            ["eventCount"] = _session.Events.Events.Count
        };
        foreach (var pair in _game.Summary(_world)) output[pair.Key] = pair.Value;
        if (stopReason is not null) output["stopReason"] = stopReason;
        if (stopDetail is not null) output["stopDetail"] = stopDetail;

        // One human-readable line above the machine fields: agents and people
        // see the state at a glance instead of scanning the JSON (fields:
        // tick/hash/entities plus the game's own summary highlights).
        var summary = new StringBuilder("tick=").Append(tick)
            .Append(" hash=").Append(hash)
            .Append(" entities=").Append(_world.EntityCount);
        foreach (var pair in _game.Summary(_world))
            summary.Append(' ').Append(pair.Key).Append('=').Append(pair.Value);
        if (stopReason is not null) summary.Append(" stop=").Append(stopReason);
        output["summary"] = summary.ToString();
        return output;
    }

    private static Dictionary<string, object?> EventToDictionary(SimEvent simEvent) => new()
    {
        ["id"] = simEvent.Id,
        ["tick"] = simEvent.Tick,
        ["type"] = simEvent.Type,
        ["source"] = simEvent.Source,
        ["causedBy"] = simEvent.CausedBy,
        ["data"] = simEvent.Data
    };
}
