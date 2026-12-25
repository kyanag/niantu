using System.Globalization;
using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Assets;
using Niantu.Core;
using Niantu.Debug;
using Niantu.Eval;
using Niantu.Games;
using Niantu.Headless;
using Niantu.Std2D;

namespace Niantu.Cli;

/// <summary>Usage error: wrong arguments (exit code 2).</summary>
public sealed class CliUsageException : Exception
{
    public CliUsageException(string message) : base(message) { }
}

/// <summary>Runtime or data failure with a stable error code (exit code 1, or a caller-supplied code).</summary>
public sealed class CliFailure : Exception
{
    public CliFailure(string code, string message, int exitCode = 1) : base(message)
    {
        Code = code;
        ExitCode = exitCode;
    }

    public string Code { get; }
    public int ExitCode { get; }
}

/// <summary>
/// Public CLI entry (docs/migration-plan.md slice 3): the full `niantu`
/// command surface, callable from any exe. Hosts own their main() and hand
/// their games here -- `return CliHost.Run(args, new MyGame());` -- and the
/// stock `niantu` exe is a one-line shell over Run(args). Explicitly
/// registered games sit ahead of the built-ins (first registered = default).
/// </summary>
public static class CliHost
{
    private const string Version = "2.2.0";

    private static TextureStore? _assetsTextures;
    private static FontStore? _assetsFonts;

    /// <summary>
    /// Host assets mounted from the working directory: `textures/` images and
    /// `fonts/` atlas fonts. Loaded once, on first render.
    /// </summary>
    private static (TextureStore Textures, FontStore Fonts) Assets()
    {
        if (_assetsTextures is null || _assetsFonts is null)
        {
            var textures = new TextureStore();
            var fonts = new FontStore();
            TextureLoader.LoadDir("textures", textures);
            FontLoader.LoadDir("fonts", fonts, textures);
            _assetsTextures = textures;
            _assetsFonts = fonts;
        }

        return (_assetsTextures, _assetsFonts);
    }

    public static int Run(string[] args, params IGame[] games)
    {
        var jsonRequested = args.Contains("--json");

        try
        {
            RegisterGames(games);
            if (args.Length == 0)
            {
                PrintHelp();
                return 2;
            }

            if (args[0] is "-h" or "--help" or "help")
            {
                PrintHelp();
                return 0;
            }

            if (args[0] == "--version")
            {
                Console.WriteLine($"Niantu (粘土引擎) {Version}");
                return 0;
            }

            return args[0] switch
            {
                "run" => RunCommand(args, jsonRequested),
                "replay" => ReplayCommand(args, jsonRequested),
                "events" => EventsCommand(args, jsonRequested),
                "describe" => DescribeCommand(args, jsonRequested),
                "eval" => EvalCommand(args, jsonRequested),
                "new-game" => NewGameCommand(args, jsonRequested),
                "observe" => ObserveCommand(args, jsonRequested),
                _ => throw new CliUsageException(
                    $"unknown command '{args[0]}'; known commands: run, replay, events, describe, eval, new-game, observe, help")
            };
        }
        catch (CliUsageException exception)
        {
            EmitError(jsonRequested, "usage", exception.Message);
            return 2;
        }
        catch (CliFailure failure)
        {
            EmitError(jsonRequested, failure.Code, failure.Message);
            return failure.ExitCode;
        }
        catch (GameQueryException exception)
        {
            EmitError(jsonRequested, "query_failed", exception.Message);
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            EmitError(jsonRequested, "io_error", exception.Message);
            return 1;
        }
        catch (JsonException exception)
        {
            EmitError(jsonRequested, "invalid_json", exception.Message);
            return 1;
        }
        catch (InvalidDataException exception)
        {
            EmitError(jsonRequested, "invalid_data", exception.Message);
            return 1;
        }
        catch (FormatException exception)
        {
            EmitError(jsonRequested, "invalid_input", exception.Message);
            return 1;
        }
        catch (Exception exception)
        {
            EmitError(jsonRequested, "runtime_error", exception.Message);
            return 1;
        }
    }

    /// <summary>
    /// Registers the games this host entry was given ahead of the built-in
    /// ones (registration order = priority, first registered = default).
    /// The registry freezes at the first lookup, so registration is always
    /// done here, before dispatch; duplicate ids fail fast as usage errors.
    /// </summary>
    private static void RegisterGames(IGame[] games)
    {
        foreach (var game in games)
        {
            try
            {
                GameCatalog.Register(game);
            }
            catch (InvalidOperationException exception)
            {
                throw new CliUsageException(exception.Message);
            }
        }
    }

