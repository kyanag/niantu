using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Assets;
using Niantu.Core;
using Niantu.Games;
using Niantu.Headless;
using Niantu.Input;
using Niantu.Platform.SDL3;

namespace Niantu.Play;

/// <summary>
/// Public windowed entry (docs/migration-plan.md slice 3): SDL3 window +
/// keyboard actions + fixed tick loop, callable from any exe. Hosts own
/// their main() and hand their games here -- `PlayHost.Run(args, new MyGame())`.
/// Every live input is recorded at the tick where it takes effect,
/// so the session can be written out as a replay file and verified headlessly
/// with `niantu replay` (same final hash).
/// </summary>
public static class PlayHost
{
    private const double TicksPerSecond = 60.0;

    public static int Run(string[] args, params IGame[] games)
    {
        var jsonRequested = Array.IndexOf(args, "--json") >= 0;
        try
        {
            RegisterGames(games);
            return RunSession(args, jsonRequested);
        }
        catch (PlayUsageException exception)
        {
            EmitError(jsonRequested, "usage", exception.Message);
            return 2;
        }
        catch (Exception exception)
        {
            EmitError(jsonRequested, "runtime_error", exception.Message);
            return 1;
        }
    }

    /// <summary>
    /// Registers the games this host entry was given ahead of the built-in
    /// ones (registration order = priority, first registered = default);
    /// duplicate ids fail fast as usage errors.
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
                throw new PlayUsageException(exception.Message);
            }
        }
    }

    private static int RunSession(string[] args, bool jsonRequested)
    {
        var seed = 42UL;
        int? untilTick = null;
        string? recordPath = null;
        var checkpointEvery = 0;
        string? snapshotPath = null;
        string? mapPath = null;
        var scale = 3;
        var vsync = true;
        var turbo = false;
        var hidden = false;
        var headless = false;
        var audioCheck = false;
        var gamepadCheck = false;
        var inputCheck = false;
        string? gameId = null;
        string? title = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    PrintHelp();
                    return 0;
                case "--json":
                    break;
                case "--game":
                    gameId = Value(args, ref i, "--game");
                    break;
                case "--seed":
                    seed = ParseUlong(Value(args, ref i, "--seed"), "--seed");
                    break;
                case "--ticks":
                    untilTick = ParseInt(Value(args, ref i, "--ticks"), "--ticks", 1);
                    break;
                case "--record":
                    recordPath = Value(args, ref i, "--record");
                    break;
                case "--checkpoints":
                    checkpointEvery = ParseInt(Value(args, ref i, "--checkpoints"), "--checkpoints", 0);
                    break;
                case "--snapshot-out":
                    snapshotPath = Value(args, ref i, "--snapshot-out");
                    break;
                case "--map":
                    mapPath = Value(args, ref i, "--map");
                    break;
                case "--scale":
                    scale = ParseInt(Value(args, ref i, "--scale"), "--scale", 1);
                    break;
                case "--title":
                    title = Value(args, ref i, "--title");
                    break;
                case "--no-vsync":
                    vsync = false;
                    break;
                case "--turbo":
                    turbo = true;
                    break;
                case "--hidden":
                    hidden = true;
                    break;
                case "--headless":
                    headless = true;
                    hidden = true;
                    break;
                case "--audio-check":
                    audioCheck = true;
                    break;
                case "--gamepad-check":
                    gamepadCheck = true;
                    break;
                case "--input-check":
                    inputCheck = true;
                    break;
                default:
                    throw new PlayUsageException($"unknown option '{args[i]}'; run with --help");
            }
        }

        var actions = LoadActionMap(mapPath);
        if (inputCheck) actions = InputCheckMap();

        var game = gameId is null ? GameCatalog.Default : GameCatalog.Find(gameId);
        title ??= "niantu: " + game.Id;

        var world = game.CreateWorld();
        game.Populate(world);
        var recorder = new InputRecorder();
        var session = new HeadlessSession(world, game.CreateSchedule(), recorder.Script, startTick: 0, seed: seed);

        // Some CI runners pre-set SDL_VIDEODRIVER to an empty string; only a
        // non-empty override should suppress the window-free dummy driver.
        if (headless && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SDL_VIDEODRIVER")))
            Environment.SetEnvironmentVariable("SDL_VIDEODRIVER", "dummy");

        using var platform = Sdl3Platform.Create(new Sdl3PlatformOptions
        {
            Title = title,
            LogicalWidth = game.ViewportWidth,
            LogicalHeight = game.ViewportHeight,
            WindowScale = scale,
            VSync = vsync,
            Hidden = hidden,
            Actions = actions
        });

        // Host assets mount from the working directory, like audio/: texture
        // images under `textures/`, atlas fonts under `fonts/`.
        var textures = new TextureStore();
        var fonts = new FontStore();
        TextureLoader.LoadDir("textures", textures);
        FontLoader.LoadDir("fonts", fonts, textures);

        Sdl3Renderer? renderer = null;
        if (!headless)
        {
            try
            {
                renderer = platform.CreateRenderer(new Sdl3RendererOptions { Textures = textures });
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"warning: renderer unavailable ({exception.Message}); running without frames");
            }
        }

        // Hardware verification modes (see docs/design.md §7): play the cue
        // assets for listening checks, or visualise mapped actions for pad
        // feel checks. Neither runs the simulation.
        if (audioCheck) return RunAudioCheck(platform);
        if (gamepadCheck)
        {
            if (renderer is null)
                throw new PlayUsageException("--gamepad-check needs a window (do not combine with --headless)");
            return RunGamepadCheck(platform, renderer);
        }
        if (inputCheck)
        {
            if (renderer is null)
                throw new PlayUsageException("--input-check needs a window (do not combine with --headless)");
            return RunInputCheck(platform, renderer);
        }

        try
        {
            var checkpoints = new List<ReplayCheckpoint>();
            var stopReason = RunLoop(platform, game, session, recorder, renderer, textures, fonts, untilTick, turbo, checkpointEvery, checkpoints);

            var snapshot = session.ExportSnapshot();
            var finalHash = SnapshotSerializer.HashHex(snapshot);

            if (recordPath is not null)
            {
                var recorded = recorder.Script.UpToTick(session.Tick);
                var replay = new ReplayFile
                {
                    Game = game.Id,
                    Seed = seed,
                    StartTick = 0,
                    FinalTick = session.Tick,
                    FinalHash = finalHash,
                    Inputs = recorded.Events,
                    PointerInputs = recorded.PointerEvents,
                    AnalogInputs = recorded.AnalogEvents,
                    TouchInputs = recorded.TouchEvents,
                    Checkpoints = checkpoints
                };
                WriteTextFile(recordPath, replay.ToJson());
            }

            if (snapshotPath is not null)
                WriteTextFile(snapshotPath, SnapshotSerializer.ToJson(snapshot));

            WriteSummary(jsonRequested, game, session, world, seed, finalHash, stopReason, renderer, recordPath, snapshotPath);
            return 0;
        }
        finally
        {
            renderer?.Dispose();
        }
    }

    /// <summary>
    /// Listening check: plays the shipped cue assets in a fixed order through
    /// the real decode pipeline (loading, streaming, gain), 900ms apart, then
    /// mixes the same cue across WAV/OGG/MP3 so the three decoders can be
    /// compared by ear.
    /// </summary>
    private static int RunAudioCheck(IPlatform platform)
    {
        Console.WriteLine("audio check: playing three cues 900ms apart through the real decode pipeline.");
        var cues = new (string Cue, string Expect)[]
        {
            ("gem.collected", "bright two-note chime"),
            ("hit", "short low thud"),
            ("die", "descending fall")
        };

        foreach (var (cue, expect) in cues)
        {
            Console.WriteLine($"  cue '{cue}' -> expect: {expect}");
            platform.Audio.Play(cue);
            Thread.Sleep(900);
        }

        Console.WriteLine("format comparison: the same 'hit' cue through WAV, OGG and MP3, 900ms apart.");
        Console.WriteLine("  expect: three near-identical thuds (lossy formats may sound slightly softer).");
        foreach (var cue in new[] { "hit.wav", "hit.ogg", "hit.mp3" })
        {
            Console.WriteLine($"  cue '{cue}'");
            platform.Audio.Play(cue);
            Thread.Sleep(900);
        }

        Console.WriteLine("music mixing: looping 'die.ogg' as a bed while 'hit' cues play over it.");
        Console.WriteLine("  expect: both voices audible at the same time, the bed loops seamlessly, then stops cleanly.");
        platform.Audio.PlayMusic("die.ogg", volume: 0.5f, loop: true);
        for (var i = 0; i < 3; i++)
        {
            Thread.Sleep(700);
            platform.Audio.Pump();
            platform.Audio.Play("hit", volume: 0.9f);
        }
        Thread.Sleep(700);
        platform.Audio.StopMusic();

        if (platform.Audio is Sdl3Audio sdlAudio && sdlAudio.Misses.Count > 0)
        {
            Console.Error.WriteLine(
                $"warning: missing audio assets for: {string.Join(", ", sdlAudio.Misses)} " +
                "(expected audio/<cue>.(wav|ogg|mp3) next to the working directory)");
            return 1;
        }

        Console.WriteLine("audio check done: confirm you heard all cues in order, the three formats and the music mix.");
        return 0;
    }

    /// <summary>
    /// Gamepad feel check: prints every mapped action transition and lights
    /// the held actions up in the window, so pad, stick and keyboard can be
    /// verified against the ActionMap (including axis hysteresis: wiggling a
    /// stick near the edge must not flap the action on/off).
    /// </summary>
    private static int RunGamepadCheck(Sdl3Platform platform, Sdl3Renderer renderer)
    {
        Console.WriteLine("gamepad check: press pad buttons/dpad/stick and keyboard keys.");
        Console.WriteLine("  every mapped action transition prints here and lights up in the window.");
        Console.WriteLine("  hysteresis: wiggle a stick near its edge - the action must NOT flap on/off.");
        Console.WriteLine("  Esc quits.");

        var held = new SortedSet<string>(StringComparer.Ordinal);
        var entity = 0;
        while (true)
        {
            var input = platform.PumpEvents();
            if (input.QuitRequested) break;

            foreach (var transition in input.Transitions)
            {
                if (transition.Down) held.Add(transition.Action);
                else held.Remove(transition.Action);
                Console.WriteLine(
                    $"{DateTime.Now:HH:mm:ss.fff}  {transition.Action,-12} {(transition.Down ? "DOWN" : "UP")}");
            }

            var texts = new List<TextCommand>
            {
                new(++entity, "hint", "press pad/keys - esc quits", new RectF(4f, 4f, 240f, 8f), 0x88AACCFFu, 1f, 1)
            };
            var y = 18;
            foreach (var action in held)
            {
                texts.Add(new TextCommand(++entity, "held", action, new RectF(8f, y, 240f, 8f), 0x00FF00FFu, 1f, 1));
                y += 10;
            }

            renderer.Submit(new DrawList(
                CheckViewportWidth,
                CheckViewportHeight,
                Array.Empty<DrawCommand>(),
                Array.Empty<NotDrawn>(),
                texts));
            renderer.Present();
            Thread.Sleep(16);
        }

        Console.WriteLine("gamepad check done.");
        return 0;
    }

    /// <summary>
    /// Logical size for the input-check overlays (no game is running there,
    /// so the standard viewport is all they need).
    /// </summary>
    private const int CheckViewportWidth = 320;
    private const int CheckViewportHeight = 180;

    /// <summary>
    /// Full input-channel check map: movement touch regions, swipe pulses and
    /// analog channels on top of the default keyboard/gamepad bindings.
    /// </summary>
    private static ActionMap InputCheckMap()
    {
        var map = ActionMap.Default();
        map.BindTouch(0, 0, 80, 180, "move.left");
        map.BindTouch(240, 0, 80, 180, "move.right");
        map.BindTouch(80, 0, 160, 45, "move.up");
        map.BindTouch(80, 135, 160, 45, "move.down");
        map.BindSwipe("left", "swipe.left");
        map.BindSwipe("right", "swipe.right");
        map.BindSwipe("up", "swipe.up");
        map.BindSwipe("down", "swipe.down");
        map.BindAnalog("stick.x", "leftx", "signed");
        map.BindAnalog("stick.y", "lefty", "signed");
        map.BindAnalog("trigger", "righttrigger", "unsigned");
        map.BindDoubleClick("left", "debug.doubleclick");
        map.BindChord("A", "debug.chord", "Left Ctrl");
        map.Bind("C", "debug.capture");
        map.Bind("T", "debug.text");
        return map;
    }

    /// <summary>
    /// Input hardening check: visualises every channel (regions, swipes,
    /// pointer, analogs, keys/pad) in the window and prints its transitions.
    /// Mouse verifies regions/swipes/pointer; a pad adds analog bars; a touch
    /// screen adds true multi-touch.
    /// </summary>
    private static int RunInputCheck(Sdl3Platform platform, Sdl3Renderer renderer)
    {
        Console.WriteLine("input check: every channel lights up in the window and prints here.");
        Console.WriteLine("  regions : hold the mouse in a coloured band -> move.* holds");
        Console.WriteLine("  swipes  : press, drag 24px+, release -> swipe.* one-tick pulse");
        Console.WriteLine("  pointer : the crosshair and coordinates follow the mouse");
        Console.WriteLine("  analogs : left stick / right trigger -> bars (pad needed)");
        Console.WriteLine("  rumble  : press any gamepad button -> that pad pulses (pad needed)");
        Console.WriteLine("  double  : double-click -> debug.doubleclick one-tick pulse");
        Console.WriteLine("  chords  : hold Left Ctrl + A -> debug.chord holds");
        Console.WriteLine("  capture : C -> cursor captured, motion prints dx/dy (C again frees)");
        Console.WriteLine("  text    : T -> type or use IME -> composed text prints here");
        Console.WriteLine("  echo    : hold a key -> the repeat shows as ECHO");
        Console.WriteLine("  keys    : WASD/arrows -> move.*; multi-touch needs a touch screen");
        Console.WriteLine("  Esc quits.");

        var held = new SortedSet<string>(StringComparer.Ordinal);
        var analogs = new SortedDictionary<string, byte>(StringComparer.Ordinal);
        var capture = false;
        var textInput = false;
        PointerSample? cursor = null;
        var pulse = "";
        var pulseAt = DateTime.MinValue;
        var entity = 0;
        while (true)
        {
            var frame = platform.PumpEvents();
            if (frame.QuitRequested) break;

            foreach (var transition in frame.Transitions)
            {
                if (transition.Down) held.Add(transition.Action);
                else held.Remove(transition.Action);
                var slot = transition.Player == 0 ? "" : $"p{transition.Player}:";
                var state = transition.Echo ? "ECHO" : transition.Down ? "DOWN" : "UP";
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {slot}{transition.Action,-12} {state}");

                // A gamepad button press pulses that pad's rumble motors: the
                // haptics channel is verified by feel (device checklist §1).
                if (transition.Down && transition.Player != 0)
                    platform.Haptics.Rumble(transition.Player, 0.4f, 0.8f, 120);

                // Debug toggles: capture (mouse-look) and OS text input.
                if (transition.Down && transition.Action == "debug.capture")
                {
                    capture = !capture;
                    platform.SetMouseCapture(capture);
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  CAPTURE     {(capture ? "on" : "off")}");
                }
                if (transition.Down && transition.Action == "debug.text")
                {
                    textInput = !textInput;
                    platform.SetTextInput(textInput);
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  TEXT INPUT  {(textInput ? "on" : "off")}");
                }
            }

            foreach (var strength in frame.StrengthChanges)
            {
                var slot = strength.Player == 0 ? "" : $"p{strength.Player}:";
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {slot}STRENGTH   {strength.Action} = {strength.Value}");
            }

            if (frame.RelativeDx != 0 || frame.RelativeDy != 0)
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  RELATIVE    dx={frame.RelativeDx} dy={frame.RelativeDy}");
            if (frame.Text.Length > 0)
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  TEXT        \"{frame.Text}\"");
            foreach (var swipe in frame.SwipePulses)
            {
                pulse = swipe;
                pulseAt = DateTime.Now;
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  PULSE {swipe}");
            }
            foreach (var change in frame.AnalogChanges)
            {
                analogs[change.Channel] = change.Value;
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  ANALOG {change.Channel} = {change.Value}");
            }
            if (frame.Pointer is { } sample) cursor = sample;

            var commands = new List<DrawCommand>
            {
                new(1, "band", 0, new RectF(0f, 0f, 80f, 180f), 0x3060FF40u, 0.6f),
                new(2, "band", 0, new RectF(240f, 0f, 80f, 180f), 0x30FF6040u, 0.6f),
                new(3, "band", 0, new RectF(80f, 0f, 160f, 45f), 0x3040A0FFu, 0.6f),
                new(4, "band", 0, new RectF(80f, 135f, 160f, 45f), 0x30FFD040u, 0.6f)
            };

            var texts = new List<TextCommand>
            {
                new(++entity, "hint", "hold bands - flick to swipe - esc quits", new RectF(4f, 4f, 300f, 8f), 0x88AACCFFu, 1f, 1)
            };

            if (cursor is { } pointer)
            {
                commands.Add(new(++entity, "cursor", 0, new RectF(pointer.X - 3f, pointer.Y, 7f, 1f), 0xFFFFFFFFu, 1f));
                commands.Add(new(++entity, "cursor", 0, new RectF(pointer.X, pointer.Y - 3f, 1f, 7f), 0xFFFFFFFFu, 1f));
                texts.Add(new(++entity, "ptr", $"pointer {pointer.X},{pointer.Y} {(pointer.Down ? "DOWN" : "up")}",
                    new RectF(4f, 16f, 200f, 8f), 0xFFFFFFFFu, 1f, 1));
            }

            if (pulse.Length > 0 && (DateTime.Now - pulseAt).TotalMilliseconds < 600)
                texts.Add(new(++entity, "pulse", $"PULSE {pulse}", new RectF(4f, 28f, 200f, 8f), 0xFFD24AFFu, 1f, 1));

            var y = 44;
            foreach (var action in held)
            {
                texts.Add(new(++entity, "held", action, new RectF(8f, y, 200f, 8f), 0x00FF00FFu, 1f, 1));
                y += 10;
            }

            var barY = 100;
            foreach (var pair in analogs)
            {
                commands.Add(new(++entity, "bar-bg", 0, new RectF(8f, barY, 102f, 6f), 0x404040FFu, 1f));
                commands.Add(new(++entity, "bar", 0, new RectF(9f, barY + 1f, pair.Value * 100f / 255f, 4f), 0x00FF00FFu, 1f));
                texts.Add(new(++entity, "analog", $"{pair.Key} {pair.Value}", new RectF(116f, barY - 1f, 120f, 8f), 0xCCFFCCFFu, 1f, 1));
                barY += 12;
            }

            renderer.Submit(new DrawList(
                CheckViewportWidth,
                CheckViewportHeight,
                commands,
                Array.Empty<NotDrawn>(),
                texts));
            renderer.Present();
            Thread.Sleep(16);
        }

        Console.WriteLine("input check done.");
        return 0;
    }

    private static string RunLoop(
        Sdl3Platform platform,
        IGame game,
        HeadlessSession session,
        InputRecorder recorder,
        Sdl3Renderer? renderer,
        TextureStore? textures,
        FontStore? fonts,
        int? untilTick,
        bool turbo,
        int checkpointEvery,
        List<ReplayCheckpoint> checkpoints)
    {
        var clock = new TickClock(TicksPerSecond);
        var stopwatch = Stopwatch.StartNew();
        var lastSeconds = 0.0;

        while (true)
        {
            var frame = platform.PumpEvents();
            if (frame.QuitRequested) return "quit";

            // Transitions take effect on the next tick the session will step.
            foreach (var transition in frame.Transitions)
                recorder.Record(session.Tick + 1, transition.Player, transition.Action, transition.Down);
            if (frame.Pointer is { } pointer)
                recorder.RecordPointer(session.Tick + 1, pointer.X, pointer.Y, pointer.Down);
            foreach (var touch in frame.TouchChanges)
                recorder.RecordTouch(session.Tick + 1, touch.Id, touch.X, touch.Y, touch.Pressure, touch.Down);

            // Swipe gestures become one-tick action pulses: pressed at the
            // effective tick, released at the next one.
            foreach (var pulse in frame.SwipePulses)
            {
                recorder.Record(session.Tick + 1, pulse, true);
                recorder.Record(session.Tick + 2, pulse, false);
            }
            foreach (var change in frame.AnalogChanges)
                recorder.RecordAnalog(session.Tick + 1, change.Player, change.Channel, change.Value);
            foreach (var strength in frame.StrengthChanges)
                recorder.RecordStrength(session.Tick + 1, strength.Player, strength.Action, strength.Value);
            if (frame.RelativeDx != 0 || frame.RelativeDy != 0)
                recorder.RecordRelative(session.Tick + 1, frame.RelativeDx, frame.RelativeDy);
            if (frame.Text.Length > 0)
                recorder.RecordText(session.Tick + 1, frame.Text);

            var now = stopwatch.Elapsed.TotalSeconds;
            var ticks = turbo ? 1 : clock.Advance(now - lastSeconds);
            lastSeconds = now;

            for (var i = 0; i < ticks; i++)
            {
                session.Step();
                if (checkpointEvery > 0 && session.Tick % checkpointEvery == 0)
                {
                    var checkpointSnapshot = session.ExportSnapshot();
                    checkpoints.Add(new ReplayCheckpoint
                    {
                        Tick = session.Tick,
                        Hash = SnapshotSerializer.HashHex(checkpointSnapshot),
                        Snapshot = SnapshotSerializer.ToJson(checkpointSnapshot)
                    });
                }
                foreach (var cue in session.DrainCues())
                    platform.Audio.Play(cue.Cue, cue.Volume);
                foreach (var command in session.DrainMusic())
                {
                    if (command.Stop) platform.Audio.StopMusic();
                    else platform.Audio.PlayMusic(command.Track, command.Volume, command.Loop);
                }
                foreach (var rumble in session.DrainRumbles())
                {
                    if (rumble.Stop) platform.Haptics.Stop(rumble.Player);
                    else platform.Haptics.Rumble(rumble.Player, rumble.Low, rumble.High, rumble.Milliseconds);
                }
                platform.Audio.Pump();
                if (untilTick is not null && session.Tick >= untilTick) return "tick-limit";
            }

            if (renderer is not null)
            {
                renderer.Submit(game.ExtractFrame(session.World, textures, fonts));
                renderer.Present();
            }
        }
    }

    private static void WriteSummary(
        bool jsonRequested,
        IGame game,
        HeadlessSession session,
        World world,
        ulong seed,
        string finalHash,
        string stopReason,
        Sdl3Renderer? renderer,
        string? recordPath,
        string? snapshotPath)
    {
        var output = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["game"] = game.Id,
            ["seed"] = seed,
            ["finalTick"] = session.Tick,
            ["stopReason"] = stopReason,
            ["finalHash"] = finalHash,
            ["entityCount"] = world.EntityCount,
            ["eventCount"] = session.Events.Events.Count,
            ["renderer"] = renderer?.Name ?? "none"
        };
        foreach (var pair in game.Summary(world)) output[pair.Key] = pair.Value;
        if (renderer is not null)
        {
            var stats = renderer.LastStats;
            output["renderStats"] = new Dictionary<string, object?>
            {
                ["submitMs"] = Math.Round(stats.SubmitMilliseconds, 3),
                ["gpuMs"] = Math.Round(stats.GpuMilliseconds, 3),
                ["commands"] = stats.Commands,
                ["texturedQuads"] = stats.TexturedQuads,
                ["textRuns"] = stats.TextRuns,
                ["glyphRects"] = stats.GlyphRects,
                ["drawCalls"] = stats.DrawCalls
            };
        }
        if (recordPath is not null) output["record"] = recordPath;
        if (snapshotPath is not null) output["snapshot"] = snapshotPath;

        if (jsonRequested)
        {
            Console.WriteLine(JsonOutput.Write(output));
            return;
        }

        Console.WriteLine($"{game.Id} seed={seed} tick={session.Tick} hash={finalHash} stop={stopReason}");
        Console.WriteLine(string.Join(" ", game.Summary(world).Select(pair => $"{pair.Key}={pair.Value}")) +
            $" entities={output["entityCount"]} events={output["eventCount"]}");
        if (recordPath is not null) Console.WriteLine($"replay written: {recordPath}");
        if (snapshotPath is not null) Console.WriteLine($"snapshot written: {snapshotPath}");
    }

    private static ActionMap LoadActionMap(string? path)
    {
        if (path is null) return ActionMap.Default();
        return ActionMap.FromJson(ReadTextFile(path, "action map"), path);
    }

    private static string Value(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
            throw new PlayUsageException($"{option} needs a value");
        return args[++index];
    }

    private static int ParseInt(string text, string option, int minimum)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < minimum)
            throw new PlayUsageException($"{option} must be an integer >= {minimum} (got '{text}')");
        return value;
    }

    private static ulong ParseUlong(string text, string option)
    {
        if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new PlayUsageException($"{option} must be an unsigned integer (got '{text}')");
        return value;
    }

    private static string ReadTextFile(string path, string kind)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PlayUsageException($"cannot read {kind} '{path}': {exception.Message}");
        }
    }

    private static void WriteTextFile(string path, string text)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, text);
    }

    private static void EmitError(bool json, string code, string message)
    {
        if (json)
        {
            Console.WriteLine(JsonOutput.Write(new Dictionary<string, object?>
            {
                ["ok"] = false,
                ["error"] = new Dictionary<string, object?> { ["code"] = code, ["message"] = message }
            }));
        }
        else
        {
            Console.Error.WriteLine($"error ({code}): {message}");
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            niantu-play: windowed host (SDL3)

            usage: niantu-play [options]

              --game ID           game to play (default: the first registered game)
              --seed N            simulation seed (default 42)
              --ticks N           stop after absolute tick N (default: run until quit)
              --record FILE       write a replay file (verify with `niantu replay`)
              --checkpoints N     capture a checkpoint snapshot every N ticks into
                                  the replay (0 = none)
              --snapshot-out FILE write the final snapshot JSON
              --map FILE          action map JSON (default: arrows + WASD)
              --scale N           window scale factor (default 3)
              --title TEXT        window title
              --no-vsync          disable vsync
              --turbo             one tick per frame (fast, for automation)
              --hidden            create the window hidden
              --headless          no window and no renderer (SDL dummy video driver)
              --audio-check       hardware check: play the three cue assets in order,
                                  compare the same cue across WAV/OGG/MP3 and mix
                                  looped music under live cues
                                  (listening verification; expects audio/<cue>.(wav|ogg|mp3))
              --gamepad-check     hardware check: visualise pad/stick/keyboard action
                                  transitions (feel + hysteresis verification)
              --input-check       hardware check: visualise every input channel
                                  (touch regions, swipe pulses, pointer, analog bars)
              --json              single-line JSON summary
              --help              this help

            keys: arrow keys / WASD move, Esc quits
            """);
    }
}

internal sealed class PlayUsageException : Exception
{
    public PlayUsageException(string message) : base(message) { }
}