    private static int RunCommand(string[] args, bool jsonRequested)
    {
        var untilTick = 120;
        ulong seed = 42;
        string? gameId = null;
        string? inputPath = null;
        string? recordPath = null;
        var checkpointEvery = 0;
        string? eventsOutPath = null;
        string? eventsInPath = null;
        string? snapshotOutPath = null;
        string? fromSnapshotPath = null;
        string? scenarioPath = null;
        string? shotPath = null;
        var shotScale = 1;
        string? framesOutPath = null;
        var framesEvery = 10;
        var framesMax = 240;
        string? sheetOutPath = null;
        var sheetColumns = 8;
        var whyNotVisible = new List<string>();
        var whatAtList = new List<(int X, int Y)>();
        WatchExpression? watch = null;
        string? stopOnEvent = null;
        string? stopOnEventSource = null;
        var getPaths = new List<string>();
        var explainDied = false;
        var includeTrace = false;
        var json = false;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--ticks":
                    untilTick = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--seed":
                    seed = ParseUlong(Value(args, ref i, option), option);
                    break;
                case "--game":
                    gameId = Value(args, ref i, option);
                    break;
                case "--input":
                    inputPath = Value(args, ref i, option);
                    break;
                case "--record":
                    recordPath = Value(args, ref i, option);
                    break;
                case "--checkpoints":
                    checkpointEvery = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--events-out":
                    eventsOutPath = Value(args, ref i, option);
                    break;
                case "--events-in":
                    eventsInPath = Value(args, ref i, option);
                    break;
                case "--snapshot-out":
                    snapshotOutPath = Value(args, ref i, option);
                    break;
                case "--from-snapshot":
                    fromSnapshotPath = Value(args, ref i, option);
                    break;
                case "--scenario":
                    scenarioPath = Value(args, ref i, option);
                    break;
                case "--frames-out":
                    framesOutPath = Value(args, ref i, option);
                    break;
                case "--frames-every":
                    framesEvery = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--frames-max":
                    framesMax = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--sheet-out":
                    sheetOutPath = Value(args, ref i, option);
                    break;
                case "--sheet-columns":
                    sheetColumns = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--shot":
                    shotPath = Value(args, ref i, option);
                    break;
                case "--shot-scale":
                    shotScale = ParseInt(Value(args, ref i, option), option, 1);
                    if (shotScale > 16)
                        throw new CliUsageException("option '--shot-scale' accepts 1..16");
                    break;
                case "--why-not-visible":
                    whyNotVisible.Add(Value(args, ref i, option));
                    break;
                case "--stop-when":
                    try
                    {
                        watch = WatchExpression.Parse(Value(args, ref i, option));
                    }
                    catch (FormatException exception)
                    {
                        throw new CliUsageException(exception.Message);
                    }
                    break;
                case "--stop-on-event":
                    var stopEvent = Value(args, ref i, option);
                    var separator = stopEvent.IndexOf('@');
                    if (separator > 0)
                    {
                        stopOnEvent = stopEvent[..separator];
                        stopOnEventSource = stopEvent[(separator + 1)..];
                    }
                    else
                    {
                        stopOnEvent = stopEvent;
                    }
                    if (stopOnEvent.Length == 0)
                        throw new CliUsageException("option '--stop-on-event' expects TYPE or TYPE@SOURCE");
                    break;
                case "--get":
                    getPaths.Add(Value(args, ref i, option));
                    break;
                case "--what-at":
                    whatAtList.Add(ParsePoint(Value(args, ref i, option)));
                    break;
                case "--why-died":
                    explainDied = true;
                    break;
                case "--trace":
                    includeTrace = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "-h":
                case "--help":
                    PrintRunHelp();
                    return 0;
                default:
                    throw new CliUsageException($"unknown option '{option}' for 'run'; use 'niantu help' for usage");
            }
        }

        if (scenarioPath is not null && fromSnapshotPath is not null)
            throw new CliUsageException("--scenario cannot be combined with --from-snapshot");

        // Game selection: explicit --game wins, then the scenario's game, then
        // the built-in default (the demo).
        var scenario = scenarioPath is not null ? LoadScenario(scenarioPath) : null;
        var game = SelectGame(gameId, scenario?.Game);
        var world = game.CreateWorld();
        var script = inputPath is null ? new InputScript() : LoadInputScript(inputPath);

        // Replay provenance: a seed start records nothing extra, a snapshot
        // start (mid-run) embeds the canonical snapshot, scenario runs also
        // embed their system list.
        string? startSnapshotJson = null;
        var startTick = 0;
        List<string>? systems = null;

        HeadlessSession session;
        if (scenario is not null)
        {
            var scenarioSchedule = game.CreateSchedule(scenario.Systems);
            session = HeadlessSession.FromSnapshot(world, scenarioSchedule, scenario.Snapshot, script);
            startSnapshotJson = SnapshotSerializer.ToJson(scenario.Snapshot);
            startTick = scenario.Snapshot.Tick;
            systems = scenario.Systems;
        }
        else if (fromSnapshotPath is not null)
        {
            var snapshot = LoadSnapshot(fromSnapshotPath);
            session = HeadlessSession.FromSnapshot(world, game.CreateSchedule(), snapshot, script);
            startSnapshotJson = SnapshotSerializer.ToJson(snapshot);
            startTick = snapshot.Tick;
        }
        else
        {
            game.Populate(world);
            session = new HeadlessSession(world, game.CreateSchedule(), script, startTick: 0, seed: seed);
        }

        var runOptions = new RunOptions
        {
            UntilTick = untilTick,
            StopWhen = watch,
            StopOnEventType = stopOnEvent,
            StopOnEventSource = stopOnEventSource,
            CheckpointEvery = checkpointEvery
        };

        RunResult result;
        var capturedFrames = new List<uint[]>();
        var capturedTicks = new List<int>();
        if (framesOutPath is null && sheetOutPath is null)
        {
            result = session.Run(runOptions);
        }
        else
        {
            // Observation pass: step the identical run in chunks purely to
            // capture frames along the way. Simulation semantics stay
            // untouched (same tick order, same final hash).
            var merged = new List<ReplayCheckpoint>();
            RunResult? last = null;
            while (true)
            {
                if (capturedFrames.Count < framesMax)
                {
                    var captureAssets = Assets();
                    var captureFrame = game.ExtractFrame(session.World, captureAssets.Textures, captureAssets.Fonts);
                    var captureRenderer = new SoftwareRenderer(captureFrame.Width, captureFrame.Height, captureAssets.Textures);
                    captureRenderer.Submit(captureFrame);
                    capturedFrames.Add(captureRenderer.Pixels.ToArray());
                    capturedTicks.Add(session.Tick);
                }

                if (session.Tick >= untilTick) break;

                var target = Math.Min(session.Tick + framesEvery, untilTick);
                last = session.Run(new RunOptions
                {
                    UntilTick = target,
                    StopWhen = watch,
                    StopOnEventType = stopOnEvent,
                    StopOnEventSource = stopOnEventSource
                });
                merged.AddRange(last.Checkpoints);
                if (session.Tick < target) break;
            }

            result = last ?? session.Run(runOptions);
            result.Checkpoints.Clear();
            result.Checkpoints.AddRange(merged);
        }

        DrawList? frame = null;
        SoftwareRenderer? renderer = null;
        if (shotPath is not null || whatAtList.Count > 0 || whyNotVisible.Count > 0)
        {
            frame = game.ExtractFrame(session.World, Assets().Textures, Assets().Fonts);
        }

        if (shotPath is not null || whatAtList.Count > 0)
        {
            renderer = new SoftwareRenderer(frame!.Width, frame.Height, Assets().Textures);
            renderer.Submit(frame);
            if (shotPath is not null)
            {
                try
                {
                    renderer.WritePng(shotPath, shotScale);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new CliFailure("io_error", $"cannot write shot '{shotPath}': {exception.Message}");
                }
            }
        }

        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var path in getPaths)
        {
            try
            {
                values[path] = session.World.GetPathValue(path);
            }
            catch (GameQueryException exception)
            {
                throw new GameQueryException($"query '{path}': {exception.Message}");
            }
        }

        var visibilityReports = new List<VisibilityReport>();
        if (whyNotVisible.Count > 0)
        {
            foreach (var name in ExpandEntityNames(whyNotVisible, session.World))
            {
                visibilityReports.Add(game.DiagnoseVisibility(session.World, frame!, name));
            }
        }

        var whatAtHits = new List<((int X, int Y) Point, SoftwareRenderer.PixelHit Hit)>();
        foreach (var point in whatAtList)
        {
            whatAtHits.Add((point, renderer!.HitAt(point.X, point.Y)));
        }

        IReadOnlyList<SimEvent>? diedChain = null;
        if (explainDied)
        {
            diedChain = CausalChain.WhyDied(session.Events);
        }

        if (snapshotOutPath is not null)
        {
            WriteTextFile(snapshotOutPath, SnapshotSerializer.ToJson(result.FinalSnapshot), "snapshot");
        }

        if (recordPath is not null)
        {
            var replay = new ReplayFile
            {
                Game = game.Id,
                Seed = seed,
                StartTick = startTick,
                StartSnapshot = startSnapshotJson,
                Systems = systems,
                FinalTick = result.FinalTick,
                StoppedBy = result.StopDetail,
                FinalHash = result.FinalHash,
                Inputs = result.EffectiveInputs.Events,
                PointerInputs = result.EffectiveInputs.PointerEvents,
                AnalogInputs = result.EffectiveInputs.AnalogEvents,
                TouchInputs = result.EffectiveInputs.TouchEvents,
                Checkpoints = result.Checkpoints
            };
            WriteTextFile(recordPath, replay.ToJson(), "replay");
        }

        if (eventsOutPath is not null)
        {
            var eventLog = EventLogFile.FromTrace(game.Id, result.FinalTick, session.Events);
            WriteTextFile(eventsOutPath, eventLog.ToJson(), "events");
        }

        EventLogFile? eventsBaseline = null;
        if (eventsInPath is not null)
        {
            eventsBaseline = LoadEventLog(eventsInPath);
            var divergence = EventLogFile.Compare(session.Events.Events, eventsBaseline);
            if (divergence is not null)
            {
                var detail = divergence.Reason == "count"
                    ? $"event count mismatch: baseline has {eventsBaseline.EventCount}, the run emitted {session.Events.Events.Count}"
                    : $"first difference at index {divergence.Index} (tick {divergence.Actual?.Tick ?? divergence.Expected?.Tick}): " +
                      $"baseline has '{divergence.Expected?.Type}' from '{divergence.Expected?.Source}', " +
                      $"the run emitted '{divergence.Actual?.Type}' from '{divergence.Actual?.Source}'";
                var message = $"event log mismatch: {detail} (check game build, seed, inputs or game logic)";
                if (json)
                {
                    WriteJson(new Dictionary<string, object?>
                    {
                        ["ok"] = false,
                        ["eventsMatch"] = false,
                        ["game"] = game.Id,
                        ["finalTick"] = result.FinalTick,
                        ["expectedEvents"] = eventsBaseline.EventCount,
                        ["actualEvents"] = session.Events.Events.Count,
                        ["error"] = new Dictionary<string, object?>
                        {
                            ["code"] = "events_mismatch",
                            ["message"] = message,
                            ["firstDivergence"] = new Dictionary<string, object?>
                            {
                                ["index"] = divergence.Index,
                                ["reason"] = divergence.Reason,
                                ["expected"] = DescribeEvent(divergence.Expected),
                                ["actual"] = DescribeEvent(divergence.Actual)
                            }
                        }
                    });
                }
                else
                {
                    Console.Error.WriteLine($"error [events_mismatch]: {message}");
                }
                return 3;
            }
        }

        var output = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["game"] = game.Id,
            ["seed"] = seed,
            ["ticksRequested"] = untilTick,
            ["startTick"] = result.StartTick,
            ["finalTick"] = result.FinalTick,
            ["ticksExecuted"] = result.FinalTick - result.StartTick,
            ["stopReason"] = result.StopReason,
            ["stopDetail"] = result.StopDetail,
            ["finalHash"] = result.FinalHash,
            ["entityCount"] = session.World.EntityCount,
            ["eventCount"] = session.Events.Events.Count
        };
        var gameSummary = game.Summary(session.World);
        foreach (var pair in gameSummary) output[pair.Key] = pair.Value;

        if (fromSnapshotPath is not null) output["fromSnapshot"] = fromSnapshotPath;
        if (snapshotOutPath is not null) output["snapshotOut"] = snapshotOutPath;
        if (recordPath is not null) output["record"] = recordPath;
        if (eventsOutPath is not null) output["eventsOut"] = eventsOutPath;
        if (eventsBaseline is not null)
        {
            output["eventsMatch"] = true;
            output["eventsHash"] = EventLogFile.ComputeHash(session.Events.Events);
        }
        if (shotPath is not null) output["shot"] = shotPath;
        if (framesOutPath is not null || sheetOutPath is not null)
        {
            output["frameCount"] = capturedFrames.Count;
            var evidence = game.ExtractFrame(session.World, Assets().Textures, Assets().Fonts);
            if (framesOutPath is not null)
            {
                try
                {
                    Directory.CreateDirectory(framesOutPath);
                    for (var i = 0; i < capturedFrames.Count; i++)
                    {
                        File.WriteAllBytes(
                            Path.Combine(framesOutPath, $"tick-{capturedTicks[i]:D6}.png"),
                            SoftwareRenderer.EncodeFrame(evidence.Width, evidence.Height, capturedFrames[i]));
                    }
                    output["framesOut"] = Path.GetFullPath(framesOutPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new CliFailure("io_error", $"cannot write frames '{framesOutPath}': {exception.Message}");
                }
            }
            if (sheetOutPath is not null)
            {
                try
                {
                    SoftwareRenderer.WriteSpriteSheet(
                        sheetOutPath, evidence.Width, evidence.Height, capturedFrames, sheetColumns);
                    output["sheetOut"] = Path.GetFullPath(sheetOutPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new CliFailure("io_error", $"cannot write sheet '{sheetOutPath}': {exception.Message}");
                }
            }
        }
        if (renderer is not null)
        {
            output["frameHash"] = renderer.ComputeFrameHash();
            output["renderStats"] = RenderStatsToDictionary(renderer.LastStats);
        }
        if (values.Count > 0) output["values"] = values;
        if (visibilityReports.Count > 0) output["visibility"] = visibilityReports.Select(VisibilityToDictionary).ToList();
        if (whatAtHits.Count > 0) output["whatAt"] = whatAtHits.Select(hit => WhatAtToDictionary(hit.Point, hit.Hit)).ToList();
        if (explainDied) output["whyDied"] = WhyDiedToDictionary(diedChain);
        if (includeTrace) output["events"] = EventsToList(session.Events.Events);

        if (json)
        {
            WriteJson(output);
        }
        else
        {
            PrintRunHuman(output, visibilityReports, whatAtHits, diedChain, summary: gameSummary, valueList: values, events: includeTrace ? session.Events.Events : null);
        }

        return 0;
    }

    private static int ReplayCommand(string[] args, bool jsonRequested)
    {
        string? replayPath = null;
        string? gameId = null;
        string? shotPath = null;
        var shotScale = 1;
        var whyNotVisible = new List<string>();
        var getPaths = new List<string>();
        var includeTrace = false;
        var json = false;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--shot":
                    shotPath = Value(args, ref i, option);
                    break;
                case "--shot-scale":
                    shotScale = ParseInt(Value(args, ref i, option), option, 1);
                    if (shotScale > 16)
                        throw new CliUsageException("option '--shot-scale' accepts 1..16");
                    break;
                case "--why-not-visible":
                    whyNotVisible.Add(Value(args, ref i, option));
                    break;
                case "--get":
                    getPaths.Add(Value(args, ref i, option));
                    break;
                case "--trace":
                    includeTrace = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "--game":
                    gameId = Value(args, ref i, option);
                    break;
                case "-h":
                case "--help":
                    PrintReplayHelp();
                    return 0;
                default:
                    if (option.StartsWith('-'))
                        throw new CliUsageException($"unknown option '{option}' for 'replay'; use 'niantu help' for usage");
                    if (replayPath is not null)
                        throw new CliUsageException($"unexpected extra argument '{option}'");
                    replayPath = option;
                    break;
            }
        }

        if (replayPath is null)
            throw new CliUsageException("replay requires a replay file: niantu replay <file> [--json]");

        var replay = LoadReplay(replayPath);
        var game = SelectGame(gameId, replay.Game);

        var world = game.CreateWorld();
        var schedule = replay.Systems is null
            ? game.CreateSchedule()
            : game.CreateSchedule(replay.Systems);
        HeadlessSession session;
        if (replay.StartSnapshot is not null)
        {
            var snapshot = SnapshotSerializer.FromJson(replay.StartSnapshot);
            session = HeadlessSession.FromSnapshot(world, schedule, snapshot, replay.ToInputScript());
        }
        else
        {
            game.Populate(world);
            session = new HeadlessSession(world, schedule, replay.ToInputScript(), startTick: 0, seed: replay.Seed);
        }

        // Verify mid-run checkpoints as the replay passes them: divergence is
        // caught at the first wrong tick, not only at the final hash.
        string? message = null;
        var checkpointsVerified = 0;
        foreach (var checkpoint in replay.Checkpoints)
        {
            session.Run(new RunOptions { UntilTick = checkpoint.Tick });
            var passed = SnapshotSerializer.HashHex(session.ExportSnapshot());
            if (!string.Equals(passed, checkpoint.Hash, StringComparison.Ordinal))
            {
                message =
                    $"checkpoint hash mismatch at tick {checkpoint.Tick}: expected {checkpoint.Hash}, got {passed} " +
                    $"(check game build, seed, inputs or game logic)";
                break;
            }
            checkpointsVerified++;
        }

        var result = session.Run(new RunOptions { UntilTick = replay.FinalTick });
        var matches = message is null &&
            string.Equals(result.FinalHash, replay.FinalHash, StringComparison.Ordinal);

        if (!matches)
        {
            message ??=
                $"final hash mismatch at tick {replay.FinalTick}: expected {replay.FinalHash}, got {result.FinalHash} " +
                $"(check game build, seed, inputs or game logic)";
            if (json)
            {
                WriteJson(new Dictionary<string, object?>
                {
                    ["ok"] = false,
                    ["replayed"] = true,
                    ["hashMatches"] = false,
                    ["game"] = replay.Game,
                    ["finalTick"] = result.FinalTick,
                    ["checkpointsVerified"] = checkpointsVerified,
                    ["expectedHash"] = replay.FinalHash,
                    ["actualHash"] = result.FinalHash,
                    ["error"] = new Dictionary<string, object?>
                    {
                        ["code"] = "replay_mismatch",
                        ["message"] = message
                    }
                });
            }
            else
            {
                Console.Error.WriteLine($"error [replay_mismatch]: {message}");
            }
            return 3;
        }

        DrawList? frame = null;
        SoftwareRenderer? renderer = null;
        if (shotPath is not null || whyNotVisible.Count > 0)
        {
            frame = game.ExtractFrame(session.World, Assets().Textures, Assets().Fonts);
        }

        if (shotPath is not null)
        {
            renderer = new SoftwareRenderer(frame!.Width, frame.Height, Assets().Textures);
            renderer.Submit(frame);
            try
            {
                renderer.WritePng(shotPath, shotScale);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new CliFailure("io_error", $"cannot write shot '{shotPath}': {exception.Message}");
            }
        }

        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var path in getPaths)
        {
            try
            {
                values[path] = session.World.GetPathValue(path);
            }
            catch (GameQueryException exception)
            {
                throw new GameQueryException($"query '{path}': {exception.Message}");
            }
        }

        var visibilityReports = new List<VisibilityReport>();
        foreach (var name in ExpandEntityNames(whyNotVisible, session.World))
        {
            visibilityReports.Add(game.DiagnoseVisibility(session.World, frame!, name));
        }

        var output = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["replayed"] = true,
            ["hashMatches"] = true,
            ["game"] = replay.Game,
            ["seed"] = replay.Seed,
            ["startTick"] = replay.StartTick,
            ["finalTick"] = result.FinalTick,
            ["ticksExecuted"] = replay.FinalTick - replay.StartTick,
            ["expectedHash"] = replay.FinalHash,
            ["actualHash"] = result.FinalHash,
            ["checkpointsVerified"] = checkpointsVerified,
            ["entityCount"] = session.World.EntityCount,
            ["eventCount"] = session.Events.Events.Count
        };
        foreach (var pair in game.Summary(session.World)) output[pair.Key] = pair.Value;
        if (shotPath is not null) output["shot"] = shotPath;
        if (renderer is not null)
        {
            output["frameHash"] = renderer.ComputeFrameHash();
            output["renderStats"] = RenderStatsToDictionary(renderer.LastStats);
        }
        if (values.Count > 0) output["values"] = values;
        if (visibilityReports.Count > 0) output["visibility"] = visibilityReports.Select(VisibilityToDictionary).ToList();
        if (includeTrace) output["events"] = EventsToList(session.Events.Events);

        if (json)
        {
            WriteJson(output);
        }
        else
        {
            Console.WriteLine($"replayed {replay.Game} seed={replay.Seed} tick={result.FinalTick} hash={result.FinalHash} matches=true");
            if (shotPath is not null) Console.WriteLine($"shot: {shotPath}");
            foreach (var pair in values)
                Console.WriteLine($"query {pair.Key} = {FormatValue(pair.Value)}");
            foreach (var report in visibilityReports) PrintVisibilityHuman(report);
            if (includeTrace) PrintEventsHuman(session.Events.Events);
        }

        return 0;
    }

    private static int DescribeCommand(string[] args, bool jsonRequested)
    {
        var json = false;
        string? gameId = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--json":
                    json = true;
                    break;
                case "--game":
                    gameId = Value(args, ref i, "--game");
                    break;
                case "-h":
                case "--help":
                    Console.WriteLine("usage: niantu describe [--game ID] [--json]");
                    return 0;
                default:
                    throw new CliUsageException($"unknown option '{args[i]}' for 'describe'; use 'niantu help' for usage");
            }
        }

        var game = SelectGame(gameId, null);
        var world = game.CreateWorld();
        var schedule = game.CreateSchedule();

        var components = world.Catalog.Components
            .Select(component => new Dictionary<string, object?>
            {
                ["name"] = component.Name,
                ["clrType"] = component.ClrType.Name,
                ["fields"] = component.Fields
                    .Select(field =>
                    {
                        var entry = new Dictionary<string, object?> { ["name"] = field.Name, ["type"] = field.Type };
                        if (field.Doc is not null) entry["doc"] = field.Doc;
                        return entry;
                    })
                    .ToList()
            })
            .ToList();

        var resources = world.ResourceSchemas
            .Select(resource => new Dictionary<string, object?>
            {
                ["name"] = resource.Name,
                ["type"] = FriendlyType(resource.ClrType)
            })
            .ToList();

        var systems = schedule.Systems.Select(system => system.Name).ToList();

        if (json)
        {
            WriteJson(new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["game"] = game.Id,
                ["games"] = GameCatalog.All.Select(g => g.Id).ToList(),
                ["viewport"] = new Dictionary<string, object?>
                {
                    ["width"] = game.ViewportWidth,
                    ["height"] = game.ViewportHeight
                },
                ["components"] = components,
                ["resources"] = resources,
                ["systems"] = systems,
                ["actions"] = game.Actions,
                ["commands"] = new[] { "run", "replay", "events", "describe", "eval" },
                ["querySyntax"] = "entity.Component.field (example: player.Health.Hp)",
                ["watchSyntax"] = "entity.Component.field <op> number (ops: < <= > >= == !=)"
            });
            return 0;
        }

        Console.WriteLine($"game: {game.Id}");
        Console.WriteLine($"games: {string.Join(", ", GameCatalog.All.Select(g => g.Id))}");
        Console.WriteLine($"viewport: {game.ViewportWidth}x{game.ViewportHeight}");
        Console.WriteLine("components:");
        foreach (var component in world.Catalog.Components)
        {
            var fields = component.Fields.Count == 0
                ? "(marker)"
                : string.Join(", ", component.Fields.Select(f => $"{f.Name}:{f.Type}"));
            Console.WriteLine($"  {component.Name}: {fields}");
        }
        Console.WriteLine("resources:");
        foreach (var resource in world.ResourceSchemas)
        {
            Console.WriteLine($"  {resource.Name}: {FriendlyType(resource.ClrType)}");
        }
        Console.WriteLine("systems (fixed order):");
        for (var i = 0; i < schedule.Systems.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {schedule.Systems[i].Name}");
        }
        Console.WriteLine($"actions: {string.Join(", ", game.Actions)}");
        Console.WriteLine("query path: entity.Component.field (example: player.Health.Hp)");
        Console.WriteLine("watch: entity.Component.field <op> number (ops: < <= > >= == !=)");
        return 0;
    }

    private static void PrintRunHuman(
        Dictionary<string, object?> output,
        IReadOnlyList<VisibilityReport> visibility,
        IReadOnlyList<((int X, int Y) Point, SoftwareRenderer.PixelHit Hit)> whatAt,
        IReadOnlyList<SimEvent>? diedChain,
        IReadOnlyDictionary<string, object?> summary,
        IReadOnlyDictionary<string, object?> valueList,
        IReadOnlyList<SimEvent>? events)
    {
        var stop = output["stopDetail"] is string detail
            ? $"{output["stopReason"]} ({detail})"
            : output["stopReason"];
        Console.WriteLine(
            $"game={output["game"]} seed={output["seed"]} tick={output["startTick"]}->{output["finalTick"]} stop={stop}");
        // Game summary keys come from the game itself (demo: playerHp, score),
        // so every game prints its own fields instead of a host-fixed set.
        var stats = new List<string> { $"hash={output["finalHash"]}" };
        foreach (var pair in summary) stats.Add($"{pair.Key}={pair.Value}");
        stats.Add($"entities={output["entityCount"]}");
        stats.Add($"events={output["eventCount"]}");
        Console.WriteLine(string.Join(" ", stats));

        foreach (var key in new[] { "fromSnapshot", "snapshotOut", "record", "shot" })
        {
            if (output.TryGetValue(key, out var value) && value is not null)
                Console.WriteLine($"{key}: {value}");
        }

        foreach (var pair in valueList)
            Console.WriteLine($"query {pair.Key} = {FormatValue(pair.Value)}");

        foreach (var report in visibility) PrintVisibilityHuman(report);
        foreach (var entry in whatAt)
        {
            Console.WriteLine(entry.Hit.EntityId == 0
                ? $"what-at ({entry.Point.X},{entry.Point.Y}): background"
                : $"what-at ({entry.Point.X},{entry.Point.Y}): {entry.Hit.EntityName} (entityId={entry.Hit.EntityId})");
        }
        if (diedChain is not null) PrintDiedHuman(diedChain);
        if (events is not null) PrintEventsHuman(events);
    }

    private static void PrintVisibilityHuman(VisibilityReport visibility)
    {
        if (visibility.Drawn && visibility.Command is { } command)
        {
            Console.WriteLine(
                $"why-not-visible {visibility.EntityName}: drawn (layer={command.Layer}, " +
                $"bounds={Inv(command.Bounds.X)},{Inv(command.Bounds.Y)} {Inv(command.Bounds.Width)}x{Inv(command.Bounds.Height)})");
        }
        else
        {
            Console.WriteLine(
                $"why-not-visible {visibility.EntityName}: not drawn, code={visibility.Code}, {visibility.Message}");
        }
    }

    private static void PrintDiedHuman(IReadOnlyList<SimEvent> chain)
    {
        Console.WriteLine($"why-died: {chain.Count} events (root cause first):");
        foreach (var item in chain)
        {
            var parent = item.CausedBy is { } causedBy ? $" causedBy={causedBy}" : string.Empty;
            var data = item.Data.Count == 0
                ? string.Empty
                : " " + string.Join(" ", item.Data.Select(p => $"{p.Key}={p.Value}"));
            Console.WriteLine($"  #{item.Id} tick={item.Tick} {item.Type} source={item.Source}{parent}{data}");
        }
    }

    private static void PrintEventsHuman(IReadOnlyList<SimEvent> events)
    {
        Console.WriteLine($"events ({events.Count}):");
        foreach (var item in events)
        {
            var parent = item.CausedBy is { } causedBy ? $" causedBy={causedBy}" : string.Empty;
            Console.WriteLine($"  #{item.Id} tick={item.Tick} {item.Type} source={item.Source}{parent}");
        }
    }

    private static Dictionary<string, object?> VisibilityToDictionary(VisibilityReport report)
    {
        var result = new Dictionary<string, object?>
        {
            ["entity"] = report.EntityName,
            ["drawn"] = report.Drawn,
            ["code"] = report.Code,
            ["message"] = report.Message
        };

        if (report.Command is { } command)
        {
            result["layer"] = command.Layer;
            result["bounds"] = new Dictionary<string, object?>
            {
                ["x"] = command.Bounds.X,
                ["y"] = command.Bounds.Y,
                ["width"] = command.Bounds.Width,
                ["height"] = command.Bounds.Height
            };
        }

        return result;
    }

    private static Dictionary<string, object?>? WhyDiedToDictionary(IReadOnlyList<SimEvent>? chain)
    {
        if (chain is null || chain.Count == 0) return null;
        return new Dictionary<string, object?>
        {
            ["eventId"] = chain[^1].Id,
            ["chain"] = EventsToList(chain)
        };
    }

    /// <summary>Events as plain dictionaries (the JSON output writer has no reflection).</summary>
    private static List<object?> EventsToList(IReadOnlyList<SimEvent> events) =>
        events.Select(simEvent => (object?)new Dictionary<string, object?>
        {
            ["id"] = simEvent.Id,
            ["tick"] = simEvent.Tick,
            ["type"] = simEvent.Type,
            ["source"] = simEvent.Source,
            ["causedBy"] = simEvent.CausedBy,
            ["data"] = simEvent.Data
        }).ToList();

    private static Dictionary<string, object?> WhatAtToDictionary((int X, int Y) point, SoftwareRenderer.PixelHit hit) => new()
    {
        ["x"] = point.X,
        ["y"] = point.Y,
        ["entityId"] = hit.EntityId,
        ["entityName"] = hit.EntityName,
        ["background"] = hit.EntityId == 0
    };

    private static Dictionary<string, object?> RenderStatsToDictionary(RenderStats stats) => new()
    {
        ["submitMs"] = Math.Round(stats.SubmitMilliseconds, 3),
        ["gpuMs"] = Math.Round(stats.GpuMilliseconds, 3),
        ["commands"] = stats.Commands,
        ["texturedQuads"] = stats.TexturedQuads,
        ["textRuns"] = stats.TextRuns,
        ["glyphRects"] = stats.GlyphRects,
        ["drawCalls"] = stats.DrawCalls
    };

    /// <summary>"all" expands to every alive named entity (deterministic id order).</summary>
    private static IEnumerable<string> ExpandEntityNames(IReadOnlyList<string> names, World world)
    {
        foreach (var name in names)
        {
            if (!string.Equals(name, "all", StringComparison.OrdinalIgnoreCase))
            {
                yield return name;
                continue;
            }

            foreach (var entity in world.Query<Name>())
            {
                yield return world.Get<Name>(entity).Value;
            }
        }
    }

    /// <summary>Explicit --game wins, then the file's game, then the built-in default.</summary>
    private static IGame SelectGame(string? explicitId, string? impliedId)
    {
        if (explicitId is not null && impliedId is not null &&
            !string.Equals(explicitId, impliedId, StringComparison.Ordinal))
            throw new CliFailure("unsupported_game",
                $"--game selected '{explicitId}' but the file belongs to game '{impliedId}'");

        var id = explicitId ?? impliedId;
        if (id is null) return GameCatalog.Default;
        return GameCatalog.TryFind(id, out var game)
            ? game
            : throw new CliFailure("unsupported_game",
                $"unknown game '{id}'; known games: {string.Join(", ", GameCatalog.All.Select(g => g.Id))}");
    }

    private static string Value(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
            throw new CliUsageException($"option '{option}' requires a value");
        return args[++index];
    }

    private static int ParseInt(string text, string option, int minimum)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < minimum)
            throw new CliUsageException($"option '{option}' expects an integer >= {minimum}, got '{text}'");
        return value;
    }

    private static ulong ParseUlong(string text, string option)
    {
        if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new CliUsageException($"option '{option}' expects a non-negative integer seed, got '{text}'");
        return value;
    }

    private static (int X, int Y) ParsePoint(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
            !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
        {
            throw new CliUsageException($"option '--what-at' expects x,y integers in viewport pixels, got '{text}'");
        }
        return (x, y);
    }

    private static InputScript LoadInputScript(string path)
    {
        var text = ReadTextFile(path, "input script");
        try
        {
            return InputScript.FromJson(text, path);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new CliFailure("invalid_input", $"{path}: {exception.Message}");
        }
    }

    private static WorldSnapshot LoadSnapshot(string path)
    {
        var text = ReadTextFile(path, "snapshot");
        try
        {
            return SnapshotSerializer.FromJson(text);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new CliFailure("invalid_snapshot", $"{path}: {exception.Message}");
        }
    }

    private static ReplayFile LoadReplay(string path)
    {
        var text = ReadTextFile(path, "replay file");
        try
        {
            return ReplayFile.FromJson(text, path);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new CliFailure("invalid_replay", $"{path}: {exception.Message}");
        }
    }

    private static EventLogFile LoadEventLog(string path)
    {
        var text = ReadTextFile(path, "events file");
        try
        {
            return EventLogFile.FromJson(text, path);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new CliFailure("invalid_events", $"{path}: {exception.Message}");
        }
    }

    private static Dictionary<string, object?>? DescribeEvent(SimEvent? simEvent) =>
        simEvent is null
            ? null
            : new Dictionary<string, object?>
            {
                ["id"] = simEvent.Id,
                ["tick"] = simEvent.Tick,
                ["type"] = simEvent.Type,
                ["source"] = simEvent.Source,
                ["causedBy"] = simEvent.CausedBy,
                ["data"] = simEvent.Data
            };

    private static string ReadTextFile(string path, string kind)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CliFailure("io_error", $"cannot read {kind} '{path}': {exception.Message}");
        }
    }

    private static void WriteTextFile(string path, string text, string kind)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(fullPath, text);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CliFailure("io_error", $"cannot write {kind} '{path}': {exception.Message}");
        }
    }

    private static void WriteJson(Dictionary<string, object?> output) =>
        Console.Out.WriteLine(JsonOutput.Write(output));

    private static void EmitError(bool json, string code, string message)
    {
        if (json)
        {
            WriteJson(new Dictionary<string, object?>
            {
                ["ok"] = false,
                ["error"] = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["message"] = message
                }
            });
        }
        else
        {
            Console.Error.WriteLine($"error [{code}]: {message}");
        }
    }

    private static string FriendlyType(Type type)
    {
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(int)) return "int";
        if (type == typeof(uint)) return "uint";
        if (type == typeof(long)) return "long";
        if (type == typeof(ulong)) return "ulong";
        if (type == typeof(float)) return "float";
        if (type == typeof(double)) return "double";
        return type.Name;
    }

    private static int NewGameCommand(string[] args, bool jsonRequested)
    {
        string? id = null;
        string? outDir = null;
        var force = false;
        var external = false;
        var projectRef = false;
        string? engine = null;
        string? feed = null;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--out":
                    outDir = Value(args, ref i, option);
                    break;
                case "--force":
                    force = true;
                    break;
                case "--external":
                    external = true;
                    break;
                case "--project-ref":
                    projectRef = true;
                    break;
                case "--engine":
                    engine = Value(args, ref i, option);
                    break;
                case "--feed":
                    feed = Value(args, ref i, option);
                    break;
                case "--json":
                    break;
                case "-h":
                case "--help":
                    Console.WriteLine("usage: niantu new-game <game-id> [--out DIR] [--force] [--external] [--engine DIR] [--feed SRC] [--project-ref] [--json]");
                    Console.WriteLine("  scaffolds Components/Systems/Game; in-repo mode (default) also registers the game");
                    Console.WriteLine("  in Builtins, --external writes a standalone project that owns main()");
                    Console.WriteLine("  --out DIR       target directory (default: examples/games/Niantu.Games; --external: current directory)");
                    Console.WriteLine("  --external      standalone project skeleton: explicit registration, no catalog edit");
                    Console.WriteLine("  --feed SRC      package source for the generated nuget.config (default: <engine>/artifacts/packages)");
                    Console.WriteLine("  --project-ref   engine project references instead of packages (development inside the engine)");
                    Console.WriteLine("  --engine DIR    engine root (default: probe for Niantu.slnx)");
                    Console.WriteLine("  --force         overwrite an existing scaffold");
                    return 0;
                default:
                    if (option.StartsWith("--", StringComparison.Ordinal))
                        throw new CliUsageException($"unknown option '{option}' for 'new-game'");
                    if (id is not null)
                        throw new CliUsageException("new-game takes one game id");
                    id = option;
                    break;
            }
        }

        if (id is null)
            throw new CliUsageException("new-game needs a game id (e.g. niantu new-game niantu.games.asteroids)");

        outDir ??= external ? "." : Path.Combine("examples", "games", "Niantu.Games");
        var result = external
            ? GameScaffold.GenerateExternal(id, outDir, engine, force, projectRef, feed)
            : GameScaffold.Generate(id, outDir, force);
        if (jsonRequested)
        {
            Console.WriteLine(JsonOutput.WriteValue(result));
            return 0;
        }

        Console.WriteLine($"scaffolded {id} -> {result["class"]}");
        foreach (var file in (List<object?>)result["files"]!)
            Console.WriteLine($"  written {file}");
        var registration = (string)result["registration"]!;
        if (registration == "inserted")
            Console.WriteLine($"registered in Builtins: {result["registrationLine"]}");
        else if (registration == "manual")
            Console.WriteLine($"add this line to Builtins.Games: {result["registrationLine"]}");
        else if (registration == "explicit")
            Console.WriteLine($"registered in Program.cs: {result["registrationLine"]}");
        else
            Console.WriteLine("already registered in Builtins");
        Console.WriteLine(external
            ? $"try: dotnet run --project {result["projectDir"]} -- run --ticks 100 --json"
            : $"try: niantu run --game {id} --ticks 100 --json");
        return 0;
    }

    private static int ObserveCommand(string[] args, bool jsonRequested)
    {
        // Read-only observation panel -- a client of the debug protocol (scope
        // keeps editor-adjacent tooling on this surface only). It drives
        // debug/start -> debug/continue -> debug/events -> debug/snapshot and
        // prints frame + summary + fresh events as they come; the simulation
        // never sees it (same run, same hash as `run`).
        string? gameId = null;
        var seed = 42UL;
        var ticks = 120;
        var every = 30;
        var columns = 80;
        var delayMs = 0;
        var ansi = false;
        var json = jsonRequested;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--json":
                    json = true;
                    break;
                case "--game":
                    gameId = Value(args, ref i, option);
                    break;
                case "--seed":
                    seed = ParseUlong(Value(args, ref i, option), option);
                    break;
                case "--ticks":
                    ticks = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--every":
                    every = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--columns":
                    columns = ParseInt(Value(args, ref i, option), option, minimum: 16);
                    break;
                case "--delay":
                    delayMs = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--ansi":
                    ansi = true;
                    break;
                case "-h":
                case "--help":
                    PrintObserveHelp();
                    return 0;
                default:
                    throw new CliUsageException($"unknown option '{option}' for 'observe'");
            }
        }

        var game = gameId is null ? GameCatalog.Default : GameCatalog.Find(gameId);
        var observeAssets = Assets();
        var protocol = new DebugProtocol { Textures = observeAssets.Textures, Fonts = observeAssets.Fonts };
        var requestId = 0;

        JsonElement Call(string method, string paramsJson)
        {
            requestId++;
            var response = protocol.HandleLine(
                "{\"jsonrpc\":\"2.0\",\"id\":" + requestId + ",\"method\":\"" + method +
                "\",\"params\":" + paramsJson + "}");
            using var document = JsonDocument.Parse(response!);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                throw new CliFailure(
                    "debug_error",
                    method + ": " +
                    (error.TryGetProperty("message", out var message) ? message.GetString() : "unknown error"));
            }
            return root.GetProperty("result").Clone();
        }

        Call("debug/start", "{\"gameId\":\"" + game.Id + "\",\"seed\":" + seed + "}");

        if (!json)
        {
            Console.WriteLine(
                $"observe: {game.Id} seed={seed} ticks={ticks} every={every} " +
                "(read-only debug-protocol client)");
        }

        var panels = new List<object?>();
        var lastEventTick = -1;
        var finalSummary = string.Empty;
        var finalHash = string.Empty;
        var target = Math.Min(every, ticks);
        while (true)
        {
            var state = Call("debug/continue", "{\"untilTick\":" + target + "}");
            var tick = state.GetProperty("tick").GetInt32();
            var summary = state.GetProperty("summary").GetString()!;
            finalSummary = summary;
            finalHash = state.GetProperty("hash").GetString()!;

            // Events since the previous panel (client-side filtering: the
            // client only reads).
            var eventList = Call("debug/events", "{\"limit\":512}");
            var freshEvents = new List<object?>();
            foreach (var item in eventList.EnumerateArray())
            {
                var eventTick = item.GetProperty("tick").GetInt32();
                if (eventTick <= lastEventTick) continue;
                freshEvents.Add(new Dictionary<string, object?>
                {
                    ["tick"] = eventTick,
                    ["type"] = item.GetProperty("type").GetString(),
                    ["source"] = item.GetProperty("source").GetString()
                });
            }
            if (eventList.GetArrayLength() > 0)
            {
                lastEventTick = Math.Max(
                    lastEventTick,
                    eventList[eventList.GetArrayLength() - 1].GetProperty("tick").GetInt32());
            }

            // The frame round-trips through debug/snapshot: the panel renders
            // from a restored copy and never holds the live world.
            var snapshotResult = Call("debug/snapshot", "{}");
            var renderWorld = game.CreateWorld();
            HeadlessSession.FromSnapshot(
                renderWorld,
                game.CreateSchedule(),
                SnapshotSerializer.FromJson(snapshotResult.GetProperty("snapshot").GetRawText()),
                new InputScript());
            var drawList = game.ExtractFrame(renderWorld, observeAssets.Textures, observeAssets.Fonts);
            var renderer = new SoftwareRenderer(drawList.Width, drawList.Height, observeAssets.Textures);
            renderer.Submit(drawList);

            if (json)
            {
                panels.Add(new Dictionary<string, object?>
                {
                    ["tick"] = tick,
                    ["summary"] = summary,
                    ["events"] = freshEvents
                });
            }
            else
            {
                Console.WriteLine();
                Console.Write(TextFrame.Compose(
                    renderer.Pixels.ToArray(), drawList.Width, drawList.Height, columns, ansi));
                Console.WriteLine(summary);
                foreach (var fresh in freshEvents)
                {
                    var entry = (Dictionary<string, object?>)fresh!;
                    Console.WriteLine($"  [{entry["tick"]}] {entry["type"]} {entry["source"]}");
                }
            }

            if (delayMs > 0) Thread.Sleep(delayMs);
            if (target >= ticks) break;
            target = Math.Min(target + every, ticks);
        }

        if (json)
        {
            WriteJson(new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["game"] = game.Id,
                ["seed"] = seed,
                ["ticks"] = ticks,
                ["every"] = every,
                ["panels"] = panels,
                ["finalHash"] = finalHash
            });
        }
        else
        {
            Console.WriteLine("final: " + finalSummary);
        }

        return 0;
    }

    private static void PrintObserveHelp()
    {
        Console.WriteLine("usage: niantu observe [--game id] [--seed n] [--ticks n] [--every n]");
        Console.WriteLine("                       [--columns n] [--ansi] [--delay ms] [--json]");
        Console.WriteLine();
        Console.WriteLine("  Read-only observation panel: frames as text art, the one-line summary and");
        Console.WriteLine("  fresh events, printed as the run advances. A client of the debug protocol");
        Console.WriteLine("  (debug/start/continue/events/snapshot) -- it never touches simulation");
        Console.WriteLine("  state and produces the same hash as `run`.");
        Console.WriteLine();
        Console.WriteLine("  --every N     panel interval in ticks (default 30)");
        Console.WriteLine("  --columns N   text frame width in characters (default 80)");
        Console.WriteLine("  --ansi        truecolor frames (plain luminance ramp without it)");
        Console.WriteLine("  --delay ms    pause between panels for live watching");
        Console.WriteLine("  --json        machine output: panels with tick/summary/events + finalHash");
    }

    private static string FormatValue(object? value) =>
        Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";

    private static string Inv(float value) => value.ToString(CultureInfo.InvariantCulture);

    private static int EvalCommand(string[] args, bool jsonRequested)
    {
        string? tasksPath = null;
        string? answersPath = null;
        string? emitBlind = null;
        string? workDir = null;
        var diagnose = false;
        var runs = 3;
        var json = false;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--answers":
                    answersPath = Value(args, ref i, option);
                    break;
                case "--emit-blind":
                    emitBlind = Value(args, ref i, option);
                    break;
                case "--work-dir":
                    workDir = Value(args, ref i, option);
                    break;
                case "--diagnose":
                    diagnose = true;
                    break;
                case "--runs":
                    runs = ParseInt(Value(args, ref i, option), option, minimum: 1);
                    break;
                case "--json":
                    json = true;
                    break;
                case "-h":
                case "--help":
                    PrintEvalHelp();
                    return 0;
                default:
                    if (option.StartsWith("--", StringComparison.Ordinal))
                        throw new CliUsageException($"unknown option '{option}' for 'eval'; use 'niantu help' for usage");
                    if (tasksPath is not null)
                        throw new CliUsageException("eval takes one task file or directory");
                    tasksPath = option;
                    break;
            }
        }

        if (tasksPath is null)
            throw new CliUsageException("eval needs a task file or directory (e.g. niantu eval tasks)");

        if (emitBlind is not null)
        {
            try
            {
                TaskSpec.EmitBlind(tasksPath, emitBlind);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new CliFailure("io_error", exception.Message);
            }

            var outDir = Path.GetFullPath(emitBlind);
            if (json)
            {
                Console.WriteLine(JsonOutput.WriteValue(new Dictionary<string, object?>
                {
                    ["ok"] = true,
                    ["outDir"] = outDir
                }));
            }
            else
            {
                Console.WriteLine($"blind bank written to {outDir}");
                Console.WriteLine("checks stripped of expect values, JSON ASCII-escaped; grade against the original bank with --work-dir");
            }
            return 0;
        }

        if (workDir is not null) TaskSpec.WorkRoot = Path.GetFullPath(workDir);

        IReadOnlyList<TaskSpec> tasks;
        Dictionary<string, JsonElement?>? answers = null;
        try
        {
            tasks = TaskSpec.Load(tasksPath);
            if (answersPath is not null) answers = TaskGrader.LoadAnswers(answersPath);
        }
        catch (InvalidDataException exception)
        {
            throw new CliFailure("invalid_data", exception.Message);
        }

        if (diagnose)
        {
            var diagnosis = TaskGrader.Diagnose(tasks, answers, runs);
            if (jsonRequested || json)
            {
                WriteJson(diagnosis);
                return (bool)diagnosis["ok"]! ? 0 : 1;
            }

            Console.WriteLine($"bank: {diagnosis["tasks"]} tasks over {diagnosis["runs"]} grading runs");
            foreach (var pair in (Dictionary<string, int>)diagnosis["categories"]!)
                Console.WriteLine($"  {pair.Key}: {pair.Value}");
            Console.WriteLine("check kinds: " +
                string.Join(", ", ((Dictionary<string, int>)diagnosis["checkTypes"]!)
                    .Select(pair => $"{pair.Key}={pair.Value}")));

            var flaky = (List<object?>)diagnosis["flaky"]!;
            Console.WriteLine(flaky.Count == 0
                ? "stability: no flaky tasks"
                : $"stability: {flaky.Count} flaky task(s)");
            foreach (var entry in flaky)
            {
                var item = (Dictionary<string, object?>)entry!;
                Console.WriteLine($"  FLAKY {item["id"]} pass rate {item["passRate"]}");
            }

            var liveness = (List<object?>)diagnosis["liveness"]!;
            foreach (var entry in liveness)
            {
                var item = (Dictionary<string, object?>)entry!;
                Console.WriteLine($"  LIVENESS {item["id"]}: {item["issue"]}");
            }

            var duplicates = (List<object?>)diagnosis["duplicates"]!;
            foreach (var entry in duplicates)
                Console.WriteLine($"  DUPLICATE {string.Join(" / ", (List<string>)entry!)}");

            Console.WriteLine((bool)diagnosis["ok"]!
                ? "bank health: ok"
                : "bank health: review the findings above");
            return (bool)diagnosis["ok"]! ? 0 : 1;
        }

        var result = TaskGrader.Grade(tasks, answers);
        if (jsonRequested || json)
        {
            WriteJson(result);
        }
        else
        {
            foreach (var entry in (List<object?>)result["results"]!)
            {
                var item = (Dictionary<string, object?>)entry!;
                Console.WriteLine($"{item["status"]!.ToString()!.ToUpperInvariant(),-11} {item["id"]}");
                if (item.TryGetValue("message", out var message) && message is not null)
                    Console.WriteLine($"            {message}");
            }
            Console.WriteLine();
            Console.WriteLine($"{result["passed"]}/{result["total"]} tasks passed" +
                              $", {result["failed"]} failed, {result["unanswered"]} unanswered, {result["errors"]} errors");
        }

        return (bool)result["ok"]! ? 0 : 1;
    }

    private static Scenario LoadScenario(string path)
    {
        try
        {
            return Scenario.Load(path);
        }
        catch (InvalidDataException exception)
        {
            throw new CliFailure("invalid_data", exception.Message);
        }
    }

    private static int EventsCommand(string[] args, bool jsonRequested)
    {
        string? eventsPath = null;
        string? typeFilter = null;
        string? sourceFilter = null;
        var tickFrom = 0;
        var tickTo = int.MaxValue;
        var limit = 0;
        var timeline = false;
        var json = jsonRequested;

        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            switch (option)
            {
                case "--json":
                    json = true;
                    break;
                case "--type":
                    typeFilter = Value(args, ref i, option);
                    break;
                case "--source":
                    sourceFilter = Value(args, ref i, option);
                    break;
                case "--tick-from":
                    tickFrom = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--tick-to":
                    tickTo = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--limit":
                    limit = ParseInt(Value(args, ref i, option), option, minimum: 0);
                    break;
                case "--timeline":
                    timeline = true;
                    break;
                case "--help" or "-h":
                    PrintEventsHelp();
                    return 0;
                default:
                    if (option.StartsWith('-'))
                        throw new CliUsageException(
                            $"unknown option '{option}' for 'events'; use 'niantu help' for usage");
                    if (eventsPath is not null)
                        throw new CliUsageException("events accepts exactly one events file");
                    eventsPath = option;
                    break;
            }
        }

        if (eventsPath is null)
            throw new CliUsageException("events requires an events file: niantu events <file> [--json]");

        var log = LoadEventLog(eventsPath);
        var hashMatches = string.Equals(EventLogFile.ComputeHash(log.Events), log.Hash, StringComparison.Ordinal);

        var matched = new List<SimEvent>();
        foreach (var simEvent in log.Events)
        {
            if (typeFilter is not null && !string.Equals(simEvent.Type, typeFilter, StringComparison.Ordinal)) continue;
            if (sourceFilter is not null && !string.Equals(simEvent.Source, sourceFilter, StringComparison.Ordinal)) continue;
            if (simEvent.Tick < tickFrom || simEvent.Tick > tickTo) continue;
            matched.Add(simEvent);
        }
        var listed = limit > 0 && matched.Count > limit ? matched.GetRange(0, limit) : matched;

        // --timeline: regroup the matched events into causal chains
        // (causedBy -> children) instead of a flat tick list. The chain tree
        // explains "why" without touching simulation state.
        var timelineRoots = new List<SimEvent>();
        var timelineChildren = new Dictionary<long, List<SimEvent>>();
        if (timeline)
        {
            var byId = new Dictionary<long, SimEvent>();
            foreach (var simEvent in matched) byId[simEvent.Id] = simEvent;
            foreach (var simEvent in matched)
            {
                if (simEvent.CausedBy is { } parent && byId.ContainsKey(parent))
                {
                    if (!timelineChildren.TryGetValue(parent, out var kids))
                        timelineChildren[parent] = kids = new List<SimEvent>();
                    kids.Add(simEvent);
                }
                else
                {
                    timelineRoots.Add(simEvent);
                }
            }
        }

        if (json)
        {
            var output = new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["file"] = eventsPath,
                ["game"] = log.Game,
                ["finalTick"] = log.FinalTick,
                ["eventCount"] = log.EventCount,
                ["droppedCount"] = log.DroppedCount,
                ["hash"] = log.Hash,
                ["hashMatches"] = hashMatches,
                ["byType"] = log.ByType,
                ["bySource"] = log.BySource,
                ["matchedCount"] = matched.Count,
                ["listedCount"] = listed.Count
            };
            if (timeline)
            {
                output["timeline"] = timelineRoots
                    .Select(root => TimelineNode(root, timelineChildren))
                    .ToList();
            }
            else
            {
                output["events"] = listed.Select(DescribeEvent).ToList();
            }
            WriteJson(output);
        }
        else
        {
            Console.WriteLine($"events: {log.EventCount} events up to tick {log.FinalTick} (dropped by capacity: {log.DroppedCount})");
            Console.WriteLine($"hash: {log.Hash} {(hashMatches ? "(matches content)" : "(DOES NOT match content)")}");
            foreach (var pair in log.ByType)
                Console.WriteLine($"  {pair.Key}: {pair.Value}");
            if (timeline)
            {
                Console.WriteLine($"timeline: {timelineRoots.Count} causal chains over {matched.Count} matching events");
                foreach (var root in timelineRoots)
                    PrintTimelineNode(root, timelineChildren, 1);
            }
            else
            {
                Console.WriteLine($"listed {listed.Count} of {matched.Count} matching events");
            }
        }

        return 0;
    }

    private static Dictionary<string, object?> TimelineNode(
        SimEvent simEvent,
        Dictionary<long, List<SimEvent>> children)
    {
        var node = DescribeEvent(simEvent)!;
        node["children"] = children.TryGetValue(simEvent.Id, out var kids)
            ? kids.Select(kid => TimelineNode(kid, children)).ToList()
            : new List<object?>();
        return node;
    }

    private static void PrintTimelineNode(
        SimEvent simEvent,
        Dictionary<long, List<SimEvent>> children,
        int depth)
    {
        Console.WriteLine(new string(' ', depth * 2) +
            $"[{simEvent.Tick}] {simEvent.Type} {simEvent.Source}");
        if (children.TryGetValue(simEvent.Id, out var kids))
        {
            foreach (var kid in kids)
                PrintTimelineNode(kid, children, depth + 1);
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Niantu (粘土引擎) " + Version + " - deterministic headless-first 2D game engine");
        Console.WriteLine("（名字来自小时候玩粘土：先捏起来、能玩、能查清楚为什么坏。）");
        Console.WriteLine();
        Console.WriteLine("usage: niantu <command> [options]");
        Console.WriteLine();
        Console.WriteLine("commands:");
        Console.WriteLine("  run       run the built-in demo game headless and print a summary or JSON");
        Console.WriteLine("  replay    rerun a recorded replay file and verify its final state hash");
        Console.WriteLine("  events    reload a persisted event log and print aggregates / filtered events");
        Console.WriteLine("  describe  list components, fields, resources, systems and actions");
        Console.WriteLine("  eval      grade agent evaluation tasks against the current build");
        Console.WriteLine("  new-game  scaffold a new game (in-repo registry entry, or --external standalone project)");
        Console.WriteLine("  observe   read-only observation panel (frame/state/events via the debug protocol)");
        Console.WriteLine("  help      show this text");
        Console.WriteLine();
        Console.WriteLine("Global/agent conventions:");
        Console.WriteLine("  --json            machine-readable output on stdout (errors too; exit codes still apply)");
        Console.WriteLine("  exit codes: 0 ok, 1 runtime/data error, 2 usage error, 3 replay/event-log mismatch");
        Console.WriteLine();
        Console.WriteLine("examples:");
        Console.WriteLine("  niantu describe --json");
        Console.WriteLine("  niantu run --ticks 200 --seed 42 --json");
        Console.WriteLine("  niantu run --ticks 500 --input examples\\inputs.json --record out\\run.replay.json --json");
        Console.WriteLine("  niantu run --ticks 500 --stop-when \"player.Health.Hp<=0\" --why-died --json");
        Console.WriteLine("  niantu run --ticks 200 --shot out\\frame.png --what-at 44,94 --why-not-visible ghost --json");
        Console.WriteLine("  niantu replay out\\run.replay.json --json");
        Console.WriteLine("  niantu run --ticks 200 --events-out out\\events.json --json");
        Console.WriteLine("  niantu events out\\events.json --type gem.collected --json");
        Console.WriteLine("  niantu run --ticks 200 --snapshot-out out\\snap.json --json");
        Console.WriteLine("  niantu run --from-snapshot out\\snap.json --ticks 300 --json");
        Console.WriteLine("  niantu eval tasks --answers tasks\\answers.sample.json --json");
        Console.WriteLine();
        PrintRunHelp();
    }

    private static void PrintEvalHelp()
    {
        Console.WriteLine("usage: niantu eval <tasks.json | tasks-dir> [--answers FILE] [--emit-blind DIR] [--work-dir DIR] [--diagnose] [--runs N] [--json]");
        Console.WriteLine();
        Console.WriteLine("  Grades agent evaluation tasks against the current build.");
        Console.WriteLine("  Answer tasks compare submitted answers with the expected value;");
        Console.WriteLine("  behaviour tasks run the game and assert on the result;");
        Console.WriteLine("  session tasks grade a submitted debugging transcript (tool coverage,");
        Console.WriteLine("  call order, call budget, final result fields).");
        Console.WriteLine();
        Console.WriteLine("  --answers FILE        answers JSON: { \"answers\": { \"task-id\": value } }");
        Console.WriteLine("  --emit-blind DIR      write an agent-facing bank copy: checks stripped of");
        Console.WriteLine("                        expect values, prompts ASCII-escaped; the answer key");
        Console.WriteLine("                        and sample answers are not exported");
        Console.WriteLine("  --work-dir DIR        grade against the original bank but resolve scenarios/");
        Console.WriteLine("                        fixtures from DIR first (the agent's edited work files)");
        Console.WriteLine("  --diagnose            bank health report instead of grading: stability");
        Console.WriteLine("                        (per-task pass rate over --runs grading runs),");
        Console.WriteLine("                        dead checks and near-duplicate tasks");
        Console.WriteLine("  --runs N              grading runs for --diagnose (default 3)");
        Console.WriteLine("  --json                single-line JSON with per-task results");
        Console.WriteLine();
        Console.WriteLine("  exit codes: 0 all tasks passed (or bank healthy with --diagnose), 1 otherwise");
    }

    private static void PrintEventsHelp()
    {
        Console.WriteLine("usage: niantu events <file> [--type T] [--source S] [--tick-from N] [--tick-to N] [--limit N] [--timeline] [--json]");
        Console.WriteLine();
        Console.WriteLine("  Reloads a persisted event log (written by `run --events-out`) and prints");
        Console.WriteLine("  its aggregates: counts per type/source, content hash validity and a");
        Console.WriteLine("  filtered event listing. The log hash is FNV-1a over the canonical events");
        Console.WriteLine("  JSON, so equal runs carry equal hashes.");
        Console.WriteLine();
        Console.WriteLine("  --type T / --source S   keep events with this exact type/source");
        Console.WriteLine("  --tick-from N / --tick-to N  keep events in this inclusive tick range");
        Console.WriteLine("  --limit N               list at most N events (0 = all)");
        Console.WriteLine("  --timeline              regroup matching events into causal chains");
        Console.WriteLine("                          (causedBy links) instead of a flat tick list");
        Console.WriteLine("  --json                  single-line JSON with aggregates and events");
        Console.WriteLine();
        Console.WriteLine("  exit codes: 0 ok, 1 invalid events file, 2 usage error");
    }

    private static void PrintRunHelp()
    {
        Console.WriteLine("run options:");
        Console.WriteLine("  --ticks N              absolute tick to stop at (default 120; with --from-snapshot, ticks continue to N)");
        Console.WriteLine("  --seed N               unsigned 64-bit seed (default 42; ignored with --from-snapshot)");
        Console.WriteLine("  --input FILE           input script JSON ({ \"events\": [{ \"tick\": T, \"action\": \"...\", \"down\": true }] })");
        Console.WriteLine("  --stop-when EXPR       stop after the first tick where a comparison holds");
        Console.WriteLine("                         terms: entity.Component.field or a resource name, ops: < <= > >= == !=");
        Console.WriteLine("                         join terms with &&; examples: \"player.Health.Hp <= 0\", \"score >= 1\"");
        Console.WriteLine("  --stop-on-event TYPE   event breakpoint: stop after the first tick emitting this event");
        Console.WriteLine("                         optionally TYPE@SOURCE to filter the emitting entity");
        Console.WriteLine("  --get PATH             read a value at the final tick: entity.Component.field or a resource name (repeatable)");
        Console.WriteLine("  --why-died             explain the latest player death via the causal event chain");
        Console.WriteLine("  --why-not-visible NAME give the draw-list reason an entity was not drawn (or its bounds if drawn)");
        Console.WriteLine("                         repeatable; NAME 'all' reports every named entity");
        Console.WriteLine("  --shot FILE.png        rasterize the final draw list with the software reference renderer");
        Console.WriteLine("  --shot-scale N         integer upscale factor for --shot PNG output (1..16, nearest neighbour)");
        Console.WriteLine("  --what-at X,Y          entity under a viewport pixel (uses the software renderer id buffer)");
        Console.WriteLine("  --snapshot-out FILE    write the final deterministic state snapshot JSON");
        Console.WriteLine("  --from-snapshot FILE   start from a snapshot instead of the initial scenario");
        Console.WriteLine("  --scenario FILE       start from a scenario file (initial state + system list)");
        Console.WriteLine("  --record FILE          write a replay JSON (inputs + expected final hash + optional checkpoints)");
        Console.WriteLine("  --checkpoints N        capture a checkpoint snapshot every N ticks into the replay (0 = none)");
        Console.WriteLine("  --events-out FILE      write the event log (canonical JSON + FNV hash + aggregates)");
        Console.WriteLine("  --events-in FILE       verify this run's events against a persisted log (exit 3 on mismatch)");
        Console.WriteLine("  --trace                include the full event log in JSON / print it in text mode");
        Console.WriteLine("  --json                 machine-readable output");
    }

    private static void PrintReplayHelp()
    {
        Console.WriteLine("usage: niantu replay <replay.json> [--json] [--shot FILE.png] [--shot-scale N] [--get PATH]...");
        Console.WriteLine("                                [--why-not-visible NAME] [--trace]");
    }
}
