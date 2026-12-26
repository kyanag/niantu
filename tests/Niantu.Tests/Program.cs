using System.Buffers.Binary;
using System.Buffers;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Cli;
using Niantu.Content;
using Niantu.Core;
using Niantu.Debug;
using Niantu.Eval;
using Niantu.Games;
using Niantu.Assets;
using Niantu.Headless;
using Niantu.Input;
using Niantu.Demo;
using Niantu.Generated;
using Niantu.Genres.Platformer;
using Niantu.Platform.SDL3;
using Niantu.Std2D;

namespace Niantu.Tests;

internal static class Program
{
    private static int Main()
    {
        // The stock hosts seed the built-in games at startup
        // (docs/migration-plan.md §7); the shared catalog plays that role for
        // the in-process host tests.
        GameCatalog.RegisterBuiltins(Builtins.Games);

        var tests = new List<(string Name, Action Body)>
        {
            ("determinism: same seed + inputs produce the same hash", Determinism),
            ("snapshot: canonical roundtrip and resume match uninterrupted run", SnapshotRoundtripAndResume),
            ("replay: replay file reproduces hash and catches seed mismatch", ReplayHash),
            ("watch: stops at death; why-died returns causal chain", WatchAndWhyDied),
            ("watch/query: parser, evaluation and helpful errors", WatchAndQuery),
            ("render: draw list reasons, software renderer, id buffer, PNG", Rendering),
            ("input: held-action semantics and validation", InputScriptBehavior),
            ("rng: deterministic stream", RngDeterminism),
            ("schedule: fixed order and duplicate rejection", ScheduleRules),
            ("action map: defaults, rebinding and JSON roundtrip", ActionMapRules),
            ("tick clock: fixed-step accumulator stays locked to the tick rate", TickClockRules),
            ("recording: live key transitions recorded as a script replay identically", RecordingSymmetry),
            ("sdl: key events become actions and renderer output matches the software renderer", SdlRendererParity),
            ("input: gamepad buttons and axes map to actions with hysteresis", GamepadMapping),
            ("canonical: snapshot envelope format and hashes are frozen", CanonicalFormatFrozen),
            ("replay: format keys are frozen", ReplayFormatFrozen),
            ("codecs: generated component codec writes canonical JSON and accesses fields", GeneratedCodecs),
            ("debug session: step/continue/watch/query semantics at tick boundaries", DebugSessionSemantics),
            ("debug protocol: JSON-RPC dispatch, notifications and stable error codes", DebugProtocolRpc),
            ("mcp: initialize, tools/list and tools/call map onto debug methods", McpTools),
            ("crash bundle: snapshot, inputs, events and version in one object", CrashBundleContents),
            ("collision: overlap tests and minimal push vectors", CollisionRules),
            ("collision: one-way platform landing passes rising bodies and rests riders on top", OneWayLanding),
            ("movers: AutoMover codec writes canonical JSON and roundtrips", AutoMoverCodecRoundtrip),
            ("movers: patrol advance, endpoint bounce and implicit rider carry", MoverPatrolAndRiding),
            ("content: loud row validation, id lookup and deterministic table loading", ContentTableLoading),
            ("content: farm and dialogue tables share one pipeline with referential checks", ContentSampleTables),
            ("spatial hash: canonical queries independent of insertion order", SpatialHashRules),
            ("tilemap: tile queries and resource codec roundtrip", TilemapRules),
            ("tilemap: multi-layer composition, per-layer collision and codec roundtrip", TilemapLayersRules),
            ("tiles: multi-layer extraction stacks quads with per-layer atlases", TilemapLayerExtraction),
            ("path: deterministic grid A* finds optimal paths and refuses impossible ones", GridPathfinding),
            ("tiled: csv and base64 layers, atlas rects and objects parse", TiledMapParsing),
            ("tiled: multi-tileset maps bind one tileset per layer and reject mixing", TiledMultiTilesetLayers),
            ("tiles: extraction emits camera-culled tilemap quads with atlas rects", TilemapExtraction),
            ("trig: deterministic degree sin/cos track libm and fold exactly", TrigDeterminism),
            ("rotation: rotated quads cover, hit-test, sample and blend like the fast path", RotatedRasterization),
            ("transforms: extraction passes rotation and flip through, sits out occlusion", RotationExtraction),
            ("camera: extraction shifts bounds and flips offscreen reasons", CameraExtraction),
            ("systems: movement and animation advance deterministically", StdSystems),
            ("tween: easing whitelist, channel tweens and modes advance deterministically", TweenChannels),
            ("tween: state enters the snapshot and identical runs reproduce the hash", TweenDeterminism),
            ("text: bitmap font extraction, rendering and not-drawn reasons", TextRendering),
            ("audio: cues queue per tick, drain into hosts and never touch state", AudioCues),
            ("audio decode: wav variants normalize to s16 and stream", WavDecoding),
            ("audio decode: ogg vorbis streams, rewinds and reports structure", OggDecoding),
            ("audio decode: mp3 streams, rewinds and reports structure", Mp3Decoding),
            ("audio: cue resolution, compressed cues and streaming music", AudioPipelineFormats),
            ("textures: png decode, sprite-sheet extraction and nearest sampling", TexturesAndSheets),
            ("particles: movement, lifetime expiry and animation frame events", ParticlesAndFrameEvents),
            ("golden frames: reference renderer output is frozen against a manifest", GoldenFrames),
            ("render: diagnostics counts and integer shot scaling", RenderDiagnosticsAndScaling),
            ("query: paths cover fields, scalar resources and resource watch terms", ResourceQueries),
            ("input: touch regions, pointer channel and pointer snapshot determinism", InputHardening),
            ("images: bmp/gif/tga pixels and jpeg approx through TextureLoader", ImageFormats),
            ("input: swipe pulses, analog channels and multi-touch regions", InputGesturesAndAnalog),
            ("scenario: file state reproduces the built-in demo run hash", ScenarioLoading),
            ("eval: suite grades answers, behaviour checks and the fix loop", EvalSuite),
            ("debug transport: multi-session routing, breakpoints and TCP serving", DebugTransport),
            ("cli json: run output shapes for why-died, trace, visibility and what-at", CliRunOutputShapes),
            ("cli json: error envelope and stable error codes", CliErrorEnvelope),
            ("cli json: replay verification and mismatch exit codes", CliReplayShapes),
            ("replay: mid-run start, checkpoint verification and full input streams", ReplayMidRunAndCheckpoints),
            ("events: export, import verification and offline aggregate", EventsLogRoundtrip),
            ("games: registry, deterministic runs and the sokoban solve", GameCatalogAndGames),
            ("games: sokoban steps one grid per press with slow auto-repeat", SokobanStepping),
            ("input: player slots, snapshot v2 and the replay player key", PlayerSlots),
            ("input: action strength rides the analog pipeline", ActionStrength),
            ("input: relative motion, text and echo ride the stream", RelativeTextAndEcho),
            ("input: rumble commands queue, drain and never touch state", RumbleCommands),
            ("registry: explicit games register and resolve", GameRegistryRegistration),
            ("registry: explicit games outrank built-ins", GameRegistryPriority),
            ("registry: duplicate ids fail fast within a section", GameRegistryDuplicateIds),
            ("registry: explicit game shadows its built-in twin", GameRegistryTwinShadowing),
            ("registry: first resolve freezes registration", GameRegistryFreezing),
            ("host libraries never reference built-in games", HostLibrariesCarryNoBuiltins),
            ("eval: bank diagnose finds flaky tasks, dead checks and duplicates", EvalBankDiagnose),
            ("textures: dds and ktx compressed containers decode", CompressedTextureDecode),
            ("rendering: occlusion culling preserves pixels and reports Occluded", OcclusionCulling),
            ("rendering: nine-slice expands borders, clamps insets and skips oriented quads", NineSliceGrid),
            ("ui: layout stacks rows, columns and grids", UiLayoutStacks),
            ("ui: hit-testing and focus navigation", UiInteractionPicks),
            ("ui: demo scenario composes panel, buttons and focus", UiDemoScenario),
            ("rendering: y-sort orders the draw list deterministically", YSortOrdering),
            ("text: atlas layout wraps cjk and renders tinted glyphs", AtlasText),
            ("text: cjk sample atlas loads and the demo renders", ChineseTextSample),
            ("input: touch points and pressure reach the sim and survive snapshots", TouchChannel),
            ("math: simulation surface is transcendental-free with locked hashes", MathContract),
            ("debug: frame diff and replay batch tools", FrameDiffAndReplayBatch),
            ("debug: start binds gameId on default and named sessions", StartGameBinding),
            ("eval: blind bank hides answers and work-dir grades edits", BlindBankAndWorkDir),
            ("eval: grading follows ground truth, not the static key", GradingFollowsGroundTruth),
            ("scaffold: new-game writes files and registers the game", GameScaffolding),
            ("scaffold: external mode writes a standalone project skeleton", ExternalGameScaffolding),
            ("scaffold: external mode validates the engine root", ExternalScaffoldEngineRoot),
            ("scaffold: external project-ref mode points at the engine tree", ExternalScaffoldProjectRef),
            ("observe: frame capture and sprite sheet never change the hash", FrameEvidence),
            ("observe: event timeline regroups events into causal chains", EventTimeline),
            ("observe: the debug-protocol panel never changes the hash", ObservePanel),
            ("architecture: layer 1/2/3 taxonomy, example-only game code and host boundaries", LayerBoundaries)
        };

        var passed = 0;
        var skipped = 0;
        foreach (var (name, body) in tests)
        {
            try
            {
                body();
                passed++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (TestSkippedException skip)
            {
                skipped++;
                Console.WriteLine($"SKIP  {name}");
                Console.WriteLine($"      {skip.Message}");
            }
            catch (Exception exception)
            {
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {exception.GetType().Name}: {exception.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine(skipped == 0
            ? $"{passed}/{tests.Count} tests passed"
            : $"{passed}/{tests.Count} tests passed, {skipped} skipped");
        return passed + skipped == tests.Count ? 0 : 1;
    }

    private static void Determinism()
    {
        var script = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 10, Action = "move.right", Down = false },
                new InputEvent { Tick = 20, Action = "move.up", Down = true },
                new InputEvent { Tick = 35, Action = "move.up", Down = false },
                new InputEvent { Tick = 60, Action = "move.left", Down = true },
                new InputEvent { Tick = 130, Action = "move.left", Down = false }
            }
        };

        var first = RunFresh(200, 42, script);
        var second = RunFresh(200, 42, script);

        AssertEqual(first.Result.FinalHash, second.Result.FinalHash, "final hash");
        AssertEqual(
            SnapshotSerializer.ToJson(first.Result.FinalSnapshot),
            SnapshotSerializer.ToJson(second.Result.FinalSnapshot),
            "snapshot JSON");
        AssertEqual(first.Session.Events.Events.Count, second.Session.Events.Events.Count, "event count");
        Assert(first.Session.World.GetResource<int>("score") >= 1, "expected the script to collect at least one gem");
    }

    private static void SnapshotRoundtripAndResume()
    {
        var script = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 10, Action = "move.right", Down = false },
                new InputEvent { Tick = 20, Action = "move.up", Down = true },
                new InputEvent { Tick = 35, Action = "move.up", Down = false },
                new InputEvent { Tick = 60, Action = "move.left", Down = true },
                new InputEvent { Tick = 130, Action = "move.left", Down = false }
            }
        };

        var full = RunFresh(200, 42, script);
        var partial = RunFresh(100, 42, script);

        Assert(partial.Result.FinalSnapshot.HeldActions.Contains("move.left"),
            "test precondition: an action should be held across the snapshot tick");

        var json = SnapshotSerializer.ToJson(partial.Result.FinalSnapshot);
        var reloaded = SnapshotSerializer.FromJson(json);
        AssertEqual(json, SnapshotSerializer.ToJson(reloaded), "snapshot JSON after roundtrip");

        var resumedWorld = DemoGame.CreateWorld();
        var resumedSession = HeadlessSession.FromSnapshot(
            resumedWorld,
            DemoGame.CreateSchedule(),
            reloaded,
            script);
        var resumed = resumedSession.Run(new RunOptions { UntilTick = 200 });

        AssertEqual(full.Result.FinalHash, resumed.FinalHash, "resumed final hash");
        AssertEqual(full.Result.FinalSnapshot.Entities.Count, resumed.FinalSnapshot.Entities.Count, "entity count");
        AssertEqual(
            full.Session.World.GetResource<int>("score"),
            resumedSession.World.GetResource<int>("score"),
            "score resource");
        AssertEqual(100, partial.Result.FinalTick, "partial final tick");
        AssertEqual(200, resumed.FinalTick, "resumed final tick");
    }

    private static void ReplayHash()
    {
        var script = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 10, Action = "move.right", Down = false },
                new InputEvent { Tick = 40, Action = "move.down", Down = true },
                new InputEvent { Tick = 80, Action = "move.down", Down = false }
            }
        };

        var run = RunFresh(150, 7, script);
        var replay = new ReplayFile
        {
            Game = DemoGame.Id,
            Seed = 7,
            FinalTick = 150,
            FinalHash = run.Result.FinalHash,
            Inputs = run.Result.EffectiveInputs.Events
        };

        var parsed = ReplayFile.FromJson(replay.ToJson());
        AssertEqual(DemoGame.Id, parsed.Game, "replay game");
        AssertEqual(7UL, parsed.Seed, "replay seed");

        var replayed = RunFresh(parsed.FinalTick, parsed.Seed, parsed.ToInputScript());
        AssertEqual(parsed.FinalHash, replayed.Result.FinalHash, "replayed hash");

        var wrongSeed = RunFresh(parsed.FinalTick, parsed.Seed + 1, parsed.ToInputScript());
        Assert(wrongSeed.Result.FinalHash != parsed.FinalHash,
            "a different seed should not reproduce the recorded hash");

        AssertThrows<InvalidDataException>(() =>
            ReplayFile.FromJson("{\"game\":\"niantu.demo.slimes\",\"finalTick\":10,\"finalHash\":\"abc\",\"startTick\":5}"));
    }

    private static void WatchAndWhyDied()
    {
        var watch = WatchExpression.Parse("player.Health.Hp <= 0");
        var (session, result) = RunFresh(2000, 42, new InputScript(), watch);

        AssertEqual("watch", result.StopReason, "stop reason");
        AssertEqual(watch.Text, result.StopDetail, "stop detail");
        Assert(result.FinalTick > 0 && result.FinalTick < 2000, "watch should stop before the tick limit");
        AssertEqual(0, (int)session.World.GetPathValue("player.Health.Hp")!, "player hp");

        var chain = DemoGame.WhyDied(session.Events);
        Assert(chain is not null, "expected a death chain");
        AssertEqual(3, chain!.Count, "chain length");
        AssertEqual("contact", chain[0].Type, "chain[0]");
        AssertEqual("damage", chain[1].Type, "chain[1]");
        AssertEqual("died", chain[2].Type, "chain[2]");
        AssertEqual(chain[0].Id, chain[1].CausedBy, "damage parent");
        AssertEqual(chain[1].Id, chain[2].CausedBy, "died parent");
        AssertEqual("player", chain[2].Source, "died source");
    }

    private static void WatchAndQuery()
    {
        var watch = WatchExpression.Parse("player.Health.Hp<=0");
        AssertEqual("player.Health.Hp<=0", watch.Text, "text");

        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        Assert(!watch.Evaluate(world), "not yet dead");
        AssertEqual(10, (int)world.GetPathValue("player.Health.Hp")!, "query hp");
        AssertEqual(2, (int)world.GetPathValue("player.Sprite.Layer")!, "query layer");
        AssertEqual("player", (string)world.GetPathValue("player.Name.Value")!, "query name");

        var player = world.FindByName("player");
        world.Set(player, new Health { Hp = 0, Max = 10, Invuln = 0 });
        Assert(watch.Evaluate(world), "watch should hold at hp 0");

        AssertThrows<FormatException>(() => WatchExpression.Parse("player.Health.Hp"));
        AssertThrows<FormatException>(() => WatchExpression.Parse("player.Health.Hp ~ 0"));
        AssertThrows<FormatException>(() => WatchExpression.Parse(""));

        AssertThrows<GameQueryException>(() => world.GetPathValue("nobody.Health.Hp"));
        AssertThrows<GameQueryException>(() => world.GetPathValue("player.Nope.Hp"));
        AssertThrows<GameQueryException>(() => world.GetPathValue("player.Health"));
        AssertThrows<GameQueryException>(() => world.GetPathValue("player.Health.nope"));
    }

    private static void Rendering()
    {
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);

        var frame = DemoGame.ExtractFrame(world);
        AssertEqual(320, frame.Width, "frame width");
        AssertEqual(180, frame.Height, "frame height");

        var player = DemoGame.DiagnoseVisibility(world, frame, "player");
        Assert(player.Drawn && player.Command is not null, "player should be drawn");
        AssertEqual(1, player.Command!.Value.EntityId, "player draw id");

        var ghost = DemoGame.DiagnoseVisibility(world, frame, "ghost");
        Assert(!ghost.Drawn && ghost.Code == "Invisible", $"ghost should be Invisible, got {ghost.Code}");

        var offscreen = DemoGame.DiagnoseVisibility(world, frame, "offscreen.sign");
        Assert(!offscreen.Drawn && offscreen.Code == "Offscreen", $"offscreen.sign should be Offscreen, got {offscreen.Code}");

        var transparent = world.Create();
        world.Set(transparent, new Name { Value = "transparent" });
        world.Set(transparent, new Position { X = 10, Y = 10 });
        world.Set(transparent, new Size { W = 4, H = 4 });
        world.Set(transparent, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 0f });
        var noSprite = world.Create();
        world.Set(noSprite, new Name { Value = "no-sprite" });
        world.Set(noSprite, new Position { X = 20, Y = 20 });
        world.Set(noSprite, new Size { W = 4, H = 4 });

        var frame2 = DemoGame.ExtractFrame(world);
        AssertEqual("AlphaZero", DemoGame.DiagnoseVisibility(world, frame2, "transparent").Code, "alpha reason");
        AssertEqual("NoSprite", DemoGame.DiagnoseVisibility(world, frame2, "no-sprite").Code, "sprite reason");
        AssertEqual("NoEntity", DemoGame.DiagnoseVisibility(world, frame2, "missing").Code, "missing entity reason");

        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);

        var hit = renderer.HitAt(44, 94);
        AssertEqual(1, hit.EntityId, "pixel entity id");
        AssertEqual("player", hit.EntityName, "pixel entity name");

        var background = renderer.HitAt(10, 10);
        AssertEqual(0, background.EntityId, "background id");
        Assert(background.EntityName is null, "background name");

        var png = renderer.EncodePng();
        Assert(png.Length > 24, "PNG should have content");
        var signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
        for (var i = 0; i < signature.Length; i++)
            AssertEqual(signature[i], png[i], $"png signature byte {i}");
        AssertEqual(320, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), "png width");
        AssertEqual(180, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)), "png height");
    }

    private static void InputScriptBehavior()
    {
        var script = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 3, Action = "move.right", Down = false },
                new InputEvent { Tick = 3, Action = "move.left", Down = true }
            }
        };

        var state = new InputState();
        script.Apply(state, 1);
        Assert(state.IsDown("move.right") && !state.IsDown("move.left"), "tick 1");
        script.Apply(state, 2);
        Assert(state.IsDown("move.right"), "held at tick 2");
        script.Apply(state, 3);
        Assert(!state.IsDown("move.right") && state.IsDown("move.left"), "tick 3");

        var effective = script.UpToTick(2);
        AssertEqual(1, effective.Events.Count, "effective inputs up to tick 2");

        AssertThrows<InvalidDataException>(() =>
            InputScript.FromJson("{\"events\":[{\"tick\":0,\"action\":\"x\",\"down\":true}]}"));
        AssertThrows<InvalidDataException>(() =>
            InputScript.FromJson("{\"events\":[{\"tick\":1,\"action\":\"\",\"down\":true}]}"));
    }

    private static void RngDeterminism()
    {
        var first = new SimRng(123);
        var second = new SimRng(123);
        for (var i = 0; i < 10; i++)
            AssertEqual(first.NextUInt64(), second.NextUInt64(), $"draw {i}");

        var ranged = new SimRng(999);
        for (var i = 0; i < 100; i++)
        {
            var value = ranged.NextInt(5, 10);
            Assert(value >= 5 && value < 10, $"ranged value {value}");
        }
    }

    private static void ScheduleRules()
    {
        var schedule = DemoGame.CreateSchedule();
        var names = string.Join(",", schedule.Systems.Select(system => system.Name));
        AssertEqual("input.move,gem.spawn,slime.chase,gem.pickup,damage", names, "system order");
        AssertThrows<InvalidOperationException>(() => schedule.Add(new InputMoveSystem()));
    }

    private static void ActionMapRules()
    {
        var map = ActionMap.Default();
        AssertEqual("move.left", map.ActionFor("Left"), "left arrow");
        AssertEqual("move.left", map.ActionFor("A"), "A key");
        AssertEqual("move.down", map.ActionFor("s"), "key names are case-insensitive");
        Assert(map.ActionFor("Q") is null, "unbound key has no action");
        Assert(map.ActionFor(null) is null, "null key has no action");

        map.Bind("Z", "move.up");
        map.Unbind("A");
        AssertEqual("move.up", map.ActionFor("Z"), "rebound key");
        Assert(map.ActionFor("A") is null, "unbound key");

        var parsed = ActionMap.FromJson(map.ToJson());
        AssertEqual("move.up", parsed.ActionFor("z"), "JSON roundtrip keeps bindings");
        AssertEqual("move.right", parsed.ActionFor("D"), "JSON roundtrip keeps defaults");
        AssertEqual(map.Bindings.Count, parsed.Bindings.Count, "JSON roundtrip binding count");
        AssertEqual("pointer.right", parsed.MouseButtonActionFor("right"), "JSON roundtrip keeps mouse buttons");
        AssertEqual("wheel.up", parsed.WheelActionFor("up"), "JSON roundtrip keeps wheel bindings");

        // Mouse buttons bind like keys with held semantics.
        AssertEqual("pointer.right", map.MouseButtonActionFor("right"), "default right button binding");
        AssertEqual("pointer.middle", map.MouseButtonActionFor("Middle"), "mouse button names are case-insensitive");
        map.BindMouseButton("x1", "dash");
        AssertEqual("dash", map.MouseButtonActionFor("x1"), "bound mouse button");
        map.UnbindMouseButton("middle");
        Assert(map.MouseButtonActionFor("middle") is null, "unbound mouse button");
        AssertThrows<ArgumentException>(() => map.BindMouseButton("thumb", "dash"), "unknown mouse button name");

        // Wheel directions bind to one-tick pulses.
        AssertEqual("wheel.down", map.WheelActionFor("down"), "default wheel binding");
        map.BindWheel("up", "zoom.in");
        AssertEqual("zoom.in", map.WheelActionFor("UP"), "wheel directions are case-insensitive");
        AssertThrows<ArgumentException>(() => map.BindWheel("sideways", "zoom"), "unknown wheel direction");

        // Double-clicks and chords bind like the other sources.
        map.BindDoubleClick("left", "ui.open");
        AssertEqual("ui.open", map.DoubleClickActionFor("left"), "double-click binding");
        map.BindDoubleClick("x2", "ui.back");
        AssertEqual("ui.back", map.DoubleClickActionFor("x2"), "second double-click binding");
        AssertThrows<ArgumentException>(() => map.BindDoubleClick("thumb", "ui.open"), "unknown double-click button");
        map.BindChord("A", "file.save", "Left Ctrl");
        map.BindChord("A", "file.saveAs", "Left Ctrl", "Left Shift");
        Assert(map.ChordActionsFor("Left Ctrl").Contains("file.save"), "modifier key reaches its chords");
        Assert(map.ChordActionsFor("a").Contains("file.saveAs"), "chord key reaches its chords");
        map.UnbindChord("A", "file.save");
        Assert(!map.ChordActionsFor("Left Ctrl").Contains("file.save"), "unbound chord");
        AssertThrows<ArgumentException>(() => map.BindChord("A", "x"), "chord needs a modifier");
        AssertThrows<ArgumentException>(() => map.BindChord("A", "x", "A"), "chord key cannot be its own modifier");

        var parsedAgain = ActionMap.FromJson(map.ToJson());
        AssertEqual("ui.open", parsedAgain.DoubleClickActionFor("left"), "JSON roundtrip keeps double-clicks");
        Assert(parsedAgain.ChordActionsFor("Left Ctrl").Contains("file.saveAs"), "JSON roundtrip keeps chords");

        AssertThrows<ArgumentException>(() => map.Bind("", "move.up"));
        AssertThrows<ArgumentException>(() => map.Bind("Q", " "));
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson("not json"));
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson("{\"bindings\":{\"A\":\"x\",\"a\":\"y\"}}"));
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson("{}"));
    }

    private static void TickClockRules()
    {
        var clock = new TickClock(60.0, maxTicksPerAdvance: 8);
        AssertEqual(0, clock.Advance(0.001), "sub-tick time accumulates");
        AssertEqual(1, clock.Advance(1.0 / 60.0 - 0.001), "one tick per tick duration");
        AssertEqual(5, clock.Advance(5.0 / 60.0), "five tick durations give five ticks");

        AssertEqual(8, clock.Advance(10.0), "a long stall is clamped");
        AssertEqual(0, clock.Advance(0.001), "the dropped backlog does not resurface");

        AssertThrows<ArgumentOutOfRangeException>(() => new TickClock(0));
        AssertThrows<ArgumentOutOfRangeException>(() => clock.Advance(-1));
    }

    private static void RecordingSymmetry()
    {
        // Two keys bound to one action: the action is down while either key is.
        var map = ActionMap.Default();
        var multiKey = new ActionInputSource();
        multiKey.UpdateKey(map, "A", true);
        multiKey.UpdateKey(map, "Left", true);
        Assert(multiKey.SampleActions().TryGetValue("move.left", out var held) && held, "action held via two keys");
        AssertEqual(0, multiKey.UpdateKey(map, "A", false).Count, "no transition while the second key is down");
        Assert(multiKey.SampleActions().TryGetValue("move.left", out held) && held, "still held via the second key");
        AssertEqual(1, multiKey.UpdateKey(map, "Left", false).Count, "release of the last key is a transition");
        Assert(!multiKey.SampleActions().ContainsKey("move.left"), "released when the last key goes up");

        // Mouse buttons merge into the same action namespace as keys.
        var mouse = new ActionInputSource();
        var mousePress = mouse.UpdateMouseButton(map, "right", true);
        Assert(mousePress is not null && mousePress.Value.Down && mousePress.Value.Action == "pointer.right",
            "right button press is a transition");
        var mouseRelease = mouse.UpdateMouseButton(map, "right", false);
        Assert(mouseRelease is not null && !mouseRelease.Value.Down, "right button release is a transition");
        Assert(mouse.UpdateMouseButton(map, "x1", true) is null, "unbound mouse button is silent");

        // Wheel notches queue one-tick action pulses like swipes.
        mouse.WheelPulse(map, "up");
        var wheelPulse = mouse.TakeSwipePulses();
        AssertEqual(1, wheelPulse.Count, "one wheel notch queues one pulse");
        AssertEqual("wheel.up", wheelPulse[0], "wheel pulse carries the bound action");
        map.UnbindWheel("down");
        mouse.WheelPulse(map, "down");
        AssertEqual(0, mouse.TakeSwipePulses().Count, "unbound wheel direction is silent");

        // Double-clicks pulse only inside the host-side click window.
        map.BindDoubleClick("left", "ui.open");
        mouse.UpdateMouseButton(map, "left", true, timestampMs: 1000);
        mouse.UpdateMouseButton(map, "left", true, timestampMs: 1400);
        var doublePulse = mouse.TakeSwipePulses();
        AssertEqual(1, doublePulse.Count, "second click inside the window pulses");
        AssertEqual("ui.open", doublePulse[0], "double-click pulse carries the bound action");
        mouse.UpdateMouseButton(map, "left", true, timestampMs: 6000);
        AssertEqual(0, mouse.TakeSwipePulses().Count, "second click outside the window is silent");

        // Chords: the action is down while key and modifiers are all held.
        var chordSource = new ActionInputSource();
        map.BindChord("A", "file.save", "Left Ctrl");
        AssertEqual(0, chordSource.UpdateKey(map, "Left Ctrl", true).Count, "modifier alone is not the chord");
        var chordDown = chordSource.UpdateKey(map, "A", true);
        AssertEqual(2, chordDown.Count, "key press fires its plain action and the chord");
        AssertEqual("file.save", chordDown[0].Action, "chord transition in stable action order");
        AssertEqual("move.left", chordDown[1].Action, "plain action alongside");
        var chordUp = chordSource.UpdateKey(map, "Left Ctrl", false);
        AssertEqual(1, chordUp.Count, "modifier release releases only the chord");
        AssertEqual("file.save", chordUp[0].Action, "chord action up");
        Assert(chordSource.SampleActions().ContainsKey("move.left"), "plain action unaffected");
        var chordAgain = chordSource.UpdateKey(map, "Left Ctrl", true);
        AssertEqual(1, chordAgain.Count, "modifier re-press re-latches the chord");
        Assert(chordAgain[0].Down && chordAgain[0].Action == "file.save", "chord action down again");
        var chordKeyUp = chordSource.UpdateKey(map, "A", false);
        AssertEqual(2, chordKeyUp.Count, "key release releases chord and plain action");

        // Simulate a windowed session: keys arrive through the platform action
        // map, transitions are recorded at the tick where they take effect.
        var input = new ActionInputSource();
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        var recorder = new InputRecorder();
        var session = new HeadlessSession(world, DemoGame.CreateSchedule(), recorder.Script, startTick: 0, seed: 42);

        void Press(string key, bool down)
        {
            foreach (var transition in input.UpdateKey(map, key, down))
                recorder.Record(session.Tick + 1, transition.Action, transition.Down);
        }

        while (session.Tick < 120)
        {
            switch (session.Tick + 1)
            {
                case 1: Press("Right", true); break;
                case 10: Press("Right", false); Press("Up", true); break;
                case 30: Press("Up", false); break;
            }
            session.Step();
        }

        var snapshot = session.ExportSnapshot();
        var hash = SnapshotSerializer.HashHex(snapshot);
        AssertEqual(4, recorder.Script.Events.Count, "recorded transitions (no key repeats, no no-ops)");

        var replay = new ReplayFile
        {
            Game = DemoGame.Id,
            Seed = 42,
            StartTick = 0,
            FinalTick = session.Tick,
            FinalHash = hash,
            Inputs = recorder.Script.UpToTick(session.Tick).Events
        };

        var parsed = ReplayFile.FromJson(replay.ToJson());
        var rerunWorld = DemoGame.CreateWorld();
        DemoGame.Populate(rerunWorld);
        var rerun = new HeadlessSession(rerunWorld, DemoGame.CreateSchedule(), parsed.ToInputScript(), startTick: 0, seed: parsed.Seed);
        var result = rerun.Run(new RunOptions { UntilTick = 120 });

        AssertEqual(hash, result.FinalHash, "recorded live input replays to the same hash");
        Assert((float)rerunWorld.GetPathValue("player.Position.X")! > 40f, "player moved right from the recorded input");
    }

    private static void SdlRendererParity()
    {
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        var frame = DemoGame.ExtractFrame(world);

        var store = new TextureStore();
        store.Register(new TextureData("check", 4, 4, SheetPixels()));

        var software = new SoftwareRenderer(frame.Width, frame.Height, store);
        software.Submit(frame);

        Sdl3Platform platform;
        try
        {
            platform = CreateSdlPlatform();
        }
        catch (Exception first)
        {
            Environment.SetEnvironmentVariable("SDL_VIDEODRIVER", "dummy");
            try
            {
                platform = CreateSdlPlatform();
            }
            catch
            {
                throw new TestSkippedException($"no SDL video driver available ({first.Message})");
            }
        }

        using (platform)
        {
            // Synthetic key events must translate to action transitions exactly
            // like real ones (scancode names, key-repeat filtering, quit keys).
            platform.PushKey("Right", true);
            var pumped = platform.PumpEvents();
            Assert(!pumped.QuitRequested, "movement keys must not quit");
            AssertEqual(1, pumped.Transitions.Count, "one transition per real key change");
            AssertEqual("move.right", pumped.Transitions[0].Action, "scancode name maps to the action");
            Assert(pumped.Transitions[0].Down, "key down transition");

            platform.PushKey("Right", true); // duplicate key-down while held
            platform.PushKey("Right", false);
            pumped = platform.PumpEvents();
            AssertEqual(1, pumped.Transitions.Count, "a duplicate key-down produces no extra transition");
            Assert(!pumped.Transitions[0].Down, "key up transition");

            platform.PushKey("Escape", true);
            pumped = platform.PumpEvents();
            Assert(pumped.QuitRequested, "Esc quits");
            AssertEqual(0, pumped.Transitions.Count, "quit keys produce no action transition");

            // Gamepad buttons and axes translate through the same pipeline
            // into the same action-level transitions the recorder captures.
            platform.PushGamepadButton("dpup", true);
            platform.PushGamepadButton("dpup", true); // duplicate down while held
            pumped = platform.PumpEvents();
            AssertEqual(1, pumped.Transitions.Count, "one transition per button change");
            AssertEqual("move.up", pumped.Transitions[0].Action, "gamepad button maps to the action");

            platform.PushGamepadButton("dpup", false);
            pumped = platform.PumpEvents();
            AssertEqual(1, pumped.Transitions.Count, "button up transition");
            Assert(!pumped.Transitions[0].Down, "button released");

            platform.PushGamepadAxis("leftx", 0.75f);
            pumped = platform.PumpEvents();
            AssertEqual(1, pumped.Transitions.Count, "axis press crosses the threshold");
            AssertEqual("move.right", pumped.Transitions[0].Action, "positive axis direction");
            platform.PushGamepadAxis("leftx", 0.2f);
            pumped = platform.PumpEvents();
            AssertEqual(1, pumped.Transitions.Count, "axis release below the release threshold");
            Assert(!pumped.Transitions[0].Down, "axis released");

            // Pointer channel through the event pump (logical viewport pixels).
            platform.PushPointer(40, 120, true);
            pumped = platform.PumpEvents();
            Assert(pumped.Pointer is not null, "pointer sample delivered");
            Assert(pumped.Pointer!.Value.Down, "pointer down reaches the host");
            AssertEqual(40, pumped.Pointer!.Value.X, "pointer x roundtrips to logical pixels");
            AssertEqual(120, pumped.Pointer!.Value.Y, "pointer y roundtrips to logical pixels");
            platform.PushPointer(40, 120, false);
            pumped = platform.PumpEvents();
            Assert(pumped.Pointer is { Down: false }, "pointer up reaches the host");

            Sdl3Renderer renderer;
            try
            {
                renderer = platform.CreateRenderer(new Sdl3RendererOptions { Textures = store });
            }
            catch (Exception exception)
            {
                throw new TestSkippedException($"no SDL renderer available ({exception.Message})");
            }

            using (renderer)
            {
                renderer.Submit(frame);
                var exact = MaxChannelDiff(software.Pixels, renderer.ReadbackRgba8888(), out var at);
                Assert(exact == 0, $"opaque demo frame must match the software renderer exactly (max diff {exact} at {at})");

                // Semi-transparent commands with fractional bounds: same pixel
                // coverage and colors, with a small tolerance for blend rounding.
                var translucent = new DrawList(
                    frame.Width,
                    frame.Height,
                    new List<DrawCommand>
                    {
                        new(1, "fade", 1, new RectF(10.5f, 10.5f, 3.2f, 3.2f), 0xFF000080, 0.5f),
                        new(2, "half", 1, new RectF(16f, 12f, 20f, 8f), 0x00FF00C0, 1f),
                        new(3, "over", 2, new RectF(22.25f, 8.75f, 12.5f, 12.5f), 0x0000FFFF, 0.25f),
                        new(4, "zero", 3, new RectF(40f, 40f, 8f, 8f), 0xFFFFFFFF, 0f)
                    },
                    Array.Empty<NotDrawn>());

                software.Submit(translucent);
                renderer.Submit(translucent);
                var blended = MaxRgbDiff(software.Pixels, renderer.ReadbackRgba8888(), out at);
                Assert(blended <= 2, $"blended frame should match within blend rounding (max diff {blended} at {at})");

                // Rotated quads (flat and textured) rasterize through the same
                // shared core on both backends: exact match expected.
                var rotated = new DrawList(
                    frame.Width,
                    frame.Height,
                    new List<DrawCommand>
                    {
                        new(11, "spin", 1, new RectF(30f, 40f, 24f, 12f), 0xFF6600FF, 1f, null, default, 30f),
                        new(12, "tilt", 1, new RectF(80f, 30f, 16f, 16f), 0x00FFFFFF, 0.75f, "check", default, -20f, 2f, 1f),
                        new(13, "turn", 2, new RectF(120f, 60f, 18f, 10f), 0xAA00FFFF, 1f, null, default, 360f),
                        new(14, "flop", 2, new RectF(150f, 30f, 16f, 16f), 0xFFFFFFFF, 1f, "check", default, 90f, 0f, 0f, true, true)
                    },
                    Array.Empty<NotDrawn>());

                software.Submit(rotated);
                renderer.Submit(rotated);
                var rotatedDiff = MaxChannelDiff(software.Pixels, renderer.ReadbackRgba8888(), out at);
                Assert(rotatedDiff == 0, $"rotated frame must match exactly (max diff {rotatedDiff} at {at})");

                // Opaque text labels must match exactly: both renderers expand
                // glyphs through the shared bitmap font.
                var labelled = new DrawList(
                    frame.Width,
                    frame.Height,
                    Array.Empty<DrawCommand>(),
                    Array.Empty<NotDrawn>(),
                    new List<TextCommand>
                    {
                        new(7, "hud", "SCORE 42", new RectF(20f, 30f, 71f, 8f), 0xFFFFFFFF, 1f, 1),
                        new(8, "big", "GO", new RectF(20f, 50f, 34f, 16f), 0xFFD24AFF, 1f, 2)
                    });

                software.Submit(labelled);
                renderer.Submit(labelled);
                var textDiff = MaxChannelDiff(software.Pixels, renderer.ReadbackRgba8888(), out at);
                Assert(textDiff == 0, $"text frame must match exactly (max diff {textDiff} at {at})");

                // Textured quads: both backends sample nearest at pixel centres.
                var textured = new DrawList(
                    frame.Width,
                    frame.Height,
                    new List<DrawCommand>
                    {
                        new(3, "tex", 0, new RectF(50f, 50f, 16f, 16f), 0xFF00FFFF, 1f, "check", new RectF(0f, 0f, 4f, 4f)),
                        new(4, "sheet", 0, new RectF(100f, 40f, 8f, 8f), 0xFF00FFFF, 1f, "check", new RectF(2f, 2f, 2f, 2f)),
                        new(5, "missing", 0, new RectF(150f, 40f, 8f, 8f), 0x112233FF, 1f, "absent", default)
                    },
                    Array.Empty<NotDrawn>());

                software.Submit(textured);
                renderer.Submit(textured);
                var textureDiff = MaxChannelDiff(software.Pixels, renderer.ReadbackRgba8888(), out at);
                Assert(textureDiff == 0, $"textured frame must match exactly (max diff {textureDiff} at {at})");
            }
        }
    }

    private static Sdl3Platform CreateSdlPlatform() =>
        Sdl3Platform.Create(new Sdl3PlatformOptions
        {
            Title = "niantu-parity-test",
            Hidden = true,
            VSync = false
        });

    private static void CanonicalFormatFrozen()
    {
        // The canonical snapshot bytes are the hash input and a file format.
        // These constants freeze it: changing them is a format version change.
        var snapshot = new WorldSnapshot
        {
            Tick = 5,
            RngState = 7,
            HeldActions = { "move.left" },
            Generations = { 0, 1 },
            Entities =
            {
                new EntitySnapshot
                {
                    Id = 1,
                    Generation = 1,
                    Components = { ["Name"] = ParseElement("{\"Value\":\"p\"}") }
                }
            },
            Resources = { new ResourceSnapshot { Name = "score", Value = ParseElement("3") } }
        };

        const string CanonicalJson =
            "{\"Version\":1,\"Tick\":5,\"RngState\":7,\"HeldActions\":[\"move.left\"]," +
            "\"Generations\":[0,1],\"Entities\":[{\"Id\":1,\"Generation\":1," +
            "\"Components\":{\"Name\":{\"Value\":\"p\"}}}]," +
            "\"Resources\":[{\"Name\":\"score\",\"Value\":3}]}";
        AssertEqual(CanonicalJson, SnapshotSerializer.ToJson(snapshot), "canonical envelope JSON");
        AssertEqual(CanonicalJson, SnapshotSerializer.ToJson(SnapshotSerializer.FromJson(CanonicalJson)), "canonical roundtrip");

        // Demo game hashes at known seeds and ticks.
        AssertEqual("56807fc7fc3d1707", RunFresh(120, 42, new InputScript()).Result.FinalHash, "hash: 120 ticks, seed 42");

        var withInput = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 10, Action = "move.right", Down = false },
                new InputEvent { Tick = 10, Action = "move.up", Down = true },
                new InputEvent { Tick = 30, Action = "move.up", Down = false },
                new InputEvent { Tick = 30, Action = "move.left", Down = true },
                new InputEvent { Tick = 60, Action = "move.left", Down = false }
            }
        };
        AssertEqual("3540e32c5b1fd5ae", RunFresh(200, 42, withInput).Result.FinalHash, "hash: 200 ticks with input, seed 42");

        var death = RunFresh(1200, 42, new InputScript(), WatchExpression.Parse("player.Health.Hp<=0"));
        AssertEqual("a10206b32284c574", death.Result.FinalHash, "hash: death run, seed 42");
        AssertEqual(416, death.Result.FinalTick, "death tick, seed 42");
    }

    private static void ReplayFormatFrozen()
    {
        // The replay file is a public hand-off format (recorded runs, task
        // fixtures, replay verification). These keys and this order freeze it
        // (docs/compatibility.md section 3): renaming or dropping one is a
        // format version change.
        var replay = new ReplayFile
        {
            Game = "niantu.demo.slimes",
            Seed = 42,
            FinalTick = 200,
            StoppedBy = "tick-limit",
            FinalHash = "3540e32c5b1fd5ae",
            Inputs = { new InputEvent { Tick = 1, Action = "move.right", Down = true } }
        };

        var keys = new List<string>();
        foreach (var property in System.Text.Json.JsonDocument.Parse(replay.ToJson()).RootElement.EnumerateObject())
            keys.Add(property.Name);
        AssertEqual(
            "game,seed,startTick,startSnapshot,finalTick,stoppedBy,finalHash,systems," +
            "inputs,pointerInputs,analogInputs,touchInputs,strengthInputs,relativeInputs,textInputs,checkpoints",
            string.Join(",", keys),
            "replay envelope keys and order");

        // Roundtrip through the frozen keys reproduces the file byte for byte.
        AssertEqual(replay.ToJson(), ReplayFile.FromJson(replay.ToJson()).ToJson(), "replay roundtrip");

        // The required fields are enforced on read.
        AssertThrows<InvalidDataException>(
            () => ReplayFile.FromJson("{\"game\":\"g\",\"seed\":1,\"finalTick\":2}"));
    }

    private static void GeneratedCodecs()
    {
        var position = new PositionCodec();
        AssertEqual("Position", position.Name, "codec name");
        AssertEqual(2, position.Fields.Count, "position field count");
        AssertEqual("X", position.Fields[0].Name, "first field is declaration order");
        AssertEqual("float", position.Fields[0].Type, "field type name");
        AssertEqual(
            "Packed 0xRRGGBBAA.",
            new SpriteCodec().Fields[0].Doc,
            "field docs flow from XML comments into the schema");

        AssertEqual("{\"X\":40,\"Y\":90}", WriteComponent(position, new Position { X = 40f, Y = 90f }), "canonical component JSON");
        AssertEqual("{}", WriteComponent(new PlayerTagCodec(), new PlayerTag()), "empty component JSON");

        var parsed = position.Read(ParseElement("{\"X\":1.5,\"Y\":2}"));
        AssertEqual(1.5f, parsed.X, "read float");
        AssertEqual(2f, parsed.Y, "read float (integer literal)");

        Assert(position.TryGetField(new Position { X = 3f }, "X", out var field) && (float)field! == 3f, "field access");
        Assert(!position.TryGetField(default, "Z", out field) && field is null, "unknown field");

        // Query paths go through the generated field accessors.
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        AssertEqual(8f, (float)world.GetPathValue("player.Size.H")!, "query path via codec");
        AssertThrows<GameQueryException>(() => world.GetPathValue("player.Position.Nope"));

        // Custom resource codecs replace reflection for non-primitive resources.
        world.DeclareResource("spawn", new Position { X = 1f, Y = 2f }, new PositionCodecResource());
        var snapshot = world.ExportState(tick: 0, rngState: 0);
        var restored = DemoGame.CreateWorld();
        restored.DeclareResource("spawn", default(Position), new PositionCodecResource());
        restored.ImportState(snapshot);
        var spawn = restored.GetResource<Position>("spawn");
        AssertEqual(2f, spawn.Y, "custom resource codec roundtrip");
    }

    private static void DebugSessionSemantics()
    {
        var session = new DebugSession();
        AssertEqual("no_session", AssertDebugCode(() => session.State()), "no session error code");

        var started = session.Start(42);
        AssertEqual(0, (int)started["tick"]!, "start tick");
        AssertEqual("niantu.demo.slimes", (string)started["game"]!, "game id");

        var stepped = session.Step(10);
        AssertEqual(10, (int)stepped["tick"]!, "step ticks");
        AssertEqual(10, (int)stepped["ticksExecuted"]!, "ticks executed");

        var continued = session.Continue(stopWhen: "player.Health.Hp<=0");
        AssertEqual("watch", (string)continued["stopReason"]!, "watch stop reason");
        AssertEqual("player.Health.Hp<=0", (string)continued["stopDetail"]!, "stop detail");
        AssertEqual(416, (int)continued["tick"]!, "death tick");
        AssertEqual("a10206b32284c574", (string)continued["hash"]!, "death hash matches the frozen golden");

        var query = session.Query("player.Health.Hp");
        AssertEqual(0, (int)query["value"]!, "query value");
        AssertEqual("query_failed", AssertDebugCode(() => session.Query("player.Nope.Hp")), "query error code");

        var chain = session.WhyDied();
        AssertEqual(3, chain.Count, "why-died chain length");
        AssertEqual("contact", chain[0]["type"], "chain root");
        AssertEqual("died", chain[2]["type"], "chain leaf");

        var explained = session.Explain(26);
        AssertEqual(3, explained.Count, "explain chain length");
        AssertEqual(24L, (long)explained[0]["id"]!, "explain root id");

        var damage = session.Events(5, "damage");
        AssertEqual(5, damage.Count, "filtered events");
        foreach (var simEvent in damage) AssertEqual("damage", simEvent["type"], "event filter");

        session.AddWatch("player.Health.Hp<=0");
        AssertEqual(1, ((List<object?>)session.Watches()["watches"]!).Count, "watch registered");
        AssertEqual("unknown_watch", AssertDebugCode(() => session.RemoveWatch("player.Health.Hp>0")), "unknown watch code");
        session.RemoveWatch("player.Health.Hp<=0");
        AssertEqual(0, ((List<object?>)session.Watches()["watches"]!).Count, "watch removed");

        // Pixel and visibility diagnostics on a fresh frame.
        var fresh = new DebugSession();
        fresh.Start(0);
        var hit = fresh.WhatAt(44, 94);
        AssertEqual("player", hit["entityName"], "what-at hit");
        Assert(!(bool)hit["background"]!, "what-at is not background");
        AssertEqual("Invisible", (string)fresh.WhyNotVisible("ghost")["code"]!, "ghost invisible");
        AssertEqual("NoEntity", (string)fresh.WhyNotVisible("missing")["code"]!, "missing entity");
    }

    private static void DebugProtocolRpc()
    {
        var protocol = new DebugProtocol();

        var start = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"debug/start\",\"params\":{\"seed\":42}}")!);
        AssertEqual(1, start.RootElement.GetProperty("id").GetInt32(), "echoed id");
        AssertEqual(
            "niantu.demo.slimes",
            start.RootElement.GetProperty("result").GetProperty("game").GetString(),
            "start result");

        Assert(protocol.HandleLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}") is null,
            "notifications get no response");

        var parseError = ParseResponse(protocol.HandleLine("not json")!);
        AssertEqual(-32700, parseError.RootElement.GetProperty("error").GetProperty("code").GetInt32(), "parse error code");
        AssertEqual("invalid_json", ErrorCode(parseError), "parse error app code");

        var unknown = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"debug/nope\"}")!);
        AssertEqual(-32601, unknown.RootElement.GetProperty("error").GetProperty("code").GetInt32(), "method-not-found code");
        AssertEqual("method_not_found", ErrorCode(unknown), "method-not-found app code");

        var failed = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"debug/query\",\"params\":{\"path\":\"player.Nope.Hp\"}}")!);
        AssertEqual(-32000, failed.RootElement.GetProperty("error").GetProperty("code").GetInt32(), "app error code");
        AssertEqual("query_failed", ErrorCode(failed), "app error app code");

        var invalidParams = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"debug/query\",\"params\":{}}")!);
        AssertEqual(-32602, invalidParams.RootElement.GetProperty("error").GetProperty("code").GetInt32(), "invalid params code");
        AssertEqual("invalid_params", ErrorCode(invalidParams), "invalid params app code");
    }

    private static void McpTools()
    {
        var protocol = new DebugProtocol();

        var init = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}")!);
        var initResult = init.RootElement.GetProperty("result");
        AssertEqual("niantu-debug", initResult.GetProperty("serverInfo").GetProperty("name").GetString(), "server name");
        AssertEqual("2025-06-18", initResult.GetProperty("protocolVersion").GetString(), "negotiated version");

        var list = ParseResponse(protocol.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}")!);
        var tools = list.RootElement.GetProperty("result").GetProperty("tools");
        AssertEqual(21, tools.GetArrayLength(), "tool count");
        foreach (var tool in tools.EnumerateArray())
        {
            Assert(tool.GetProperty("name").GetString()!.Length > 0, "tool name");
            Assert(tool.GetProperty("description").GetString()!.Length > 0, "tool description");
            AssertEqual("object", tool.GetProperty("inputSchema").GetProperty("type").GetString(), "tool schema type");
        }

        protocol.HandleLine("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"debug/start\",\"params\":{\"seed\":42}}");

        var call = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\"," +
            "\"params\":{\"name\":\"query\",\"arguments\":{\"path\":\"player.Health.Hp\"}}}")!);
        var callResult = call.RootElement.GetProperty("result");
        Assert(!callResult.GetProperty("isError").GetBoolean(), "tool call ok");
        var text = callResult.GetProperty("content")[0].GetProperty("text").GetString()!;
        AssertEqual(10, JsonDocument.Parse(text).RootElement.GetProperty("value").GetInt32(), "tool payload");

        var badTool = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\",\"arguments\":{}}}")!);
        Assert(badTool.RootElement.GetProperty("result").GetProperty("isError").GetBoolean(),
            "unknown tool is a tool error, not a protocol error");

        var failedTool = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\"," +
            "\"params\":{\"name\":\"query\",\"arguments\":{\"path\":\"player.Nope.Hp\"}}}")!);
        Assert(failedTool.RootElement.GetProperty("result").GetProperty("isError").GetBoolean(),
            "query errors surface as tool errors with the stable code inside");
    }

    private static void CrashBundleContents()
    {
        var session = new DebugSession();
        session.Start(42);
        session.AddWatch("player.Health.Hp<=0");
        session.Continue(stopWhen: "player.Health.Hp<=0");

        var bundle = session.CrashBundle();
        var state = (Dictionary<string, object?>)bundle["state"]!;
        AssertEqual(416, (int)state["tick"]!, "bundle tick");
        AssertEqual("a10206b32284c574", (string)state["hash"]!, "bundle hash");

        var version = (Dictionary<string, object?>)bundle["version"]!;
        Assert(((string)version["engine"]!).StartsWith("niantu", StringComparison.Ordinal), "engine version");
        AssertEqual("niantu.demo.slimes", (string)version["game"]!, "game version info");

        AssertEqual(0, ((List<object?>)bundle["inputs"]!).Count, "inputs up to tick (none pressed)");
        AssertEqual(26, ((List<object?>)bundle["events"]!).Count, "all events recorded");
        AssertEqual(3, ((List<object?>)bundle["whyDied"]!).Count, "death chain in bundle");
        AssertEqual("player.Health.Hp<=0", (string)((List<object?>)bundle["watches"]!)[0]!, "watches in bundle");

        var snapshot = (JsonElement)bundle["snapshot"]!;
        AssertEqual(416, snapshot.GetProperty("Tick").GetInt32(), "snapshot embedded");

        var path = Path.Combine(Path.GetTempPath(), "niantu-test-crash.json");
        CrashBundleBuilder.Write(path, bundle);
        var parsed = JsonDocument.Parse(File.ReadAllText(path));
        AssertEqual(416, parsed.RootElement.GetProperty("state").GetProperty("tick").GetInt32(), "written bundle");
        File.Delete(path);
    }

    private static void CollisionRules()
    {
        var a = new RectF(0f, 0f, 10f, 10f);
        var b = new RectF(8f, 4f, 10f, 10f);
        Assert(Collision.AabbAabb(a, b, out var pushX, out var pushY), "aabb overlap");
        AssertNear(-2f, pushX, "aabb push x (smaller overlap wins)");
        AssertNear(0f, pushY, "aabb push y");

        Assert(!Collision.AabbAabb(a, new RectF(20f, 0f, 5f, 5f), out _, out _), "aabb separated");
        Assert(Collision.AabbAabb(a, new RectF(5f, 5f, 10f, 10f), out pushX, out pushY), "aabb tie");
        AssertNear(-5f, pushX, "equal overlaps resolve on x");

        var c1 = new CircleF(0f, 0f, 5f);
        var c2 = new CircleF(8f, 0f, 5f);
        Assert(Collision.CircleCircle(c1, c2, out pushX, out pushY), "circle overlap");
        AssertNear(-2f, pushX, "circle push x");
        AssertNear(0f, pushY, "circle push y");
        Assert(!Collision.CircleCircle(c1, new CircleF(20f, 0f, 5f), out _, out _), "circle separated");

        var circle = new CircleF(12f, 5f, 4f);
        Assert(Collision.AabbCircle(a, circle, out pushX, out pushY), "aabb-circle overlap");
        AssertNear(-2f, pushX, "aabb-circle push x");
        AssertNear(0f, pushY, "aabb-circle push y");

        var inside = new CircleF(5f, 5f, 2f);
        Assert(Collision.AabbCircle(a, inside, out pushX, out pushY), "circle centre inside rect");
        AssertNear(7f, pushX, "escape over the nearest edge (tie breaks +x)");

        var map = new TilemapData(4, 4, 10f);
        map.SetTile(1, 1, 1);
        var rect = new RectF(12f, 12f, 4f, 4f);
        Assert(Collision.AabbTilemap(rect, map, out pushX, out pushY), "tilemap overlap");
        AssertNear(6f, pushX, "tilemap minimal escape (tie breaks x)");
        AssertNear(0f, pushY, "tilemap push y");
        Assert(!Collision.AabbTilemap(new RectF(0f, 0f, 4f, 4f), map, out _, out _), "tilemap empty tile");

        // Edge-touch is not overlap (half-open rects) at every coordinate. The
        // old subtract-epsilon nudge was lost to float32 rounding beyond ~64,
        // so a solid tile's exact edge read as a hit and free movement stopped
        // early (caught by examples/map-switch).
        var big = new TilemapData(20, 11, 16f);
        big.SetTile(11, 5, 1);
        Assert(!Collision.AabbTilemap(new RectF(168f, 84f, 8f, 8f), big, out _, out _), "tile edge touch at 176 is not a hit");
        Assert(Collision.AabbTilemap(new RectF(172f, 84f, 8f, 8f), big, out _, out _), "tile overlap at 176 is a hit");
        Assert(!Collision.AabbTilemap(new RectF(168f, 84f, 0f, 8f), big, out _, out _), "zero-width rect touches nothing");
    }

    private static void OneWayLanding()
    {
        var platform = new RectF(0f, 10f, 20f, 4f);

        // Falling rider resting on the top face: land, push lifts feet to top.
        var rider = new RectF(5f, 6f, 8f, 6f);
        Assert(PlatformerCollision.OneWayLand(rider, platform, 3f, out var pushY), "falling rider lands");
        AssertNear(-2f, pushY, "land push lifts rider bottom to platform top");

        // Resting rider (velocityY == 0) may land too (rides).
        Assert(PlatformerCollision.OneWayLand(rider, platform, 0f, out pushY), "resting rider lands");
        AssertNear(-2f, pushY, "resting land push");

        // Rising rider passes through entirely (jump through from below).
        Assert(!PlatformerCollision.OneWayLand(rider, platform, -3f, out _), "rising rider passes through");

        // Deep overlap from below (upward exit longer than downward): pass.
        var deep = new RectF(5f, 11f, 8f, 6f);
        Assert(!PlatformerCollision.OneWayLand(deep, platform, 2f, out _), "deep overlap passes through");

        // Tie (equal exits) lands on top: deterministic.
        var tie = new RectF(5f, 10f, 8f, 4f); // feet 14, top 10 -> exitUp 4; bottom 14 - y 10 = exitDown 4
        Assert(PlatformerCollision.OneWayLand(tie, platform, 1f, out pushY), "tie exits land");
        AssertNear(-4f, pushY, "tie land push");

        // No overlap: no landing.
        Assert(!PlatformerCollision.OneWayLand(new RectF(5f, 0f, 8f, 6f), platform, 2f, out _), "no overlap");
        // Horizontal-only overlap counts as overlap only with Y overlap; x misalignment still lands if y overlaps.
        var side = new RectF(30f, 6f, 8f, 6f);
        Assert(!PlatformerCollision.OneWayLand(side, platform, 2f, out _), "no x overlap no landing");
    }

    private static void AutoMoverCodecRoundtrip()
    {
        var json = WriteComponent(new AutoMoverCodec(), new AutoMover
        {
            Origin = 100f, Range = 32f, Speed = 1f, Direction = -1f, Axis = 1
        });
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        AssertEqual("Origin,Range,Speed,Direction,Axis", string.Join(",", keys), "AutoMover canonical field order");
        var roundtrip = new AutoMoverCodec().Read(doc.RootElement);
        AssertNear(100f, roundtrip.Origin, "codec roundtrip Origin");
        AssertNear(32f, roundtrip.Range, "codec roundtrip Range");
        AssertNear(1f, roundtrip.Speed, "codec roundtrip Speed");
        AssertNear(-1f, roundtrip.Direction, "codec roundtrip Direction");
        AssertEqual(1, (int)roundtrip.Axis, "codec roundtrip Axis");

        var marker = WriteComponent(new OneWaySolidCodec(), new OneWaySolid());
        AssertEqual("{}", marker, "empty component JSON");
    }

    /// <summary>
    /// Game-side shaped ride resolution (like the platformer sample): gravity,
    /// then one-way landing against every OneWaySolid, scheduled after movers.
    /// </summary>
    private sealed class RideResolveSystem : ISystem
    {
        public string Name => "ride-resolve";

        public void Tick(World world, TickContext ctx)
        {
            var rider = world.FindByName("rider");
            if (rider.IsNone) return;
            world.TryGet<Position>(rider, out var position);
            world.TryGet<Size>(rider, out var size);
            world.TryGet<Velocity>(rider, out var velocity);

            velocity.Y += 1f; // gravity
            position.Y += velocity.Y;
            foreach (var platform in world.Query<OneWaySolid>())
            {
                if (!world.TryGet<Position>(platform, out var p)) continue;
                if (!world.TryGet<Size>(platform, out var s)) continue;
                var rect = new RectF(p.X, p.Y, s.W, s.H);
                if (PlatformerCollision.OneWayLand(new RectF(position.X, position.Y, size.W, size.H), rect, velocity.Y, out var pushY))
                {
                    position.Y += pushY;
                    velocity.Y = 0f;
                }
            }

            world.Set(rider, position);
            world.Set(rider, velocity);
        }
    }

    private static void MoverPatrolAndRiding()
    {
        // Patrol: advance, clamp at the endpoint (no overshoot) and flip.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new AutoMoverCodec());
        catalog.Register(new OneWaySolidCodec());
        var world = new World(catalog);

        var mover = world.Create();
        world.Set(mover, new Name { Value = "mover" });
        world.Set(mover, new Position { X = 100f, Y = 0f });
        world.Set(mover, new AutoMover { Origin = 100f, Range = 10f, Speed = 2f, Direction = 1f, Axis = 0 });

        // Pinned mover: Range 0 stays on its origin.
        var pinned = world.Create();
        world.Set(pinned, new Name { Value = "pinned" });
        world.Set(pinned, new Position { X = 50f, Y = 50f });
        world.Set(pinned, new AutoMover { Origin = 50f, Range = 0f, Speed = 5f, Direction = 1f, Axis = 0 });

        // Vertical platform riding: movers run first, ride resolution after.
        var lift = world.Create();
        world.Set(lift, new Name { Value = "lift" });
        world.Set(lift, new Position { X = 0f, Y = 100f });
        world.Set(lift, new Size { W = 32f, H = 8f });
        world.Set(lift, new OneWaySolid());
        world.Set(lift, new AutoMover { Origin = 100f, Range = 20f, Speed = 1f, Direction = -1f, Axis = 1 });

        var rider = world.Create();
        world.Set(rider, new Name { Value = "rider" });
        world.Set(rider, new Position { X = 8f, Y = 90f });
        world.Set(rider, new Size { W = 8f, H = 8f });
        world.Set(rider, new Velocity { X = 0f, Y = 0f });

        var schedule = new Schedule().Add(new MoverSystem()).Add(new RideResolveSystem());
        var session = new HeadlessSession(world, schedule, null, startTick: 0, seed: 0);

        for (var i = 0; i < 5; i++) session.Step();
        AssertNear(110f, world.Get<Position>(mover).X, "advance to the endpoint");
        AssertNear(-1f, world.Get<AutoMover>(mover).Direction, "endpoint flips direction");
        AssertNear(50f, world.Get<Position>(pinned).X, "range 0 pins the mover");

        for (var i = 0; i < 10; i++) session.Step();
        AssertNear(90f, world.Get<Position>(mover).X, "clamped at the far endpoint (no overshoot)");
        AssertNear(1f, world.Get<AutoMover>(mover).Direction, "far endpoint flips direction");

        // The rider landed on the lift and rides it upward: feet exactly on
        // the platform top, body above the start height.
        var liftPos = world.Get<Position>(lift);
        var riderPos = world.Get<Position>(rider);
        AssertNear(liftPos.Y, riderPos.Y + 8f, "rider feet rest on the lift top");
        Assert(riderPos.Y < 90f, "rider rode the lift upward");
        AssertNear(0f, world.Get<Velocity>(rider).Y, "landing zeroes the fall");

        // The whole schedule is deterministic: a fresh identical world steps
        // to identical state (id-order traversal, pure float math).
        var freshWorld = new World(catalog);
        var freshMover = freshWorld.Create();
        freshWorld.Set(freshMover, new Name { Value = "mover" });
        freshWorld.Set(freshMover, new Position { X = 100f, Y = 0f });
        freshWorld.Set(freshMover, new AutoMover { Origin = 100f, Range = 10f, Speed = 2f, Direction = 1f, Axis = 0 });
        var freshPinned = freshWorld.Create();
        freshWorld.Set(freshPinned, new Name { Value = "pinned" });
        freshWorld.Set(freshPinned, new Position { X = 50f, Y = 50f });
        freshWorld.Set(freshPinned, new AutoMover { Origin = 50f, Range = 0f, Speed = 5f, Direction = 1f, Axis = 0 });
        var freshLift = freshWorld.Create();
        freshWorld.Set(freshLift, new Name { Value = "lift" });
        freshWorld.Set(freshLift, new Position { X = 0f, Y = 100f });
        freshWorld.Set(freshLift, new Size { W = 32f, H = 8f });
        freshWorld.Set(freshLift, new OneWaySolid());
        freshWorld.Set(freshLift, new AutoMover { Origin = 100f, Range = 20f, Speed = 1f, Direction = -1f, Axis = 1 });
        var freshRider = freshWorld.Create();
        freshWorld.Set(freshRider, new Name { Value = "rider" });
        freshWorld.Set(freshRider, new Position { X = 8f, Y = 90f });
        freshWorld.Set(freshRider, new Size { W = 8f, H = 8f });
        freshWorld.Set(freshRider, new Velocity { X = 0f, Y = 0f });
        var freshSession = new HeadlessSession(freshWorld, schedule, null, startTick: 0, seed: 0);
        for (var i = 0; i < 15; i++) freshSession.Step();

        AssertNear(world.Get<Position>(mover).X, freshWorld.Get<Position>(freshMover).X, "mover deterministic");
        AssertNear(world.Get<Position>(lift).Y, freshWorld.Get<Position>(freshLift).Y, "lift deterministic");
        AssertNear(riderPos.Y, freshWorld.Get<Position>(freshRider).Y, "rider deterministic");
    }

    private sealed record TestItem(string Id, string Name, int Price, string[] Tags);
    private sealed record TestIngredient(string Item, int Count);
    private sealed record TestRecipe(string Result, TestIngredient[] Inputs);

    private static TestItem ReadItem(ContentRow row)
    {
        row.Only("id", "name", "price", "tags");
        return new TestItem(
            row.RequireString("id"),
            row.RequireString("name"),
            row.RequireInt32("price"),
            row.OptionalStringArray("tags").ToArray());
    }

    private static TestRecipe ReadRecipe(ContentRow row)
    {
        row.Only("id", "result", "inputs");
        var inputs = row.RequireRows("inputs")
            .Select(input =>
            {
                input.Only("item", "count");
                return new TestIngredient(input.RequireString("item"), input.RequireInt32("count"));
            })
            .ToArray();
        return new TestRecipe(row.RequireString("result"), inputs);
    }

    private static void ContentTableLoading()
    {
        const string json = """
            {
              "rows": [
                { "id": "wood", "name": "Wood", "price": 5, "tags": ["basic"] },
                { "id": "iron", "name": "Iron", "price": 20 },
                { "id": "gold", "name": "Gold", "price": 100, "tags": [] }
              ]
            }
            """;

        var table = ContentLoader.FromJson(json, ReadItem, "items.json");
        AssertEqual(3, table.Count, "row count");
        AssertEqual("wood", table.Entries[0].Id, "file order preserved (first)");
        AssertEqual("gold", table.Entries[2].Id, "file order preserved (last)");
        AssertNear(20f, table.Get("iron").Price, "Get by id");
        AssertNear(5f, table.Entries[0].Value.Price, "entry value");
        Assert(table.Contains("wood"), "Contains hit");
        Assert(!table.TryGet("nope", out _), "TryGet miss");
        Assert(table.TryGet("gold", out var gold), "TryGet hit");
        AssertEqual(0, gold.Tags.Length, "explicit empty array");
        AssertEqual(1, table.Get("wood").Tags.Length, "optional string array");
        var missing = AssertThrows<KeyNotFoundException>(() => table.Get("nope"));
        Assert(missing.Message.Contains("items.json"), "Get miss names the source");

        // Optional accessors forgive absent fields (and JSON null), never types.
        const string sparse = """{ "rows": [ { "id": "a", "name": "A", "price": 1, "tags": null } ] }""";
        var sparseTable = ContentLoader.FromJson(sparse, ReadItem);
        Assert(sparseTable.Get("a").Tags.Length == 0, "null reads as absent for arrays");
        const string noTags = """{ "rows": [ { "id": "a", "name": "A", "price": 1 } ] }""";
        Assert(ContentLoader.FromJson(noTags, ReadItem).Get("a").Tags.Length == 0, "absent reads as empty");
        const string optScalar = """{ "rows": [ { "id": "a", "name": null, "price": 1 } ] }""";
        AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson(optScalar, ReadItem), "required field rejects null");

        // The loud validation matrix: every contract violation fails the load
        // with source + path context.
        const string badJson = "{ rows: nope";
        var bad = AssertThrows<InvalidDataException>(() => ContentLoader.FromJson(badJson, ReadItem, "items.json"));
        Assert(bad.Message.Contains("items.json") && bad.Message.Contains("invalid JSON"), "bad JSON names the source");

        var arrayRoot = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("[1,2]", ReadItem, "items.json"));
        Assert(arrayRoot.Message.Contains("table root must be an object"), "array root rejected");

        var noRows = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("{}", ReadItem, "items.json"));
        Assert(noRows.Message.Contains("missing required field 'rows'"), "missing rows field");

        var rowsObject = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": {} }""", ReadItem, "items.json"));
        Assert(rowsObject.Message.Contains("field 'rows' must be an array"), "rows must be an array");

        var rowScalar = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ 7 ] }""", ReadItem, "items.json"));
        Assert(rowScalar.Message.Contains("rows[0]") && rowScalar.Message.Contains("each row must be an object"),
            "row must be an object");

        var noId = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "name": "A", "price": 1 } ] }""", ReadItem, "items.json"));
        Assert(noId.Message.Contains("rows[0]") && noId.Message.Contains("missing required field 'id'"),
            "missing id is loud");

        var emptyId = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "", "name": "A", "price": 1 } ] }""", ReadItem, "items.json"));
        Assert(emptyId.Message.Contains("row id must not be empty"), "empty id is loud");

        var dupe = AssertThrows<InvalidDataException>(() => ContentLoader.FromJson(
            """{ "rows": [ { "id": "a", "name": "A", "price": 1 }, { "id": "a", "name": "B", "price": 2 } ] }""",
            ReadItem, "items.json"));
        Assert(dupe.Message.Contains("rows[1]") && dupe.Message.Contains("duplicate row id 'a'"),
            "duplicate id names both rows");

        var unknown = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "a", "name": "A", "price": 1, "prcie": 2 } ] }""",
                ReadItem, "items.json"));
        Assert(unknown.Message.Contains("unknown field 'prcie'"), "unknown field (typo) is loud");

        var missingField = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "a", "price": 1 } ] }""", ReadItem, "items.json"));
        Assert(missingField.Message.Contains("rows[0]") && missingField.Message.Contains("missing required field 'name'"),
            "missing row field is loud");

        var wrongType = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "a", "name": "A", "price": "1" } ] }""", ReadItem, "items.json"));
        Assert(wrongType.Message.Contains("field 'price' must be a 32-bit integer"), "string price is loud");

        var floaty = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "a", "name": "A", "price": 3.0 } ] }""", ReadItem, "items.json"));
        Assert(floaty.Message.Contains("field 'price' must be a 32-bit integer"), "3.0 is not an integer");

        var stringNotNumber = AssertThrows<InvalidDataException>(
            () => ContentLoader.FromJson("""{ "rows": [ { "id": "a", "name": 7, "price": 1 } ] }""", ReadItem, "items.json"));
        Assert(stringNotNumber.Message.Contains("field 'name' must be a string"), "number name is loud");

        // Nested rows carry the full path: rows[1].inputs[0].
        const string recipeJson = """
            {
              "rows": [
                { "id": "torch", "result": "torch", "inputs": [ { "item": "wood", "count": 1 } ] },
                { "id": "ingot", "result": "ingot", "inputs": [ { "item": "iron", "count": "2" } ] }
              ]
            }
            """;
        var nested = AssertThrows<InvalidDataException>(() => ContentLoader.FromJson(recipeJson, ReadRecipe, "recipes.json"));
        Assert(nested.Message.Contains("rows[1].inputs[0]") && nested.Message.Contains("field 'count'"),
            "nested error carries the full path");

        var recipes = ContentLoader.FromJson(recipeJson.Replace(@"""count"": ""2""", @"""count"": 2"), ReadRecipe, "recipes.json");
        AssertEqual("ingot", recipes.Get("ingot").Result, "nested rows load");
        AssertEqual(1, recipes.Get("torch").Inputs[0].Count, "nested row values");

        // Determinism: the same bytes load to the same table every time.
        var again = ContentLoader.FromJson(json, ReadItem, "items.json");
        AssertEqual(table.Entries.Count, again.Entries.Count, "reload count");
        for (var i = 0; i < table.Entries.Count; i++)
        {
            AssertEqual(table.Entries[i].Id, again.Entries[i].Id, "reload id order");
            AssertEqual(table.Entries[i].Value.Name, again.Entries[i].Value.Name, "reload value");
        }

        // Raw detaches the element; it stays readable after the load.
        var rawRow = ContentLoader.FromJson(
            """{ "rows": [ { "id": "a", "extra": { "deep": [ 1, 2 ] } } ] }""",
            row => row.Raw("extra"), "raw.json");
        AssertEqual(2, rawRow.Get("a").GetProperty("deep").GetArrayLength(), "raw clone outlives the load");
    }

    // --- Content samples: two structurally different game types sharing one
    // pipeline (scope.md gap 7: sample + schema convention, shape-agnostic).
    private sealed record ItemRow(string Id, string Name, int Price, string[] Tags);
    private sealed record IngredientRow(string Item, int Count);
    private sealed record RecipeRow(string Id, string Result, int ResultCount, IngredientRow[] Inputs, int Seconds);
    private sealed record ChoiceRow(string Label, string Next);
    private sealed record DialogueRow(
        string Id, string Speaker, string Portrait, string[] Lines,
        string? Next, ChoiceRow[] Choices, string? Ending, bool SavePoint);

    private static ItemRow ReadItemRow(ContentRow row)
    {
        row.Only("id", "name", "price", "tags");
        return new ItemRow(row.RequireString("id"), row.RequireString("name"),
            row.RequireInt32("price"), row.OptionalStringArray("tags").ToArray());
    }

    private static RecipeRow ReadRecipeRow(ContentRow row)
    {
        row.Only("id", "result", "resultCount", "inputs", "seconds");
        var inputs = row.RequireRows("inputs").Select(input =>
        {
            input.Only("item", "count");
            return new IngredientRow(input.RequireString("item"), input.RequireInt32("count"));
        }).ToArray();
        return new RecipeRow(row.RequireString("id"), row.RequireString("result"),
            row.RequireInt32("resultCount"), inputs, row.OptionalInt32("seconds") ?? 0);
    }

    private static DialogueRow ReadDialogueRow(ContentRow row)
    {
        row.Only("id", "speaker", "portrait", "lines", "next", "choices", "ending", "savePoint");
        var choices = row.OptionalRows("choices").Select(choice =>
        {
            choice.Only("label", "next");
            return new ChoiceRow(choice.RequireString("label"), choice.RequireString("next"));
        }).ToArray();
        return new DialogueRow(row.RequireString("id"), row.RequireString("speaker"),
            row.OptionalString("portrait") ?? "", row.RequireStringArray("lines").ToArray(),
            row.OptionalString("next"), choices, row.OptionalString("ending"),
            row.OptionalBoolean("savePoint") ?? false);
    }

    // Second-pass validation is game-side by design (the engine owns shape and
    // id uniqueness; cross-table and business rules stay with the game).
    private static void ValidateRecipes(ContentTable<ItemRow> items, ContentTable<RecipeRow> recipes)
    {
        foreach (var entry in recipes.Entries)
        {
            var recipe = entry.Value;
            if (!items.Contains(recipe.Result))
                throw new InvalidDataException($"{recipes.Source}: recipe '{entry.Id}' results in unknown item '{recipe.Result}'");
            foreach (var input in recipe.Inputs)
            {
                if (!items.Contains(input.Item))
                    throw new InvalidDataException(
                        $"{recipes.Source}: recipe '{entry.Id}' consumes unknown item '{input.Item}'");
            }
        }
    }

    private static void ValidateDialogue(ContentTable<DialogueRow> nodes)
    {
        foreach (var entry in nodes.Entries)
        {
            var node = entry.Value;
            var exits = (node.Next is null ? 0 : 1) + (node.Choices.Length > 0 ? 1 : 0) + (node.Ending is null ? 0 : 1);
            if (exits != 1)
                throw new InvalidDataException(
                    $"{nodes.Source}: node '{entry.Id}' must have exactly one of next/choices/ending");
            var targets = node.Choices.Select(choice => choice.Next)
                .Concat(node.Next is null ? Array.Empty<string>() : new[] { node.Next });
            foreach (var target in targets)
            {
                if (!nodes.Contains(target))
                    throw new InvalidDataException(
                        $"{nodes.Source}: node '{entry.Id}' points at unknown node '{target}'");
            }
        }
    }

    private static void ContentSampleTables()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");

        // Farm type: flat rows + nested ingredient rows + cross-table references.
        var items = ContentLoader.LoadFile(Path.Combine(root, "examples", "content-items.json"), ReadItemRow);
        var recipes = ContentLoader.LoadFile(Path.Combine(root, "examples", "content-recipes.json"), ReadRecipeRow);
        AssertEqual(5, items.Count, "item rows load");
        AssertEqual(3, recipes.Count, "recipe rows load");
        AssertNear(80f, items.Get("bread").Price, "lookup by id");
        AssertEqual(2, recipes.Get("kitchen-salad").Inputs.Length, "nested ingredient rows");
        AssertEqual("tomato", recipes.Get("kitchen-salad").Inputs[0].Item, "nested row values");
        ValidateRecipes(items, recipes); // shipped examples pass the reference check

        // VN type: nested choices, optional fields, node self-references.
        var dialogue = ContentLoader.LoadFile(Path.Combine(root, "examples", "content-dialogue.json"), ReadDialogueRow);
        AssertEqual(5, dialogue.Count, "dialogue nodes load");
        var choice = dialogue.Get("choice-1");
        AssertEqual(3, choice.Choices.Length, "nested choice rows");
        AssertEqual("stargaze", choice.Choices[0].Next, "choice targets");
        AssertEqual("", dialogue.Get("intro").Portrait, "optional string defaults");
        Assert(dialogue.Get("intro").Next == "choice-1", "optional string present");
        Assert(dialogue.Get("stargaze").Choices.Length == 0, "absent choices read empty");
        Assert(dialogue.Get("stargaze").Ending == "meteor", "ending branch");
        Assert(dialogue.Get("intro").SavePoint, "optional bool present");
        ValidateDialogue(dialogue); // shipped example passes the reference check

        // Negative: second-pass validators catch broken references (game-side).
        var badRecipe = ContentLoader.FromJson(
            """{ "rows": [ { "id": "r", "result": "unicorn", "resultCount": 1, "inputs": [ { "item": "wheat", "count": 1 } ] } ] }""",
            ReadRecipeRow, "recipes.json");
        var badResult = AssertThrows<InvalidDataException>(() => ValidateRecipes(items, badRecipe));
        Assert(badResult.Message.Contains("'r'") && badResult.Message.Contains("unicorn"),
            "unknown result item is named");

        var badInput = ContentLoader.FromJson(
            """{ "rows": [ { "id": "r", "result": "flour", "resultCount": 1, "inputs": [ { "item": "unicorn", "count": 1 } ] } ] }""",
            ReadRecipeRow, "recipes.json");
        var badInputError = AssertThrows<InvalidDataException>(() => ValidateRecipes(items, badInput));
        Assert(badInputError.Message.Contains("unicorn"), "unknown input item is named");

        var dangling = ContentLoader.FromJson(
            """{ "rows": [ { "id": "a", "speaker": "S", "lines": [ "x" ], "next": "nowhere" } ] }""",
            ReadDialogueRow, "dialogue.json");
        var danglingError = AssertThrows<InvalidDataException>(() => ValidateDialogue(dangling));
        Assert(danglingError.Message.Contains("'a'") && danglingError.Message.Contains("nowhere"),
            "dangling node reference is named");

        var twoExits = ContentLoader.FromJson(
            """{ "rows": [ { "id": "a", "speaker": "S", "lines": [ "x" ], "next": "a", "ending": "e" } ] }""",
            ReadDialogueRow, "dialogue.json");
        var twoExitsError = AssertThrows<InvalidDataException>(() => ValidateDialogue(twoExits));
        Assert(twoExitsError.Message.Contains("exactly one of next/choices/ending"),
            "business rule stays game-side and loud");

        var noExit = ContentLoader.FromJson(
            """{ "rows": [ { "id": "a", "speaker": "S", "lines": [ "x" ] } ] }""",
            ReadDialogueRow, "dialogue.json");
        AssertThrows<InvalidDataException>(() => ValidateDialogue(noExit), "a node without an exit is loud");
    }

    private static void SpatialHashRules()
    {
        var hash = new SpatialHash(10f);
        hash.Insert(3, new RectF(0f, 0f, 5f, 5f));
        hash.Insert(1, new RectF(2f, 2f, 5f, 5f));
        hash.Insert(2, new RectF(100f, 100f, 5f, 5f));

        AssertEqual("1,3", string.Join(",", hash.Query(new RectF(0f, 0f, 10f, 10f))), "query is sorted and exact");

        // The same shapes inserted in another order give the same answer.
        var shuffled = new SpatialHash(10f);
        shuffled.Insert(2, new RectF(100f, 100f, 5f, 5f));
        shuffled.Insert(1, new RectF(2f, 2f, 5f, 5f));
        shuffled.Insert(3, new RectF(0f, 0f, 5f, 5f));
        AssertEqual("1,3", string.Join(",", shuffled.Query(new RectF(0f, 0f, 10f, 10f))), "insertion order does not matter");

        hash.Insert(1, new RectF(100f, 100f, 5f, 5f));
        AssertEqual("3", string.Join(",", hash.Query(new RectF(0f, 0f, 10f, 10f))), "insert replaces");
        Assert(hash.Remove(3), "remove");
        AssertEqual(0, hash.Query(new RectF(0f, 0f, 10f, 10f)).Count, "empty query");
    }

    private static void TilemapRules()
    {
        var map = new TilemapData(3, 2, 16f);
        map.SetTile(2, 1, 7);

        AssertEqual(7, (int)map.TileAt(2, 1), "tile value");
        AssertEqual(0, (int)map.TileAt(9, 9), "out of bounds is empty");
        Assert(map.SolidAt(2, 1) && !map.SolidAt(0, 0), "solid checks");
        Assert(map.SolidAtWorld(33f, 17f) && !map.SolidAtWorld(5f, 5f), "world coordinate lookup");
        AssertEqual("32,16 16x16", $"{map.TileRect(2, 1).X},{map.TileRect(2, 1).Y} {map.TileRect(2, 1).Width}x{map.TileRect(2, 1).Height}", "tile rect");

        var json = WriteResource(TilemapData.Codec, map);
        Assert(json.StartsWith("{\"Width\":3,\"Height\":2,\"TileSize\":16,\"Tiles\":[0,0,0,0,0,7]}", StringComparison.Ordinal),
            "canonical tilemap JSON");
        var restored = TilemapData.Codec.Read(ParseElement(json));
        AssertEqual(7, (int)restored.TileAt(2, 1), "codec roundtrip");

        // Tilemaps are world resources: the whole grid is snapshot state.
        var world = DemoGame.CreateWorld();
        world.DeclareResource("tilemap", map, TilemapData.Codec);
        var snapshot = world.ExportState(tick: 0, rngState: 0);
        var resumed = DemoGame.CreateWorld();
        resumed.DeclareResource("tilemap", new TilemapData(3, 2, 16f), TilemapData.Codec);
        resumed.ImportState(snapshot);
        AssertEqual(7, (int)resumed.GetResource<TilemapData>("tilemap").TileAt(2, 1), "tilemap survives snapshots");
    }

    private static void TilemapLayersRules()
    {
        // Construction: empty stack, collision on per layer by default.
        var stack = new TilemapLayers(3, 2, 16f, 2);
        AssertEqual(2, stack.LayerCount, "layer count");
        AssertEqual(3, stack.Width, "shared width");
        AssertNear(16f, stack.TileSize, "shared tile size");
        Assert(stack.UsesCollision(0) && stack.UsesCollision(1), "collision defaults to on");
        AssertThrows<ArgumentOutOfRangeException>(() => new TilemapLayers(3, 2, 16f, 0), "zero layers rejected");
        AssertThrows<ArgumentOutOfRangeException>(() => stack.Layer(2), "out-of-range layer rejected");

        // Per-layer values, composite solid = OR of colliding layers.
        stack.SetTile(0, 2, 1, 7);
        stack.SetTile(1, 0, 0, 5);
        AssertEqual(7, (int)stack.TileAt(0, 2, 1), "layer 0 value");
        AssertEqual(5, (int)stack.TileAt(1, 0, 0), "layer 1 value");
        Assert(stack.SolidAt(2, 1) && stack.SolidAt(0, 0), "composite over both layers");
        Assert(!stack.SolidAt(1, 1), "empty cell is not solid");
        Assert(stack.SolidAtWorld(33f, 17f), "world coordinate composite lookup");

        // The collision toggle changes the composite answer per layer.
        stack.SetCollision(1, false);
        Assert(!stack.SolidAt(0, 0), "turned-off layer stops colliding");
        Assert(stack.SolidAt(2, 1), "other layers still collide");
        AssertEqual(5, (int)stack.TileAt(1, 0, 0), "toggle changes collision, not tiles");
        stack.SetCollision(1, true);

        // Canonical codec JSON and roundtrip.
        var json = WriteResource(TilemapLayers.Codec, stack);
        AssertEqual(
            "{\"Width\":3,\"Height\":2,\"TileSize\":16,\"Layers\":" +
            "[{\"Tiles\":[0,0,0,0,0,7],\"Collision\":true},{\"Tiles\":[5,0,0,0,0,0],\"Collision\":true}]}",
            json, "canonical tilemap stack JSON");
        var restored = TilemapLayers.Codec.Read(ParseElement(json));
        AssertEqual(7, (int)restored.TileAt(0, 2, 1), "codec roundtrip layer 0");
        AssertEqual(5, (int)restored.TileAt(1, 0, 0), "codec roundtrip layer 1");
        Assert(restored.UsesCollision(1), "codec roundtrip collision flag");

        // The stack constructor copies grids and validates shapes.
        var first = new TilemapData(2, 1, 8f, new byte[] { 1, 0 });
        var second = new TilemapData(2, 1, 8f, new byte[] { 0, 2 });
        var copy = new TilemapLayers(new[] { first, second }, new[] { true, false });
        first.SetTile(0, 0, 9);
        AssertEqual(1, (int)copy.TileAt(0, 0, 0), "grids are copied, not aliased");
        Assert(!copy.UsesCollision(1), "explicit collision flags");
        AssertThrows<ArgumentException>(
            () => new TilemapLayers(new[] { first, new TilemapData(3, 1, 8f) }), "shape mismatch rejected");
        AssertThrows<ArgumentException>(
            () => new TilemapLayers(new[] { first, second }, new[] { true }), "flag count mismatch rejected");

        // The stack is world resource state and survives snapshots.
        var world = DemoGame.CreateWorld();
        world.DeclareResource("map", stack, TilemapLayers.Codec);
        var snapshot = world.ExportState(tick: 0, rngState: 0);
        var resumed = DemoGame.CreateWorld();
        resumed.DeclareResource("map", new TilemapLayers(3, 2, 16f, 2), TilemapLayers.Codec);
        resumed.ImportState(snapshot);
        var loaded = resumed.GetResource<TilemapLayers>("map");
        AssertEqual(7, (int)loaded.TileAt(0, 2, 1), "stack survives snapshots");

        // One layer with collision on is exactly the single-layer behaviour.
        var single = new TilemapData(3, 2, 16f, new byte[] { 0, 0, 0, 0, 0, 7 });
        var one = new TilemapLayers(new[] { single });
        foreach (var (x, y) in new[] { (0, 0), (2, 1), (2, 0), (-1, 0) })
            AssertEqual(single.SolidAt(x, y), one.SolidAt(x, y), $"solid parity at {x},{y}");
        Collision.AabbTilemap(new RectF(34f, 18f, 8f, 8f), single, out var singleX, out var singleY);
        Collision.AabbTilemap(new RectF(34f, 18f, 8f, 8f), one, out var oneX, out var oneY);
        AssertNear(singleX, oneX, "push parity x");
        AssertNear(singleY, oneY, "push parity y");

        // Composite minimal push over the union of colliding layers.
        var union = new TilemapLayers(3, 2, 16f, 2);
        union.SetTile(1, 2, 1, 7);
        Assert(Collision.AabbTilemap(new RectF(34f, 18f, 8f, 8f), union, out var pushX, out var pushY), "stack push hits");
        AssertNear(10f, pushX, "minimal push x (tie breaks on X)");
        AssertNear(0f, pushY, "minimal push y");
        union.SetCollision(1, false);
        Assert(!Collision.AabbTilemap(new RectF(34f, 18f, 8f, 8f), union, out _, out _), "turned-off layer stops pushing");
    }

    private static void TilemapLayerExtraction()
    {
        // Three 2x2 layers sharing one draw Layer: list order stacks via SortKey,
        // so the layers go bottom (flat) to top (props).
        var flat = new TilemapData(2, 2, 16f, new byte[] { 0, 5, 0, 0 });
        var ground = new TilemapData(2, 2, 16f, new byte[] { 1, 2, 0, 0 });
        var props = new TilemapData(2, 2, 16f, new byte[] { 3, 0, 7, 0 });
        var groundAtlas = new TilesetAtlas("ground.png", columns: 4, tileWidth: 16, tileHeight: 16);
        var propsAtlas = new TilesetAtlas("props.png", columns: 2, tileWidth: 16, tileHeight: 16);
        var orientations = new TileOrientations(2, 2);
        orientations.Set(0, 0, 2, true, false);

        var layers = new[]
        {
            new TilemapRenderLayer(flat, null, null, 0x00FF00FF, 3),
            new TilemapRenderLayer(ground, groundAtlas, null, 0xFFFFFFFF, 3),
            new TilemapRenderLayer(props, propsAtlas, orientations, 0x112233FF, 3)
        };

        var world = DemoGame.CreateWorld();

        // Viewport 32x16 keeps row 1 out: camera culling works per layer.
        var frame = FrameExtractor.Extract(world, 32, 16, default, layers);
        AssertEqual(4, frame.Commands.Count, "camera culling drops the row 1 tiles");
        var names = frame.Commands.Select(c => c.EntityName).ToHashSet();
        Assert(names.SetEquals(new[] { "tile.0.1.0", "tile.1.0.0", "tile.1.1.0", "tile.2.0.0" }), "stack names are tile.L.X.Y");

        // SortKey = list index: the last layer paints over the earlier ones.
        AssertEqual("tile.2.0.0", frame.Commands[^1].EntityName, "top layer sorts last");
        AssertEqual(2f, frame.Commands[^1].SortKey, "top layer sort key");
        AssertEqual("tile.0.1.0", frame.Commands[0].EntityName, "bottom layer sorts first");
        AssertEqual(0f, frame.Commands[0].SortKey, "bottom layer sort key");

        // Each layer resolves tiles through its own atlas.
        var groundFirst = frame.Commands.Single(c => c.EntityName == "tile.1.0.0");
        AssertEqual("ground.png", groundFirst.Texture, "layer 1 atlas texture");
        AssertNear(0f, groundFirst.Source.X, "layer 1 local id 0 source x");
        AssertNear(0f, groundFirst.Source.Y, "layer 1 local id 0 source y");
        var propsFirst = frame.Commands.Single(c => c.EntityName == "tile.2.0.0");
        AssertEqual("props.png", propsFirst.Texture, "layer 2 atlas texture");
        AssertNear(0f, propsFirst.Source.X, "layer 2 local id 2 source x (2 columns)");
        AssertNear(16f, propsFirst.Source.Y, "layer 2 local id 2 source y (2 columns)");
        AssertNear(180f, propsFirst.Rotation, "per-layer orientations apply");
        Assert(propsFirst.FlipX, "per-layer flip applies");
        AssertEqual(0x112233FFu, propsFirst.Color, "per-layer colour");

        // No atlas falls back to the flat colour with no texture.
        var flatTile = frame.Commands.Single(c => c.EntityName == "tile.0.1.0");
        AssertEqual(null, flatTile.Texture, "flat layer keeps no texture");
        AssertEqual(0x00FF00FFu, flatTile.Color, "flat layer colour");

        // A shifted camera culls columns instead.
        var shifted = FrameExtractor.Extract(world, 32, 16, new Camera { X = 16f }, layers);
        Assert(shifted.Commands.Select(c => c.EntityName).ToHashSet().SetEquals(new[] { "tile.0.1.0", "tile.1.1.0" }),
            "shifted camera shows only column 1");

        // The single-layer overload keeps the historical names and keys.
        var single = FrameExtractor.Extract(world, 32, 16, default, tiles: ground, tileset: groundAtlas);
        Assert(single.Commands.Select(c => c.EntityName).ToHashSet().SetEquals(new[] { "tile.0.0", "tile.1.0" }),
            "single-layer names stay tile.X.Y");
        Assert(single.Commands.All(c => c.SortKey == 0f), "single-layer sort keys stay 0");

        // An empty stack draws no tiles.
        var bare = FrameExtractor.Extract(world, 32, 16, default, Array.Empty<TilemapRenderLayer>());
        AssertEqual(0, bare.Commands.Count, "empty stack draws nothing");

        // With the opaque flat layer on top of the same cell, occlusion
        // culling drops the covered lower tile (pixel-equivalent, no pixels
        // change) and says why.
        var reversed = new[]
        {
            new TilemapRenderLayer(props, propsAtlas, orientations, 0x112233FF, 3),
            new TilemapRenderLayer(ground, groundAtlas, null, 0xFFFFFFFF, 3),
            new TilemapRenderLayer(flat, null, null, 0x00FF00FF, 3)
        };
        var culled = FrameExtractor.Extract(world, 32, 16, default, reversed);
        AssertEqual(3, culled.Commands.Count, "opaque top layer occludes the covered tile");
        Assert(!culled.Commands.Any(c => c.EntityName == "tile.1.1.0"), "the covered ground tile is culled");
        AssertEqual("Occluded", culled.NotDrawn.Single(n => n.EntityName == "tile.1.1.0").Code, "occlusion reason code");
    }

    private static void GridPathfinding()
    {
        // Straight line: 5x1 corridor; the path includes start and goal.
        var corridor = new bool[] { true, true, true, true, true };
        var path = new List<(int X, int Y)>();
        Assert(GridPathfinder.FindPath(corridor, 5, 1, 0, 0, 4, 0, path), "corridor path found");
        AssertEqual("0,0 1,0 2,0 3,0 4,0", string.Join(" ", path.Select(p => $"{p.X},{p.Y}")), "corridor path");

        // Start == goal is the one-point path.
        Assert(GridPathfinder.FindPath(corridor, 5, 1, 2, 0, 2, 0, path), "trivial path found");
        AssertEqual(1, path.Count, "trivial path is one point");

        // Detour around a two-cell wall: optimal 8 steps, all orthogonal.
        var detour = new bool[5 * 3];
        Array.Fill(detour, true);
        detour[0 * 5 + 2] = false;
        detour[1 * 5 + 2] = false;
        Assert(GridPathfinder.FindPath(detour, 5, 3, 0, 0, 4, 0, path), "detour found");
        AssertEqual(9, path.Count, "detour is the optimal 8 steps");
        AssertEqual("0,0", $"{path[0].X},{path[0].Y}", "path starts at start");
        AssertEqual("4,0", $"{path[^1].X},{path[^1].Y}", "path ends at goal");
        for (var i = 1; i < path.Count; i++)
            AssertEqual(1, Math.Abs(path[i].X - path[i - 1].X) + Math.Abs(path[i].Y - path[i - 1].Y),
                $"step {i} is orthogonal");

        // Determinism: repeated calls return the identical path.
        var again = new List<(int X, int Y)>();
        GridPathfinder.FindPath(detour, 5, 3, 0, 0, 4, 0, again);
        AssertEqual(string.Join(" ", path), string.Join(" ", again), "repeated search is identical");

        // Symmetric tie: two optimal paths around a centre wall; the total
        // order (f, h, y, x) deterministically picks the top-left one.
        var maze = new bool[3 * 3];
        Array.Fill(maze, true);
        maze[1 * 3 + 1] = false;
        Assert(GridPathfinder.FindPath(maze, 3, 3, 0, 1, 2, 1, path), "symmetric maze path found");
        AssertEqual("0,1 0,0 1,0 2,0 2,1", string.Join(" ", path.Select(p => $"{p.X},{p.Y}")), "ties break top-left");

        // Disconnected goal: false, and the list is cleared.
        var walled = new bool[5 * 3];
        Array.Fill(walled, true);
        for (var y = 0; y < 3; y++) walled[y * 5 + 2] = false;
        path.Add((9, 9));
        Assert(!GridPathfinder.FindPath(walled, 5, 3, 0, 0, 4, 0, path), "disconnected goal refused");
        AssertEqual(0, path.Count, "no-path clears the list");

        // Unwalkable or out-of-bounds endpoints are refused the same way.
        Assert(!GridPathfinder.FindPath(maze, 3, 3, 1, 1, 2, 1, path), "unwalkable start refused");
        Assert(!GridPathfinder.FindPath(maze, 3, 3, -1, 0, 2, 1, path), "out-of-bounds start refused");
        AssertEqual(0, path.Count, "refused calls keep the list empty");
        AssertThrows<ArgumentException>(
            () => GridPathfinder.FindPath(new bool[4], 3, 3, 0, 0, 1, 1, path), "grid size mismatch rejected");

        // 8-connected: diagonals hop, but never cut corners.
        var open2 = new bool[2 * 2];
        Array.Fill(open2, true);
        Assert(GridPathfinder.FindPath(open2, 2, 2, 0, 0, 1, 1, path, new GridPathOptions(AllowDiagonal: true)),
            "diagonal hop found");
        AssertEqual(2, path.Count, "diagonal hop is one step");
        var corner = new bool[] { true, false, false, true };
        Assert(!GridPathfinder.FindPath(corner, 2, 2, 0, 0, 1, 1, path, new GridPathOptions(AllowDiagonal: true)),
            "corner cutting refused");
        Assert(!GridPathfinder.FindPath(corner, 2, 2, 0, 0, 1, 1, path), "4-connected cannot hop either");

        // Octile steps are optimal on the open diagonal.
        var field = new bool[5 * 5];
        Array.Fill(field, true);
        Assert(GridPathfinder.FindPath(field, 5, 5, 0, 0, 4, 4, path, new GridPathOptions(AllowDiagonal: true)),
            "diagonal field path found");
        AssertEqual(5, path.Count, "five points: four diagonal steps");

        // Expansion budget: a blown budget refuses even a reachable goal.
        Assert(!GridPathfinder.FindPath(detour, 5, 3, 0, 0, 4, 0, path, new GridPathOptions(MaxExpansions: 1)),
            "blown budget refuses");
        AssertEqual(0, path.Count, "budget refusal keeps the list empty");
        Assert(GridPathfinder.FindPath(detour, 5, 3, 0, 0, 4, 0, path, new GridPathOptions(MaxExpansions: 20)),
            "budget fits: path found");

        // The stack overload walks the composite collision mask: turning a
        // collision layer off straightens the route.
        var stack = new TilemapLayers(3, 3, 16f, 2);
        stack.SetTile(1, 1, 1, 5);
        Assert(GridPathfinder.FindPath(stack, 0, 1, 2, 1, path), "stack route found");
        AssertEqual(5, path.Count, "stack route detours around the wall");
        stack.SetCollision(1, false);
        Assert(GridPathfinder.FindPath(stack, 0, 1, 2, 1, path), "stack route after toggling");
        AssertEqual(3, path.Count, "turned-off collision layer straightens the route");
    }

    private static void CameraExtraction()
    {
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);

        var origin = FrameExtractor.Extract(world, 320, 180, default);
        var shifted = FrameExtractor.Extract(world, 320, 180, new Camera { X = 40f, Y = 0f });

        var before = DemoGame.DiagnoseVisibility(world, origin, "player");
        var after = DemoGame.DiagnoseVisibility(world, shifted, "player");
        AssertNear(40f, before.Command!.Value.Bounds.X, "world x at camera origin");
        AssertNear(0f, after.Command!.Value.Bounds.X, "screen x after camera shift");

        AssertEqual("Offscreen", DemoGame.DiagnoseVisibility(world, origin, "offscreen.sign").Code, "offscreen at camera origin");
        Assert(DemoGame.DiagnoseVisibility(world, shifted, "offscreen.sign").Drawn, "camera brings it on screen");
    }

    private static void StdSystems()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new AnimatorCodec());
        var world = new World(catalog);

        var mover = world.Create();
        world.Set(mover, new Name { Value = "mover" });
        world.Set(mover, new Position { X = 1f, Y = 2f });
        world.Set(mover, new Velocity { X = 3f, Y = -1f });

        var looped = world.Create();
        world.Set(looped, new Name { Value = "looped" });
        world.Set(looped, new Animator { FrameCount = 3, TicksPerFrame = 2, Loop = true });
        var once = world.Create();
        world.Set(once, new Name { Value = "once" });
        world.Set(once, new Animator { FrameCount = 3, TicksPerFrame = 2, Loop = false });

        var schedule = new Schedule().Add(new MovementSystem()).Add(new AnimationSystem());
        var session = new HeadlessSession(world, schedule, null, startTick: 0, seed: 0);
        for (var i = 0; i < 6; i++) session.Step();

        var position = world.Get<Position>(mover);
        AssertNear(19f, position.X, "movement x after 6 ticks");
        AssertNear(-4f, position.Y, "movement y after 6 ticks");

        var looping = world.Get<Animator>(looped);
        AssertEqual(0, looping.Frame, "looping frame wraps");
        Assert(!looping.Finished, "looping never finishes");

        var oneShot = world.Get<Animator>(once);
        AssertEqual(2, oneShot.Frame, "non-looping frame clamps at the last frame");
        Assert(oneShot.Finished, "non-looping finished");
        AssertEqual(1, session.Events.Events.Count(e => e.Type == "animation.finished"), "one finish event");
        AssertEqual("once", session.Events.Events.First(e => e.Type == "animation.finished").Source, "finish event source");
    }

    private static void TweenChannels()
    {
        // Every easing starts at 0 and ends at 1; BackOut overshoots in between.
        for (byte easing = 0; easing < TweenEase.Count; easing++)
        {
            AssertNear(0f, TweenEase.Apply(easing, 0f), $"easing {easing} starts at 0", 1e-6f);
            AssertNear(1f, TweenEase.Apply(easing, 1f), $"easing {easing} ends at 1", 1e-6f);
        }
        AssertNear(0.75f, TweenEase.Apply(TweenEase.QuadOut, 0.5f), "quad out midpoint");
        Assert(TweenEase.Apply(TweenEase.BackOut, 0.7f) > 1f, "back out overshoots the target");
        AssertThrows<GameQueryException>(() => TweenEase.Apply(42, 0.5f), "unknown easing is rejected");

        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new RotationCodec());
        catalog.Register(new TweenXCodec());
        catalog.Register(new TweenYCodec());
        catalog.Register(new TweenWCodec());
        catalog.Register(new TweenHCodec());
        catalog.Register(new TweenAlphaCodec());
        catalog.Register(new TweenColorCodec());
        catalog.Register(new TweenRotationCodec());
        var world = new World(catalog);

        var mover = world.Create();
        world.Set(mover, new Name { Value = "mover" });
        world.Set(mover, new Position { X = 100f, Y = 50f });
        Tweens.MoveTo(world, mover, 110f, 60f, 10, TweenEase.QuadOut);

        var looper = world.Create();
        world.Set(looper, new Name { Value = "looper" });
        world.Set(looper, new Position { X = 0f, Y = 0f });
        world.Set(looper, new TweenX { From = 0f, To = 10f, Duration = 10, Mode = TweenMode.Loop });

        var yoyoer = world.Create();
        world.Set(yoyoer, new Name { Value = "yoyoer" });
        world.Set(yoyoer, new Position { X = 0f, Y = 0f });
        world.Set(yoyoer, new TweenX { From = 0f, To = 10f, Duration = 10, Mode = TweenMode.Yoyo });

        var delayed = world.Create();
        world.Set(delayed, new Name { Value = "delayed" });
        world.Set(delayed, new Position { X = 5f, Y = 0f });
        world.Set(delayed, new TweenX { From = 5f, To = 15f, Duration = 10, Delay = 5 });

        var fader = world.Create();
        world.Set(fader, new Name { Value = "fader" });
        world.Set(fader, new Position { X = 0f, Y = 0f });
        world.Set(fader, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 0.5f });
        world.Set(fader, new TweenAlpha { From = 0.5f, To = 2f, Duration = 5 });

        var underfader = world.Create();
        world.Set(underfader, new Name { Value = "underfader" });
        world.Set(underfader, new Position { X = 0f, Y = 0f });
        world.Set(underfader, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 0.5f });
        world.Set(underfader, new TweenAlpha { From = 0.5f, To = -1f, Duration = 5 });

        var grower = world.Create();
        world.Set(grower, new Name { Value = "grower" });
        world.Set(grower, new Position { X = 0f, Y = 0f });
        world.Set(grower, new Size { W = 10f, H = 10f });
        Tweens.SizeTo(world, grower, 20f, 30f, 10);

        var instant = world.Create();
        world.Set(instant, new Name { Value = "instant" });
        world.Set(instant, new Position { X = 1f, Y = 0f });
        world.Set(instant, new TweenX { From = 1f, To = 2f, Duration = 0 });

        var spinner = world.Create();
        world.Set(spinner, new Name { Value = "spinner" });
        world.Set(spinner, new Rotation { Degrees = 0f });
        Tweens.SpinTo(world, spinner, 90f, 10);

        var wrapper = world.Create();
        world.Set(wrapper, new Name { Value = "wrapper" });
        world.Set(wrapper, new Rotation { Degrees = 350f });
        world.Set(wrapper, new TweenRotation { From = 350f, To = 370f, Duration = 10 });

        var spun = world.Create();
        world.Set(spun, new Name { Value = "spun" });
        world.Set(spun, new Rotation { Degrees = 0f });
        Tweens.SpinBy(world, spun, 45f, 5, TweenEase.Linear, delayTicks: 2);

        var tinter = world.Create();
        world.Set(tinter, new Name { Value = "tinter" });
        world.Set(tinter, new Position { X = 0f, Y = 0f });
        world.Set(tinter, new Sprite { Color = 0xFF0000FF, Layer = 1, Visible = true, Alpha = 1f });
        Tweens.ColorTo(world, tinter, 0x0000FFFF, 10);

        var session = new HeadlessSession(world, new Schedule().Add(new TweenSystem()), null, startTick: 0, seed: 0);

        for (var i = 0; i < 3; i++) session.Step();
        AssertNear(105.1f, world.Get<Position>(mover).X, "quad out progress at tick 3");
        AssertNear(5f, world.Get<Position>(delayed).X, "delay holds the start value");
        AssertNear(1f, world.Get<Sprite>(fader).Alpha, "fade above range clamps early");
        AssertNear(0f, world.Get<Sprite>(underfader).Alpha, "fade below range clamps early");
        AssertNear(2f, world.Get<Position>(instant).X, "zero duration snaps immediately");
        Assert(world.Get<TweenX>(instant).Finished, "zero duration finishes");

        for (var i = 0; i < 2; i++) session.Step();
        AssertNear(107.5f, world.Get<Position>(mover).X, "quad out midpoint at tick 5");
        AssertNear(1f, world.Get<Sprite>(fader).Alpha, "fade target above 1 clamps");
        AssertNear(0f, world.Get<Sprite>(underfader).Alpha, "fade target below 0 clamps");
        AssertNear(45f, world.Get<Rotation>(spinner).Degrees, "spin progress at tick 5");
        Assert(world.Get<Sprite>(tinter).Color == 0x800080FFu, "colour bytes lerp with midpoint rounding");

        for (var i = 0; i < 5; i++) session.Step();
        AssertNear(110f, world.Get<Position>(mover).X, "once tween snaps to the target");
        AssertNear(60f, world.Get<Position>(mover).Y, "parallel y channel arrives with x");
        Assert(world.Get<TweenX>(mover).Finished, "once tween finishes");
        AssertNear(20f, world.Get<Size>(grower).W, "size w arrives");
        AssertNear(30f, world.Get<Size>(grower).H, "size h arrives");
        AssertNear(90f, world.Get<Rotation>(spinner).Degrees, "spin snaps to the target");
        Assert(world.Get<TweenRotation>(spinner).Finished, "spin finishes");
        AssertNear(370f, world.Get<Rotation>(wrapper).Degrees, "angle tween keeps value semantics through the seam");
        Assert(world.Get<TweenRotation>(wrapper).Finished, "seam spin finishes");
        AssertNear(45f, world.Get<Rotation>(spun).Degrees, "spin-by lands after its delay");
        Assert(world.Get<Sprite>(tinter).Color == 0x0000FFFFu, "colour tween snaps to the target");
        Assert(world.Get<TweenColor>(tinter).Finished, "colour tween finishes");

        for (var i = 0; i < 2; i++) session.Step();
        AssertNear(2f, world.Get<Position>(looper).X, "loop restarts from the beginning");

        for (var i = 0; i < 3; i++) session.Step();
        AssertNear(15f, world.Get<Position>(delayed).X, "delayed tween completes after the delay");
        Assert(world.Get<TweenX>(delayed).Finished, "delayed tween finishes");
        AssertNear(5f, world.Get<Position>(yoyoer).X, "yoyo comes back halfway");

        for (var i = 0; i < 15; i++) session.Step();
        AssertNear(10f, world.Get<Position>(yoyoer).X, "yoyo forward phase is full range");
        Assert(!world.Get<TweenX>(looper).Finished, "loop never finishes");
        Assert(!world.Get<TweenX>(yoyoer).Finished, "yoyo never finishes");

        var finishes = session.Events.Events.Where(e => e.Type == "tween.finished").ToList();
        AssertEqual(12, finishes.Count, "each finished channel emits exactly once");
        AssertEqual(2, finishes.Count(e => e.Source == "mover"), "parallel channels emit separately");
        AssertEqual(3, finishes.Count(e => e.Data["channel"] == "rotation"), "rotation channel events");
        var moverX = finishes.First(e => e.Source == "mover" && e.Data["channel"] == "x");
        AssertEqual("110", moverX.Data["to"], "finish event carries the target");
        AssertEqual("0x0000FFFF", finishes.First(e => e.Source == "tinter").Data["to"], "colour target as hex");

        Tweens.Stop(world, mover);
        Assert(!world.Has<TweenX>(mover) && !world.Has<TweenY>(mover), "stop removes the channels");
        Tweens.Stop(world, spinner);
        Assert(!world.Has<TweenRotation>(spinner), "stop removes the rotation channel");
        AssertThrows<GameQueryException>(() => Tweens.MoveTo(world, looper, 1f, 1f, 10, easing: 42), "helpers validate easings");
    }

    private static void TweenDeterminism()
    {
        // The generated codec freezes the canonical snapshot field order.
        var json = WriteComponent(new TweenXCodec(), new TweenX
        {
            From = 1f, To = 2f, Duration = 3, Delay = 4, Elapsed = 5, Easing = 6, Mode = 7, Finished = true
        });
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        AssertEqual(
            "From,To,Duration,Delay,Elapsed,Easing,Mode,Finished",
            string.Join(",", keys),
            "TweenX canonical field order");
        var roundtrip = new TweenXCodec().Read(doc.RootElement);
        AssertNear(1f, roundtrip.From, "codec roundtrip From");
        AssertNear(2f, roundtrip.To, "codec roundtrip To");
        AssertEqual(5, roundtrip.Elapsed, "codec roundtrip Elapsed");
        Assert(roundtrip.Finished, "codec roundtrip Finished");

        var rotationJson = WriteComponent(new TweenRotationCodec(), new TweenRotation
        {
            From = 1f, To = 2f, Duration = 3, Delay = 4, Elapsed = 5, Easing = 6, Mode = 7, Finished = true
        });
        using var rotationDoc = JsonDocument.Parse(rotationJson);
        AssertEqual(
            "From,To,Duration,Delay,Elapsed,Easing,Mode,Finished",
            string.Join(",", rotationDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray()),
            "TweenRotation canonical field order");

        var colorJson = WriteComponent(new TweenColorCodec(), new TweenColor
        {
            From = 1u, To = 2u, Duration = 3, Delay = 4, Elapsed = 5, Easing = 6, Mode = 7, Finished = true
        });
        using var colorDoc = JsonDocument.Parse(colorJson);
        AssertEqual(
            "From,To,Duration,Delay,Elapsed,Easing,Mode,Finished",
            string.Join(",", colorDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray()),
            "TweenColor canonical field order");

        // Tween state is snapshot state: identical runs must hash identically.
        var first = RunTweenDemo();
        var second = RunTweenDemo();
        AssertEqual(first, second, "identical tween runs produce the same hash");
    }

    private static string RunTweenDemo()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new RotationCodec());
        catalog.Register(new TweenXCodec());
        catalog.Register(new TweenYCodec());
        catalog.Register(new TweenAlphaCodec());
        catalog.Register(new TweenColorCodec());
        catalog.Register(new TweenRotationCodec());
        var world = new World(catalog);

        var mover = world.Create();
        world.Set(mover, new Name { Value = "mover" });
        world.Set(mover, new Position { X = 10f, Y = 10f });
        world.Set(mover, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(mover, new Rotation());
        Tweens.MoveTo(world, mover, 50f, 30f, 12, TweenEase.CubicOut);
        Tweens.FadeTo(world, mover, 0f, 8);
        Tweens.SpinTo(world, mover, 120f, 15, TweenEase.QuadOut);
        Tweens.ColorTo(world, mover, 0x00FF00FF, 20);

        var session = new HeadlessSession(world, new Schedule().Add(new TweenSystem()), null, startTick: 0, seed: 0);
        return session.Run(new RunOptions { UntilTick = 20 }).FinalHash;
    }

    private static void TiledMapParsing()
    {
        // 4x3 map, one tileset (firstgid 3), three tile layers in three
        // encodings (csv / base64 zlib / base64 gzip) plus an object layer.
        var tmx = @"<map orientation=""orthogonal"" width=""4"" height=""3"" tilewidth=""16"" tileheight=""16"">
  <tileset firstgid=""3"" name=""overworld"" tilewidth=""16"" tileheight=""16"" tilecount=""8"" columns=""4"" margin=""1"" spacing=""2"">
    <image source=""overworld.png"" width=""72"" height=""36""/>
  </tileset>
  <layer name=""ground"" width=""4"" height=""3"">
    <data encoding=""csv"">
0,3,4,0,
5,0,0,6,
0,0,0,0
    </data>
  </layer>
  <layer name=""props"" width=""4"" height=""3"">
    <data encoding=""base64"" compression=""zlib"">" +
            Base64Layer(new uint[] { 0, 0, 3, 0, 0, 0, 0, 0, 0, 4, 0, 0 }, zlib: true) + @"</data>
  </layer>
  <layer name=""marks"" width=""4"" height=""3"">
    <data encoding=""base64"" compression=""gzip"">" +
            Base64Layer(new uint[] { 0, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 5 }, zlib: false) + @"</data>
  </layer>
  <objectgroup name=""spawns"">
    <object id=""1"" name=""player"" type=""player"" x=""10"" y=""20"" width=""16"" height=""16""/>
    <object id=""2"" name=""hint"" x=""40"" y=""60""/>
  </objectgroup>
</map>";

        var map = TiledMap.Parse(tmx);
        AssertEqual(4, map.Width, "map width");
        AssertEqual(3, map.Height, "map height");
        AssertNear(16f, map.TileSize, "tile size");
        AssertEqual(3, map.Layers.Count, "three tile layers");
        AssertEqual(3, map.Tileset.FirstGid, "firstgid");
        AssertEqual(4, map.Tileset.Columns, "columns");

        // ToTileBytes: gid 0 stays empty, gids become local id + 1.
        AssertEqual("0,1,2,0,3,0,0,4,0,0,0,0", string.Join(",", map.ToTileBytes("ground")), "csv layer values");
        AssertEqual("0,0,1,0,0,0,0,0,0,2,0,0", string.Join(",", map.ToTileBytes("props")), "zlib layer values");
        AssertEqual("0,0,0,0,1,0,0,0,0,0,0,3", string.Join(",", map.ToTileBytes("marks")), "gzip layer values");
        AssertEqual("0,1,2,0,3,0,0,4,0,0,0,0", string.Join(",", map.ToTileBytes()), "default layer is the first");
        AssertThrows<InvalidDataException>(() => map.ToTileBytes("nope"), "unknown layer name is rejected");

        // Atlas grid: margin 1, spacing 2, 16px tiles, 4 columns.
        var atlas = map.BuildAtlas("overworld");
        AssertEqual("overworld", atlas.Texture, "atlas texture name");
        var first = atlas.SourceRect(0);
        AssertNear(1f, first.X, "atlas margin x");
        AssertNear(1f, first.Y, "atlas margin y");
        AssertNear(16f, first.Width, "atlas tile width");
        var sixth = atlas.SourceRect(5);
        AssertNear(19f, sixth.X, "atlas column step includes spacing");
        AssertNear(19f, sixth.Y, "atlas row step includes spacing");

        // Objects keep Tiled pixel coordinates.
        AssertEqual(2, map.Objects.Count, "objects");
        AssertEqual("player", map.Objects[0].Type, "object type");
        AssertNear(40f, map.Objects[1].X, "object x");

        // Rejected features carry actionable messages.
        // Flip flags parse into per-cell orientations (Tiled's full D4 set:
        // identity, H, V, H+V=180°, and the four diagonal states).
        var flagCells = new uint[]
        {
            1,
            0x40000000u | 1,   // V
            0x80000000u | 1,   // H
            0xC0000000u | 1,   // H+V
            0x20000000u | 1,   // D
            0xA0000000u | 1,   // D+H
            0x60000000u | 1,   // D+V
            0xE0000000u | 1    // D+H+V
        };
        var flagMap = TiledMap.Parse(
            "<map orientation=\"orthogonal\" width=\"8\" height=\"1\" tilewidth=\"16\" tileheight=\"16\">" +
            "<tileset firstgid=\"1\" name=\"t\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"4\" columns=\"2\">" +
            "<image source=\"t.png\" width=\"32\" height=\"16\"/></tileset>" +
            "<layer name=\"main\" width=\"8\" height=\"1\"><data encoding=\"csv\">" +
            string.Join(",", flagCells) + "</data></layer></map>");
        AssertEqual("1,1,1,1,1,1,1,1", string.Join(",", flagMap.ToTileBytes("main")), "flip bits stay out of the values");
        var orientations = flagMap.ToTileOrientations("main");
        AssertOrientation(orientations, 0, 0, 0, false, false, "identity");
        AssertOrientation(orientations, 1, 0, 0, false, true, "vertical flip");
        AssertOrientation(orientations, 2, 0, 0, true, false, "horizontal flip");
        AssertOrientation(orientations, 3, 0, 2, false, false, "h+v turns 180");
        AssertOrientation(orientations, 4, 0, 3, true, false, "diagonal transposes");
        AssertOrientation(orientations, 5, 0, 1, false, false, "diagonal+h turns 90");
        AssertOrientation(orientations, 6, 0, 3, false, false, "diagonal+v turns 270");
        AssertOrientation(orientations, 7, 0, 1, true, false, "diagonal+h+v turns 90 and flips");

        var hex = AssertThrows<InvalidDataException>(
            () => TiledMap.Parse(TinyMap($"<data encoding=\"csv\">1,{0x10000001u}</data>")),
            "rotated-hex flag is rejected");
        Assert(hex.Message.Contains("hex"), "hex flag error names the problem");

        var bigGid = AssertThrows<InvalidDataException>(
            () => TiledMap.Parse(TinyMap("<data encoding=\"csv\">1,300</data>")).ToTileBytes(),
            "gids beyond byte range are rejected");
        Assert(bigGid.Message.Contains("254"), "byte range error names the limit");

        AssertThrows<InvalidDataException>(
            () => TiledMap.Parse(tmx.Replace("orientation=\"orthogonal\"", "orientation=\"isometric\"")),
            "non-orthogonal maps are rejected");
        AssertThrows<InvalidDataException>(
            () => TiledMap.Parse(tmx.Replace("tileheight=\"16\"", "tileheight=\"8\"")),
            "non-square tiles are rejected");
        // Duplicate firstgids make gid ownership ambiguous and are rejected.
        AssertThrows<InvalidDataException>(
            () => TiledMap.Parse(tmx.Replace("</tileset>",
                "</tileset><tileset firstgid=\"3\" name=\"dup\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"4\" columns=\"4\">" +
                "<image source=\"b.png\" width=\"72\" height=\"36\"/></tileset>")),
            "duplicate firstgids are rejected");

        // External .tsx tilesets resolve against the base directory.
        var dir = Path.Combine(Path.GetTempPath(), "niantu-tmx-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "tiles.tsx"),
                "<tileset name=\"ext\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"4\" columns=\"2\" margin=\"2\">" +
                "<image source=\"ext.png\" width=\"36\" height=\"36\"/></tileset>");
            var external = "<map orientation=\"orthogonal\" width=\"2\" height=\"1\" tilewidth=\"16\" tileheight=\"16\">" +
                "<tileset firstgid=\"1\" source=\"tiles.tsx\"/>" +
                "<layer name=\"main\" width=\"2\" height=\"1\"><data encoding=\"csv\">1,2</data></layer></map>";
            var loaded = TiledMap.Parse(external, dir);
            AssertEqual("ext", loaded.Tileset.Name, "external tileset name");
            AssertNear(2f, loaded.Tileset.Margin, "external tileset margin");
            AssertEqual("1,2", string.Join(",", loaded.ToTileBytes()), "external tileset values");
            AssertThrows<InvalidDataException>(
                () => TiledMap.Parse(external),
                "external tileset without a base directory is rejected");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void TiledMultiTilesetLayers()
    {
        // 2x2 map with two tilesets: terrain (firstgid 1) and props (firstgid 10).
        const string tmx = @"<map orientation=""orthogonal"" width=""2"" height=""2"" tilewidth=""16"" tileheight=""16"">
  <tileset firstgid=""1"" name=""terrain"" tilewidth=""16"" tileheight=""16"" tilecount=""8"" columns=""4"" margin=""1"">
    <image source=""terrain.png"" width=""68"" height=""34""/>
  </tileset>
  <tileset firstgid=""10"" name=""props"" tilewidth=""16"" tileheight=""16"" tilecount=""4"" columns=""2"" spacing=""2"">
    <image source=""props.png"" width=""34"" height=""34""/>
  </tileset>
  <layer name=""ground"" width=""2"" height=""2"">
    <data encoding=""csv"">1,2,0,1</data>
  </layer>
  <layer name=""props"" width=""2"" height=""2"">
    <data encoding=""csv"">10,0,11,0</data>
  </layer>
  <layer name=""empty"" width=""2"" height=""2"">
    <data encoding=""csv"">0,0,0,0</data>
  </layer>
</map>";

        var map = TiledMap.Parse(tmx);
        AssertEqual(2, map.Tilesets.Count, "both tilesets parse");
        AssertEqual("terrain", map.Tileset.Name, "Tileset stays the first tileset");
        AssertEqual(10, map.Tilesets[1].FirstGid, "second tileset firstgid");

        // ToTileLayers exports every layer with its bound tileset in map order.
        var exports = map.ToTileLayers();
        AssertEqual(3, exports.Count, "one export per layer");
        AssertEqual("ground", exports[0].Name, "export names keep layer order");
        AssertEqual("1,2,0,1", string.Join(",", exports[0].Values), "ground values");
        AssertEqual("terrain", exports[0].Tileset.Name, "ground binds terrain");
        AssertEqual("1,0,2,0", string.Join(",", exports[1].Values), "props values (local ids through props firstgid)");
        AssertEqual("props", exports[1].Tileset.Name, "props binds props");
        AssertEqual("0,0,0,0", string.Join(",", exports[2].Values), "empty layer values");
        AssertEqual("terrain", exports[2].Tileset.Name, "empty layer binds the first tileset");

        // Each layer's atlas comes from its own tileset geometry.
        var groundAtlas = map.BuildAtlas("terrain.png", "ground");
        AssertEqual(4, groundAtlas.Columns, "terrain atlas columns");
        AssertNear(1f, groundAtlas.Margin, "terrain atlas margin");
        var propsAtlas = map.BuildAtlas("props.png", "props");
        AssertEqual(2, propsAtlas.Columns, "props atlas columns");
        AssertNear(2f, propsAtlas.Spacing, "props atlas spacing");

        // One layer mixing tilesets is rejected at export with both names.
        var mixed = TiledMap.Parse(tmx.Replace(
            """<data encoding="csv">10,0,11,0</data>""",
            """<data encoding="csv">1,10,0,0</data>"""));
        try
        {
            mixed.ToTileBytes("props");
            Assert(false, "mixed layer is rejected");
        }
        catch (InvalidDataException exception)
        {
            Assert(exception.Message.Contains("terrain", StringComparison.Ordinal) &&
                   exception.Message.Contains("props", StringComparison.Ordinal),
                "error names both tilesets");
            Assert(exception.Message.Contains("split", StringComparison.Ordinal), "error tells the fix");
        }
        AssertEqual("1,2,0,1", string.Join(",", mixed.ToTileBytes("ground")), "clean layers still export");
    }

    private static void AssertOrientation(
        TileOrientations grid, int x, int y, int quarters, bool flipX, bool flipY, string what)
    {
        var orientation = grid.At(x, y);
        AssertEqual(quarters, orientation.Quarters, what + " quarters");
        Assert(orientation.FlipX == flipX, what + " flip x");
        Assert(orientation.FlipY == flipY, what + " flip y");
    }

    private static void TilemapExtraction()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        var world = new World(catalog);

        var hero = world.Create();
        world.Set(hero, new Name { Value = "hero" });
        world.Set(hero, new Position { X = 20f, Y = 20f });
        world.Set(hero, new Size { W = 10f, H = 10f });
        world.Set(hero, new Sprite { Color = 0xFF0000FF, Layer = 5, Visible = true, Alpha = 1f });

        // 4x3 grid with tiles at (0,0)=1, (3,0)=2, (2,2)=3; 2-column atlas.
        var tiles = new TilemapData(4, 3, 16f, new byte[]
        {
            1, 0, 0, 2,
            0, 0, 0, 0,
            0, 0, 3, 0
        });
        var atlas = new TilesetAtlas("tiles", 2, 16f, 16f);
        var orientations = new TileOrientations(4, 3);
        orientations.Set(0, 0, 1, false, false);
        orientations.Set(3, 0, 0, true, true);

        var frame = FrameExtractor.Extract(world, 64, 48, default, null, tiles, atlas, orientations);
        AssertEqual(4, frame.Commands.Count, "three tiles plus the hero");
        var firstTile = Command(frame, "tile.0.0");
        AssertEqual(0, firstTile.EntityId, "tile pixels carry no entity id");
        AssertNear(0f, firstTile.Bounds.X, "tile bounds x");
        AssertNear(0f, firstTile.Bounds.Y, "tile bounds y");
        Assert(firstTile.Texture == "tiles", "tile texture name");
        AssertNear(0f, firstTile.Source.X, "atlas source x for local id 0");
        AssertNear(0f, firstTile.Source.Y, "atlas source y for local id 0");
        AssertNear(90f, firstTile.Rotation, "tile orientation passes through");
        Assert(!firstTile.FlipX && !firstTile.FlipY, "identity flips pass through");

        var cornerTile = Command(frame, "tile.3.0"); // value 2 -> local id 1 -> column 1
        AssertNear(16f, cornerTile.Source.X, "atlas source x for local id 1");
        AssertNear(0f, cornerTile.Source.Y, "atlas source y for local id 1");
        AssertNear(0f, cornerTile.Rotation, "flipped tile keeps zero rotation");
        Assert(cornerTile.FlipX && cornerTile.FlipY, "tile flips pass through");
        var lowerTile = Command(frame, "tile.2.2"); // value 3 -> local id 2 -> column 0 row 1
        AssertNear(0f, lowerTile.Source.X, "atlas source x for local id 2");
        AssertNear(16f, lowerTile.Source.Y, "atlas source y for local id 2");
        AssertEqual("hero", frame.Commands[^1].EntityName, "entities draw above tile layer 0");
        AssertEqual(0, frame.NotDrawn.Count, "tiles produce no not-drawn reasons");

        // Camera shift culls offscreen tiles and moves the survivors.
        var camera = new Camera { X = 16f, Y = 16f };
        var shifted = FrameExtractor.Extract(world, 64, 48, camera, null, tiles, atlas);
        AssertEqual(2, shifted.Commands.Count, "camera culls offscreen tiles");
        var moved = Command(shifted, "tile.2.2");
        AssertNear(16f, moved.Bounds.X, "shifted tile bounds x");
        AssertNear(16f, moved.Bounds.Y, "shifted tile bounds y");
        AssertEqual("hero", Command(shifted, "hero").EntityName, "hero still extracted");

        // Flat fallback without an atlas: one tint, no texture.
        var flat = FrameExtractor.Extract(world, 64, 48, default, null, tiles, tileColor: 0x112233FFu);
        AssertEqual(4, flat.Commands.Count, "flat tiles are extracted too");
        var flatTile = Command(flat, "tile.0.0");
        Assert(flatTile.Texture is null, "flat tiles carry no texture");
        Assert(flatTile.Color == 0x112233FFu, "flat tile colour");
    }

    private static DrawCommand Command(DrawList frame, string name) =>
        frame.Commands.Single(command => command.EntityName == name);

    private static void TrigDeterminism()
    {
        // The deterministic trig tracks the platform libm well past pixel
        // precision across four turns in both directions.
        for (var degrees = -720f; degrees <= 720f; degrees += 7.5f)
        {
            var radians = degrees * (MathF.PI / 180f);
            AssertNear(MathF.Sin(radians), SimMath.SinDegrees(degrees), $"sin({degrees})", 1e-5f);
            AssertNear(MathF.Cos(radians), SimMath.CosDegrees(degrees), $"cos({degrees})", 1e-5f);
        }

        AssertNear(0f, SimMath.SinDegrees(0f), "sin 0", 1e-7f);
        AssertNear(1f, SimMath.SinDegrees(90f), "sin 90", 1e-6f);
        AssertNear(-1f, SimMath.SinDegrees(-90f), "sin -90", 1e-6f);
        AssertNear(1f, SimMath.CosDegrees(0f), "cos 0", 1e-6f);
        AssertNear(-1f, SimMath.CosDegrees(180f), "cos 180", 1e-6f);
        AssertNear(0f, SimMath.CosDegrees(90f), "cos 90", 1e-6f);

        // Quadrant folding is exact: same argument, same bits.
        Assert(SimMath.SinDegrees(450f) == SimMath.SinDegrees(90f), "period folding is bit-exact");
        Assert(SimMath.CosDegrees(360f) == SimMath.CosDegrees(0f), "full turn is bit-exact");
        Assert(SimMath.SinDegrees(-315f) == SimMath.SinDegrees(45f), "negative folding is bit-exact");
    }

    private static void RotatedRasterization()
    {
        var store = new TextureStore();
        store.Register(new TextureData("quad", 2, 2, new uint[]
        {
            0xFF0000FF, 0x00FF00FF,
            0x0000FFFF, 0xFFFFFFFF
        }));

        // A 10x4 bar rotated 90 degrees about its centre (11,5) becomes 4x10.
        var spin = new DrawCommand(1, "spin", 0, new RectF(6f, 3f, 10f, 4f), 0xFF0000FF, 1f, Rotation: 90f);
        var renderer = new SoftwareRenderer(32, 16, store);
        renderer.Submit(new DrawList(32, 16, new[] { spin }, Array.Empty<NotDrawn>()));

        AssertEqual(1, renderer.HitAt(11, 5).EntityId, "rotated centre hits");
        AssertEqual(1, renderer.HitAt(10, 1).EntityId, "rotated arm reaches up");
        AssertEqual(1, renderer.HitAt(12, 9).EntityId, "rotated arm reaches down");
        AssertEqual(0, renderer.HitAt(6, 3).EntityId, "unrotated corner is empty");
        AssertEqual(0, renderer.HitAt(16, 5).EntityId, "outside the rotated quad");
        Assert(renderer.HitAt(11, 5).EntityName == "spin", "rotated pixels keep the entity name");

        // The rotated path blends exactly like the fast path: red at Alpha 0.5
        // over the default background rounds to the same integer formula.
        var half = new DrawCommand(2, "half", 0, new RectF(2f, 2f, 10f, 4f), 0xFF0000FF, 0.5f, Rotation: 30f);
        renderer.Submit(new DrawList(32, 16, new[] { half }, Array.Empty<NotDrawn>()));
        AssertEqual(2, renderer.HitAt(7, 4).EntityId, "half-transparent rotated quad hits");
        Assert(renderer.Pixels[4 * 32 + 7] == 0x850810FFu, "blend formula matches the fast path");

        // A full turn takes the exact fast path: bit-identical pixels.
        var plain = new DrawCommand(3, "bar", 0, new RectF(6f, 3f, 10f, 4f), 0xFF0000FF, 1f);
        var turned = new DrawCommand(3, "bar", 0, new RectF(6f, 3f, 10f, 4f), 0xFF0000FF, 1f, Rotation: 360f);
        var left = new SoftwareRenderer(32, 16, store);
        var right = new SoftwareRenderer(32, 16, store);
        left.Submit(new DrawList(32, 16, new[] { plain }, Array.Empty<NotDrawn>()));
        right.Submit(new DrawList(32, 16, new[] { turned }, Array.Empty<NotDrawn>()));
        AssertEqual(left.ComputeFrameHash(), right.ComputeFrameHash(), "full turn equals the fast path");

        // Rotated textured sampling: 90 degrees maps the top-left texel to the
        // top-right of the rotated quad.
        var textured = new DrawCommand(4, "tex", 0, new RectF(10f, 2f, 8f, 8f), 0xFFFFFFFF, 1f, "quad", default, 90f);
        renderer.Submit(new DrawList(32, 16, new[] { textured }, Array.Empty<NotDrawn>()));
        Assert(renderer.Pixels[3 * 32 + 17] == 0xFF0000FFu, "rotated texture samples the top-left texel");

        var again = new SoftwareRenderer(32, 16, store);
        again.Submit(new DrawList(32, 16, new[] { textured }, Array.Empty<NotDrawn>()));
        AssertEqual(renderer.ComputeFrameHash(), again.ComputeFrameHash(), "rotated rendering is deterministic");

        // Flips mirror the sample: FlipX puts the top-left texel at the
        // top-right of the quad, FlipY at the bottom-left.
        var flipX = new DrawCommand(5, "fx", 0, new RectF(10f, 2f, 8f, 8f), 0xFFFFFFFF, 1f, "quad", default, 0f, 0f, 0f, true, false);
        renderer.Submit(new DrawList(32, 16, new[] { flipX }, Array.Empty<NotDrawn>()));
        Assert(renderer.Pixels[3 * 32 + 17] == 0xFF0000FFu, "flip x mirrors the top-left texel to the top-right");

        var flipY = new DrawCommand(6, "fy", 0, new RectF(10f, 2f, 8f, 8f), 0xFFFFFFFF, 1f, "quad", default, 0f, 0f, 0f, false, true);
        renderer.Submit(new DrawList(32, 16, new[] { flipY }, Array.Empty<NotDrawn>()));
        Assert(renderer.Pixels[3 * 32 + 11] == 0x0000FFFFu, "flip y mirrors the top-left texel to the bottom-left");

        // Flips compose before rotation: the inverse rotation lands in the
        // un-mirrored frame first (Tiled's diagonal states live here).
        var spunFlip = new DrawCommand(7, "sf", 0, new RectF(10f, 2f, 8f, 8f), 0xFFFFFFFF, 1f, "quad", default, 90f, 0f, 0f, true, false);
        renderer.Submit(new DrawList(32, 16, new[] { spunFlip }, Array.Empty<NotDrawn>()));
        Assert(renderer.Pixels[3 * 32 + 17] == 0x00FF00FFu, "flip un-mirrors after the inverse rotation");
    }

    private static void RotationExtraction()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new RotationCodec());
        catalog.Register(new FlipCodec());
        var world = new World(catalog);

        var spin = world.Create();
        world.Set(spin, new Name { Value = "spin" });
        world.Set(spin, new Position { X = 10f, Y = 10f });
        world.Set(spin, new Size { W = 10f, H = 10f });
        world.Set(spin, new Sprite { Color = 0xFF0000FF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(spin, new Rotation { Degrees = 45f, PivotX = 2f, PivotY = -3f });

        var hidden = world.Create();
        world.Set(hidden, new Name { Value = "hidden" });
        world.Set(hidden, new Position { X = 12f, Y = 12f });
        world.Set(hidden, new Size { W = 4f, H = 4f });
        world.Set(hidden, new Sprite { Color = 0x00FF00FF, Layer = 0, Visible = true, Alpha = 1f });

        var cover = world.Create();
        world.Set(cover, new Name { Value = "cover" });
        world.Set(cover, new Position { X = 5f, Y = 5f });
        world.Set(cover, new Size { W = 30f, H = 30f });
        world.Set(cover, new Sprite { Color = 0x0000FFFF, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(cover, new Flip { Y = true });

        var mirror = world.Create();
        world.Set(mirror, new Name { Value = "mirror" });
        world.Set(mirror, new Position { X = 40f, Y = 40f });
        world.Set(mirror, new Size { W = 6f, H = 6f });
        world.Set(mirror, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(mirror, new Flip { X = true });

        // The unrotated rect is outside the viewport, but the rotated AABB
        // pokes back in: rotation-aware offscreen checks keep it.
        var edge = world.Create();
        world.Set(edge, new Name { Value = "edge" });
        world.Set(edge, new Position { X = 64.5f, Y = 10f });
        world.Set(edge, new Size { W = 4f, H = 4f });
        world.Set(edge, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(edge, new Rotation { Degrees = 45f });

        var far = world.Create();
        world.Set(far, new Name { Value = "far" });
        world.Set(far, new Position { X = 200f, Y = 200f });
        world.Set(far, new Size { W = 4f, H = 4f });
        world.Set(far, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(far, new Rotation { Degrees = 30f });

        var frame = FrameExtractor.Extract(world, 64, 64, default);

        var spinCommand = frame.Commands.Single(c => c.EntityName == "spin");
        AssertNear(45f, spinCommand.Rotation, "rotation passes through");
        AssertNear(2f, spinCommand.PivotX, "pivot x passes through");
        AssertNear(-3f, spinCommand.PivotY, "pivot y passes through");

        Assert(frame.Commands.Any(c => c.EntityName == "edge"), "rotated AABB brings the edge quad on screen");
        AssertEqual("Offscreen", frame.NotDrawn.Single(n => n.EntityName == "far").Code, "far rotated quad is offscreen");

        // Rotated quads sit out occlusion in both directions: the flipped
        // cover hides the axis-aligned "hidden" (flips change no bounds, so
        // Covers stays valid) but never the rotated "spin".
        Assert(frame.Commands.Any(c => c.EntityName == "spin"), "rotated quads are never occluded");
        AssertEqual("Occluded", frame.NotDrawn.Single(n => n.EntityName == "hidden").Code, "axis-aligned occlusion still works");

        var mirrorCommand = frame.Commands.Single(c => c.EntityName == "mirror");
        Assert(mirrorCommand.FlipX && !mirrorCommand.FlipY, "flip passes through");
        Assert(Command(frame, "cover").FlipY, "flipped quad keeps its flip in the draw command");
        AssertNear(0f, mirrorCommand.Rotation, "flip does not disturb the rotation field");
    }

    private static string TinyMap(string dataElement) =>
        "<map orientation=\"orthogonal\" width=\"2\" height=\"1\" tilewidth=\"16\" tileheight=\"16\">" +
        "<tileset firstgid=\"1\" name=\"t\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"4\" columns=\"2\">" +
        "<image source=\"t.png\" width=\"32\" height=\"16\"/></tileset>" +
        "<layer name=\"main\" width=\"2\" height=\"1\">" + dataElement + "</layer></map>";

    private static string Base64Layer(uint[] cells, bool zlib)
    {
        var bytes = new byte[cells.Length * 4];
        for (var i = 0; i < cells.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4, 4), cells[i]);
        using var output = new MemoryStream();
        using (Stream compressor = zlib
            ? new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true)
            : new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            compressor.Write(bytes);
        }
        return Convert.ToBase64String(output.ToArray());
    }

    private static void ScenarioLoading()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");

        var scenario = Niantu.Headless.Scenario.Load(Path.Combine(root, "examples", "scenario.json"));
        AssertEqual(DemoGame.Id, scenario.Game, "scenario game");
        AssertEqual(5, scenario.Systems.Count, "scenario systems");

        // The scenario carries the built-in demo's initial state, so the same
        // inputs must produce the exact same run (hash lock).
        var world = DemoGame.CreateWorld();
        var script = new InputScript
        {
            Events =
            {
                new InputEvent { Tick = 1, Action = "move.right", Down = true },
                new InputEvent { Tick = 10, Action = "move.right", Down = false },
                new InputEvent { Tick = 10, Action = "move.up", Down = true },
                new InputEvent { Tick = 30, Action = "move.up", Down = false },
                new InputEvent { Tick = 30, Action = "move.left", Down = true },
                new InputEvent { Tick = 60, Action = "move.left", Down = false }
            }
        };
        var session = HeadlessSession.FromSnapshot(world, DemoGame.CreateSchedule(scenario.Systems), scenario.Snapshot, script);
        var result = session.Run(new RunOptions { UntilTick = 200 });
        AssertEqual("3540e32c5b1fd5ae", result.FinalHash, "scenario run matches the built-in demo run");

        AssertThrows<GameQueryException>(() => DemoGame.CreateSchedule(new[] { "nope" }));
    }

    private static void EvalSuite()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var tasksDir = Path.Combine(root, "tasks");

        var tasks = TaskSpec.Load(tasksDir);
        AssertEqual(36, tasks.Count, "task count");
        AssertEqual(12, tasks.Count(task => task.Kind == "answer"), "answer task count");
        AssertEqual(3, tasks.Count(task => task.Kind == "session"), "session task count");
        AssertEqual(18, tasks.Count(task => task.Game == "niantu.games.breakout" || task.Game == "niantu.games.sokoban"),
            "game-bound task count");

        var answers = TaskGrader.LoadAnswers(Path.Combine(tasksDir, "answers.sample.json"));
        var report = TaskGrader.Grade(tasks, answers);
        AssertEqual(33, (int)report["passed"]!, "passed with sample answers");
        AssertEqual(3, (int)report["failed"]!, "the seeded bug tasks fail until fixed (by design)");
        AssertEqual(0, (int)report["unanswered"]!, "unanswered");
        Assert(!(bool)report["ok"]!, "suite is not ok while the bug tasks fail");
        AssertEqual("passed", TaskStatusById(report, "session-debug-ghost"), "session task grades the sample transcript");

        var blank = TaskGrader.Grade(tasks);
        AssertEqual(15, (int)blank["unanswered"]!, "answer and session tasks are unanswered without answers");
        AssertEqual(18, (int)blank["passed"]!, "behaviour tasks are graded without answers");
        AssertEqual(3, (int)blank["failed"]!, "the bug tasks still fail");

        var wrong = new Dictionary<string, JsonElement?>
        {
            ["answer-death-tick"] = JsonDocument.Parse("1").RootElement.Clone()
        };
        var wrongReport = TaskGrader.Grade(tasks, wrong);
        AssertEqual(4, (int)wrongReport["failed"]!, "wrong answer fails on top of the bug tasks");
        AssertEqual(14, (int)wrongReport["unanswered"]!, "the rest stay unanswered");

        var badTranscript = new Dictionary<string, JsonElement?>
        {
            ["session-debug-ghost"] = JsonDocument.Parse("[{\"method\":\"debug/query\"}]").RootElement.Clone()
        };
        var transcriptReport = TaskGrader.Grade(tasks, badTranscript);
        AssertEqual(4, (int)transcriptReport["failed"]!, "a transcript missing the required calls fails");

        // The fix loop: repairing the seeded bug in a copy of the scenario
        // turns its task green.
        var temp = Path.Combine(Path.GetTempPath(), "niantu-eval-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(temp);
        try
        {
            var scenario = Niantu.Headless.Scenario.Load(Path.Combine(tasksDir, "scenarios", "ghost-bug.json"));
            var ghost = scenario.Snapshot.Entities.First(entity =>
                entity.Components.TryGetValue("Name", out var name) &&
                name.GetProperty("Value").GetString() == "ghost");
            ghost.Components["Size"] = JsonDocument.Parse("{\"W\":8,\"H\":8}").RootElement.Clone();
            File.WriteAllText(Path.Combine(temp, "ghost-fixed.json"), scenario.ToJson());

            var taskPath = Path.Combine(temp, "fix-task.json");
            File.WriteAllText(taskPath,
                "{\"id\":\"fix\",\"kind\":\"behavior\",\"scenario\":\"ghost-fixed.json\",\"untilTick\":120," +
                "\"checks\":[{\"type\":\"visibility\",\"entity\":\"ghost\",\"expect\":\"drawn\"}]}");

            var fixedReport = TaskGrader.Grade(new[] { TaskSpec.LoadFile(taskPath) });
            AssertEqual("passed", TaskStatus(fixedReport, 0), "fixing the bug turns the task green");

            // frame-budget = the 60fps per-frame contract (design §9-28,
            // v3-plan M13): measured = average tick + one frame submit per
            // frame, with the tickMs/submitMs split reported alongside. The
            // tick half is pinned to the scale-bench definition (1000 /
            // throughput of the same run).
            var budgetPath = Path.Combine(temp, "budget.json");
            File.WriteAllText(budgetPath,
                "{\"id\":\"budget\",\"kind\":\"behavior\",\"seed\":42,\"untilTick\":60,\"checks\":[" +
                "{\"type\":\"frame-budget\",\"op\":\"<=\",\"value\":16.6,\"expect\":true}," +
                "{\"type\":\"throughput\",\"op\":\">\",\"value\":0,\"expect\":true}]}");
            var budgetReport = TaskGrader.Grade(new[] { TaskSpec.LoadFile(budgetPath) });
            AssertEqual("passed", TaskStatus(budgetReport, 0), "frame budget passes under the contract line");
            var budgetChecks = (List<object?>)((Dictionary<string, object?>)((List<object?>)budgetReport["results"]!)[0]!)["checks"]!;
            var budget = (Dictionary<string, object?>)budgetChecks[0]!;
            var tickMs = (double)budget["tickMs"]!;
            var submitMs = (double)budget["submitMs"]!;
            var combined = (double)budget["measured"]!;
            Assert(Math.Abs(tickMs + submitMs - combined) <= 0.01, "frame-budget measured = tick + submit");
            Assert(submitMs > 0, "submit half is a real measurement");
            var throughput = (Dictionary<string, object?>)budgetChecks[1]!;
            AssertNear((float)(1000.0 / (double)throughput["measured"]!), (float)tickMs,
                "tick half = 1000/throughput (scale-bench definition)");

            // A zero budget can never be met (there is always a measured
            // cost): the contract check fails loudly -- that failure is the CI
            // red light when a real budget is breached.
            File.WriteAllText(budgetPath,
                "{\"id\":\"budget\",\"kind\":\"behavior\",\"seed\":42,\"untilTick\":60,\"checks\":[" +
                "{\"type\":\"frame-budget\",\"op\":\"<=\",\"value\":0,\"expect\":true}]}");
            var overReport = TaskGrader.Grade(new[] { TaskSpec.LoadFile(budgetPath) });
            AssertEqual("failed", TaskStatus(overReport, 0), "frame budget over the line fails");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static void GamepadMapping()
    {
        // Buttons and axes are pure mapping logic (no SDL involved).
        var map = ActionMap.Default();
        var input = new ActionInputSource();

        // Buttons map like keys.
        var pressed = input.UpdateGamepadButton(map, "dpleft", true);
        Assert(pressed is not null, "button maps to an action");
        AssertEqual("move.left", pressed!.Value.Action, "button action");
        Assert(pressed.Value.Down, "button down transition");
        Assert(input.UpdateGamepadButton(map, "dpleft", false) is { Down: false }, "button up transition");

        // Key + button merging: the action stays down until every source is released.
        input.UpdateKey(map, "Left", true);
        Assert(input.UpdateGamepadButton(map, "dpleft", true) is null, "already down via the key");
        Assert(input.UpdateGamepadButton(map, "dpleft", false) is null, "still held by the key");
        var freed = input.UpdateKey(map, "Left", false);
        Assert(freed.Count == 1 && !freed[0].Down, "released after the last source");

        // Axis hysteresis: presses at threshold, releases below release.
        var axisDown = input.UpdateGamepadAxis(map, "leftx", 0.6f);
        AssertEqual(1, axisDown.Count, "axis press");
        AssertEqual("move.right", axisDown[0].Action, "positive direction action");
        AssertEqual(0, input.UpdateGamepadAxis(map, "leftx", 0.45f).Count, "inside the hysteresis band stays held");
        var axisUp = input.UpdateGamepadAxis(map, "leftx", 0.3f);
        AssertEqual(1, axisUp.Count, "axis release below the release threshold");
        Assert(!axisUp[0].Down, "axis release transition");

        // A direction flip presses the other side in one sample.
        var flipped = input.UpdateGamepadAxis(map, "leftx", -0.9f);
        AssertEqual(1, flipped.Count, "flip presses the negative side");
        AssertEqual("move.left", flipped[0].Action, "negative direction action");

        // Stick Y maps up/down (negative = up).
        var vertical = input.UpdateGamepadAxis(map, "lefty", -1f);
        AssertEqual(1, vertical.Count, "vertical press");
        AssertEqual("move.up", vertical[0].Action, "stick up");

        // Unknown buttons/axes are ignored gracefully.
        AssertEqual(0, input.UpdateGamepadAxis(map, "touchpadx", 1f).Count, "unknown axis ignored");
        Assert(input.UpdateGamepadButton(map, "paddle3", true) is null, "unknown button ignored");

        // JSON roundtrip and backward compatibility with v1 files.
        var restored = ActionMap.FromJson(map.ToJson());
        AssertEqual(map.Bindings.Count, restored.Bindings.Count, "keys roundtrip");
        AssertEqual(map.Buttons.Count, restored.Buttons.Count, "buttons roundtrip");
        AssertEqual(map.Axes.Count, restored.Axes.Count, "axes roundtrip");
        AssertEqual("move.right", restored.AxisBindingFor("leftx")?.PositiveAction, "axis action roundtrip");
        AssertNear(0.5f, restored.AxisBindingFor("leftx")!.Value.Threshold, "threshold roundtrip");
        var legacy = ActionMap.FromJson("{\"bindings\":{\"Left\":\"move.left\"}}");
        AssertEqual(0, legacy.Buttons.Count, "v1 files load without buttons");
        AssertEqual(0, legacy.Axes.Count, "v1 files load without axes");

        // Validation errors are explicit.
        AssertThrows<ArgumentOutOfRangeException>(() => map.BindAxis("rightx", "a", "b", threshold: 0f));
        AssertThrows<ArgumentException>(() => map.BindAxis("rightx", null, null));
        AssertThrows<InvalidDataException>(() =>
            ActionMap.FromJson("{\"bindings\":{},\"axes\":[{\"positive\":\"move.right\"}]}"));
    }

    private static void GoldenFrames()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var goldenDir = Path.Combine(root, "golden");
        var manifestPath = Path.Combine(goldenDir, "manifest.json");
        var update = Environment.GetEnvironmentVariable("NIANTU_UPDATE_GOLDEN") == "1";

        var scenes = new Dictionary<string, (string Description, Func<SoftwareRenderer> Render)>(StringComparer.Ordinal)
        {
            ["demo-t0"] = ("demo world at tick 0", () =>
            {
                var world = DemoGame.CreateWorld();
                DemoGame.Populate(world);
                return RenderFrameOf(world);
            }),
            ["demo-t120"] = ("demo world after 120 ticks (seed 42, no inputs)", () =>
                RenderFrameOf(RunFresh(120, 42, new InputScript(), null).Session.World)),
            ["demo-death"] = ("demo world at the death tick (seed 42, no inputs)", () =>
                RenderFrameOf(RunFresh(1200, 42, new InputScript(), WatchExpression.Parse("player.Health.Hp<=0")).Session.World)),
            ["text-labels"] = ("bitmap font labels at scale 1 and 2", () =>
            {
                var renderer = new SoftwareRenderer(320, 180);
                renderer.Submit(new DrawList(320, 180, Array.Empty<DrawCommand>(), Array.Empty<NotDrawn>(),
                    new List<TextCommand>
                    {
                        new(7, "hud", "SCORE 42", new RectF(20f, 30f, 71f, 8f), 0xFFFFFFFF, 1f, 1),
                        new(8, "big", "GO", new RectF(20f, 50f, 34f, 16f), 0xFFD24AFF, 1f, 2)
                    }));
                return renderer;
            }),
            ["textured-sprites"] = ("sprite-sheet quads incl. missing-asset fallback", () =>
            {
                var store = new TextureStore();
                store.Register(new TextureData("check", 4, 4, SheetPixels()));
                var renderer = new SoftwareRenderer(320, 180, store);
                renderer.Submit(new DrawList(320, 180, new List<DrawCommand>
                {
                    new(3, "tex", 0, new RectF(50f, 50f, 16f, 16f), 0xFF00FFFF, 1f, "check", new RectF(0f, 0f, 4f, 4f)),
                    new(4, "sheet", 0, new RectF(100f, 40f, 8f, 8f), 0xFF00FFFF, 1f, "check", new RectF(2f, 2f, 2f, 2f)),
                    new(5, "missing", 0, new RectF(150f, 40f, 8f, 8f), 0x112233FF, 1f, "absent", default)
                }, Array.Empty<NotDrawn>()));
                return renderer;
            }),
            ["translucent-blend"] = ("overlapping translucent quads incl. fractional bounds", () =>
            {
                var renderer = new SoftwareRenderer(320, 180);
                renderer.Submit(new DrawList(320, 180, new List<DrawCommand>
                {
                    new(1, "back", 0, new RectF(40f, 40f, 64f, 64f), 0x204060FF, 0.75f),
                    new(2, "front", 1, new RectF(60f, 60f, 64f, 64f), 0xC08020FF, 0.5f),
                    new(3, "edge", 2, new RectF(40.5f, 120.5f, 30.5f, 20.5f), 0xFFFFFFFF, 0.25f)
                }, Array.Empty<NotDrawn>()));
                return renderer;
            })
        };

        if (update)
        {
            Directory.CreateDirectory(goldenDir);
            var entries = new List<string>();
            foreach (var (name, scene) in scenes)
            {
                var renderer = scene.Render();
                File.WriteAllBytes(Path.Combine(goldenDir, name + ".png"), renderer.EncodePng());
                entries.Add(
                    $"    {{ \"name\": \"{name}\", \"description\": \"{scene.Description}\", " +
                    $"\"width\": {renderer.Width}, \"height\": {renderer.Height}, \"hash\": \"{renderer.ComputeFrameHash()}\" }}");
            }

            File.WriteAllText(
                manifestPath,
                "{\n  \"comment\": \"Golden frames of the software reference renderer. " +
                "Regenerate with NIANTU_UPDATE_GOLDEN=1.\",\n  \"frames\": [\n" +
                string.Join(",\n", entries) + "\n  ]\n}\n");
            Console.WriteLine($"      golden frames updated: {scenes.Count} frames in golden/");
            return;
        }

        Assert(File.Exists(manifestPath), "golden manifest missing; run tests with NIANTU_UPDATE_GOLDEN=1 to create it");
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in manifest.RootElement.GetProperty("frames").EnumerateArray())
        {
            var name = entry.GetProperty("name").GetString()!;
            seen.Add(name);
            Assert(scenes.ContainsKey(name), $"golden '{name}' has no scene (drop it from the manifest or add a scene)");
            var expected = entry.GetProperty("hash").GetString()!;
            var renderer = scenes[name].Render();
            AssertEqual(entry.GetProperty("width").GetInt32(), renderer.Width, $"golden '{name}' width");
            AssertEqual(entry.GetProperty("height").GetInt32(), renderer.Height, $"golden '{name}' height");
            var actual = renderer.ComputeFrameHash();
            if (actual != expected)
            {
                renderer.WritePng(Path.Combine("out", $"golden-fail-{name}.png"));
                throw new InvalidOperationException(
                    $"golden frame '{name}': expected {expected}, got {actual} " +
                    $"(actual frame written to out/golden-fail-{name}.png)");
            }
        }

        foreach (var name in scenes.Keys)
            Assert(seen.Contains(name), $"scene '{name}' is missing from the manifest (regenerate with NIANTU_UPDATE_GOLDEN=1)");
    }

    private static SoftwareRenderer RenderFrameOf(World world)
    {
        var frame = DemoGame.ExtractFrame(world);
        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);
        return renderer;
    }

    private static void RenderDiagnosticsAndScaling()
    {
        var store = new TextureStore();
        store.Register(new TextureData("check", 4, 4, SheetPixels()));

        var frame = new DrawList(320, 180, new List<DrawCommand>
        {
            new(1, "a", 0, new RectF(0f, 0f, 8f, 8f), 0xFFFFFFFF, 1f),
            new(2, "b", 0, new RectF(16f, 0f, 8f, 8f), 0xFFFFFFFF, 1f, "check", new RectF(0f, 0f, 4f, 4f))
        }, Array.Empty<NotDrawn>(), new List<TextCommand>
        {
            new(3, "t", "HI", new RectF(0f, 20f, 17f, 8f), 0xFFFFFFFF, 1f, 1)
        });

        var renderer = new SoftwareRenderer(320, 180, store);
        renderer.Submit(frame);

        var stats = renderer.LastStats;
        AssertEqual(2, stats.Commands, "commands counted");
        AssertEqual(1, stats.TexturedQuads, "textured quads counted");
        AssertEqual(1, stats.TextRuns, "text runs counted");
        Assert(stats.GlyphRects > 0, "glyph rects counted");
        AssertEqual(2 + stats.GlyphRects, stats.DrawCalls, "draw calls = quads + glyph rects");
        Assert(stats.SubmitMilliseconds >= 0d, "submit timing present");
        AssertEqual(16, renderer.ComputeFrameHash().Length, "frame hash is 16 hex chars");

        // Integer scaling: nearest-neighbour upscale roundtrips through our PNG codec.
        var scaled = TextureLoader.Decode(renderer.EncodePngScaled(3), "scaled");
        AssertEqual(320 * 3, scaled.Width, "scaled width");
        AssertEqual(180 * 3, scaled.Height, "scaled height");
        AssertEqual(renderer.Pixels[0], scaled.Pixel(0, 0), "scaled pixel 0,0");
        AssertEqual(renderer.Pixels[0], scaled.Pixel(2, 2), "3x block is uniform");
        AssertEqual(renderer.Pixels[1], scaled.Pixel(3, 0), "nearest mapping at block edge");
        AssertThrows<ArgumentOutOfRangeException>(() => renderer.EncodePngScaled(0));
        AssertThrows<ArgumentOutOfRangeException>(() => renderer.EncodePngScaled(17));
    }

    private static void DebugTransport()
    {
        var protocol = new DebugProtocol();

        // Multi-session registry: the first start uses "s1"; an explicit
        // sessionId opens another session and calls route per session.
        var started = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"debug/start\",\"params\":{\"seed\":42}}");
        AssertEqual("s1", started.GetProperty("result").GetProperty("sessionId").GetString(), "first session id");
        var second = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"debug/start\",\"params\":{\"seed\":7,\"sessionId\":\"s2\"}}");
        AssertEqual("s2", second.GetProperty("result").GetProperty("sessionId").GetString(), "named session id");

        Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"debug/continue\",\"params\":{\"untilTick\":50,\"sessionId\":\"s1\"}}");
        var state2 = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"debug/state\",\"params\":{\"sessionId\":\"s2\"}}");
        AssertEqual(0, state2.GetProperty("result").GetProperty("tick").GetInt32(), "s2 untouched by s1 stepping");
        var state1 = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"debug/state\",\"params\":{\"sessionId\":\"s1\"}}");
        AssertEqual(50, state1.GetProperty("result").GetProperty("tick").GetInt32(), "s1 tick");

        var sessions = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"debug/sessions\"}");
        AssertEqual(2, sessions.GetProperty("result").GetProperty("sessions").GetArrayLength(), "two sessions listed");

        var closed = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"debug/close\",\"params\":{\"sessionId\":\"s1\"}}");
        AssertEqual("s1", closed.GetProperty("result").GetProperty("closed").GetString(), "closed session id");
        var unknown = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"debug/state\",\"params\":{\"sessionId\":\"s1\"}}");
        AssertEqual(
            "unknown_session",
            unknown.GetProperty("error").GetProperty("data").GetProperty("code").GetString(),
            "closed sessions become unknown_session");

        // Breakpoints: event breakpoints and && conjunctions.
        Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"debug/start\",\"params\":{\"seed\":42,\"sessionId\":\"s3\"}}");
        var eventStop = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"debug/continue\",\"params\":{\"stopOnEvent\":\"died\",\"sessionId\":\"s3\"}}");
        AssertEqual(416, eventStop.GetProperty("result").GetProperty("tick").GetInt32(), "event breakpoint tick");
        AssertEqual("event", eventStop.GetProperty("result").GetProperty("stopReason").GetString(), "event stop reason");

        Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"debug/start\",\"params\":{\"seed\":42,\"sessionId\":\"s4\"}}");
        var compound = Rpc(protocol, "{\"jsonrpc\":\"2.0\",\"id\":12,\"method\":\"debug/continue\",\"params\":{\"stopWhen\":\"player.Health.Hp<=0 && player.Position.X>0\",\"sessionId\":\"s4\"}}");
        AssertEqual(416, compound.GetProperty("result").GetProperty("tick").GetInt32(), "compound watch tick");
        AssertEqual("watch", compound.GetProperty("result").GetProperty("stopReason").GetString(), "compound watch reason");

        // CLI surface for both breakpoint kinds.
        var run = RunCli("run", "--ticks", "1200", "--seed", "42", "--stop-on-event", "died", "--json");
        var runJson = JsonDocument.Parse(run.StdOut).RootElement;
        AssertEqual(416, runJson.GetProperty("finalTick").GetInt32(), "cli event breakpoint tick");
        AssertEqual("event", runJson.GetProperty("stopReason").GetString(), "cli event stop reason");

        var compoundRun = RunCli(
            "run", "--ticks", "1200", "--seed", "42",
            "--stop-when", "player.Health.Hp<=0 && player.Position.X>0", "--json");
        AssertEqual(
            416,
            JsonDocument.Parse(compoundRun.StdOut).RootElement.GetProperty("finalTick").GetInt32(),
            "cli compound watch tick");

        // TCP transport: same protocol over a socket, sessions shared.
        using (var server = new DebugTcpServer(protocol, 0))
        {
            server.Start();
            using var client = new System.Net.Sockets.TcpClient();
            client.Connect(System.Net.IPAddress.Loopback, server.Port);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            using var writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };

            writer.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":100,\"method\":\"debug/state\",\"params\":{\"sessionId\":\"s3\"}}");
            var line = reader.ReadLine();
            Assert(line is not null, "tcp response arrives");
            var tcpState = JsonDocument.Parse(line!).RootElement;
            AssertEqual(416, tcpState.GetProperty("result").GetProperty("tick").GetInt32(), "tcp sees the shared session");

            writer.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":101,\"method\":\"debug/query\",\"params\":{\"paths\":[\"player.Health.Hp\",\"player.Position.X\"],\"sessionId\":\"s3\"}}");
            var reply = JsonDocument.Parse(reader.ReadLine()!).RootElement;
            var values = reply.GetProperty("result").GetProperty("values");
            AssertEqual(2, values.EnumerateObject().Count(), "tcp batch query answers both paths");
            AssertEqual(0, values.GetProperty("player.Health.Hp").GetInt32(), "tcp batch query works");
        }
    }

    private static JsonElement Rpc(DebugProtocol protocol, string request)
    {
        var response = protocol.HandleLine(request);
        Assert(response is not null, "request produces a response");
        return JsonDocument.Parse(response!).RootElement;
    }

    private static void ImageFormats()
    {
        // Real-world sample files for every format family the loader claims:
        // 8x8 images with four 4x4 colour quadrants (red / green / blue /
        // white), frozen under tests/fixtures/image-samples.
        void AssertQuadrants(TextureData texture, bool exact, string label)
        {
            AssertEqual(8, texture.Width, label + " width");
            AssertEqual(8, texture.Height, label + " height");

            void Near(int x, int y, uint expected, string what)
            {
                var actual = texture.Pixel(x, y);
                if (exact)
                {
                    AssertEqual(expected, actual, label + " " + what);
                    return;
                }

                // Lossy formats keep a generous tolerance, but must still
                // catch gross errors: all black, swapped channels, bad format.
                for (var shift = 0; shift <= 24; shift += 8)
                {
                    var delta = Math.Abs((int)((actual >> shift) & 0xFF) - (int)((expected >> shift) & 0xFF));
                    Assert(delta <= 64, label + " " + what + $" channel {shift / 8} off by {delta}");
                }
            }

            Near(1, 1, 0xFF0000FFu, "top-left red");
            Near(6, 1, 0x00FF00FFu, "top-right green");
            Near(1, 6, 0x0000FFFFu, "bottom-left blue");
            Near(6, 6, 0xFFFFFFFFu, "bottom-right white");
        }

        AssertQuadrants(TextureLoader.LoadFile("tests/fixtures/image-samples/sample.bmp"), exact: true, "bmp");
        AssertQuadrants(TextureLoader.LoadFile("tests/fixtures/image-samples/sample.gif"), exact: true, "gif");
        AssertQuadrants(TextureLoader.LoadFile("tests/fixtures/image-samples/sample.tga"), exact: true, "tga");
        AssertQuadrants(TextureLoader.LoadFile("tests/fixtures/image-samples/sample.jpg"), exact: false, "jpeg");

        // LoadFile derives the texture name from the file name.
        var named = TextureLoader.LoadFile("tests/fixtures/image-samples/sample.bmp");
        AssertEqual("sample", named.Name, "texture name from file name");
    }

    private static void InputHardening()
    {
        // Touch regions: a held pointer inside a region holds the action;
        // crossing a border releases one region and presses the other.
        var map = ActionMap.Default();
        map.BindTouch(0, 90, 160, 90, "move.left");
        map.BindTouch(160, 90, 160, 90, "move.right");
        map.BindTouch(0, 0, 320, 90, "fire");
        var input = new ActionInputSource();

        var pressed = input.PointerDown(map, 40, 120);
        AssertEqual(1, pressed.Count, "one region activates per point");
        AssertEqual("move.left", pressed[0].Action, "region action");
        Assert(input.Pointer.Down, "pointer press is tracked");
        AssertEqual(40, input.Pointer.X, "pointer x");
        AssertEqual(120, input.Pointer.Y, "pointer y");

        var crossed = input.PointerMove(map, 200, 120);
        AssertEqual(2, crossed.Count, "crossing regions releases one and presses one");
        AssertEqual("move.left", crossed[0].Action, "releases come first");
        Assert(!crossed[0].Down, "old region released");
        AssertEqual("move.right", crossed[1].Action, "presses come second");
        Assert(crossed[1].Down, "new region pressed");

        var gone = input.PointerUp(map);
        AssertEqual(1, gone.Count, "pointer up releases the region");
        Assert(!gone[0].Down, "released on up");
        Assert(!input.Pointer.Down, "pointer up state");

        // Multi-region points activate every containing region.
        map.BindTouch(180, 100, 60, 40, "fire");
        input.PointerDown(map, 200, 120);
        AssertEqual(2, input.SampleActions().Count, "overlapping regions both hold");

        // JSON roundtrip and v1 compatibility.
        var restored = ActionMap.FromJson(map.ToJson());
        AssertEqual(4, restored.Touches.Count, "touches roundtrip");
        var v1 = ActionMap.FromJson("{\"bindings\":{\"Left\":\"move.left\"}}");
        AssertEqual(0, v1.Touches.Count, "v1 files load without touches");
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson(
            "{\"bindings\":{},\"touches\":[{\"x\":0,\"y\":0,\"width\":0,\"height\":10,\"action\":\"a\"}]}"));

        // Pointer channel determinism: the pointer is input state, it enters
        // the snapshot (only when non-default) and a resumed run reproduces
        // the uninterrupted hash.
        var script = new InputScript();
        script.PointerEvents.Add(new InputPointerEvent { Tick = 1, X = 40, Y = 120, Down = true });
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        var session = new HeadlessSession(world, DemoGame.CreateSchedule(), script, startTick: 0, seed: 42);
        session.Step();

        var snapshot = session.ExportSnapshot();
        AssertEqual(40, snapshot.PointerX, "pointer enters the snapshot");
        Assert(snapshot.PointerDown, "pointer down state in the snapshot");
        var json = SnapshotSerializer.ToJson(snapshot);
        Assert(json.Contains("\"Pointer\""), "non-default pointer is serialized");

        // Resumed run (pointer restored from the snapshot) matches the original.
        var resumedWorld = DemoGame.CreateWorld();
        var resumed = HeadlessSession.FromSnapshot(
            resumedWorld,
            DemoGame.CreateSchedule(),
            SnapshotSerializer.FromJson(json),
            new InputScript());
        for (var i = 0; i < 19; i++) { session.Step(); resumed.Step(); }
        AssertEqual(
            SnapshotSerializer.HashHex(session.ExportSnapshot()),
            SnapshotSerializer.HashHex(resumed.ExportSnapshot()),
            "pointer resume is deterministic");

        // Untouched pointers keep the historical canonical bytes (no Pointer key).
        var plainWorld = DemoGame.CreateWorld();
        DemoGame.Populate(plainWorld);
        var plain = new HeadlessSession(plainWorld, DemoGame.CreateSchedule(), null, startTick: 0, seed: 42);
        Assert(!SnapshotSerializer.ToJson(plain.ExportSnapshot()).Contains("\"Pointer\""),
            "default pointers are omitted from canonical bytes");

        // Recorder symmetry: pointer records feed the script the live session applies.
        var recorder = new InputRecorder();
        recorder.RecordPointer(1, 5, 6, true);
        recorder.RecordPointer(3, 7, 8, false);
        AssertEqual(2, recorder.Script.PointerEvents.Count, "pointer events recorded");
        var recorded = InputScript.FromJson(recorder.Script.ToJson());
        var state = new InputState();
        recorded.Apply(state, 1);
        Assert(state.PointerDown && state.PointerX == 5, "recorded pointer applies");
        recorded.Apply(state, 3);
        Assert(!state.PointerDown && state.PointerX == 7, "recorded pointer release applies");
        AssertEqual(1, recorded.UpToTick(1).PointerEvents.Count, "pointer events respect the tick window");
    }

    private static void InputGesturesAndAnalog()
    {
        var map = ActionMap.Default();
        map.BindSwipe("right", "fire");
        map.BindSwipe("up", "jump", minDistance: 10);
        map.BindAnalog("throttle", "righttrigger", "unsigned");
        map.BindAnalog("steer", "leftx", "signed", invert: true);
        map.BindTouch(0, 0, 160, 180, "move.left");
        map.BindTouch(160, 0, 160, 180, "fire");
        var input = new ActionInputSource();

        // Swipes are pure geometry: dominant axis over the min distance.
        input.PointerDown(map, 0, 100, 100);
        input.PointerUp(map, 0);
        AssertEqual(0, input.TakeSwipePulses().Count, "no movement is no swipe");

        input.PointerDown(map, 0, 100, 100);
        input.PointerMove(map, 0, 140, 102);
        input.PointerUp(map, 0);
        var pulses = input.TakeSwipePulses();
        AssertEqual(1, pulses.Count, "swipe queues one pulse");
        AssertEqual("fire", pulses[0], "right swipe maps to its action");
        AssertEqual(0, input.TakeSwipePulses().Count, "pulses drain exactly once");

        input.PointerDown(map, 0, 100, 100);
        input.PointerMove(map, 0, 103, 60);
        input.PointerUp(map, 0);
        AssertEqual("jump", input.TakeSwipePulses()[0], "up swipe maps to its action");

        input.PointerDown(map, 0, 100, 100);
        input.PointerMove(map, 0, 110, 100);
        input.PointerUp(map, 0);
        AssertEqual(0, input.TakeSwipePulses().Count, "below min distance is no swipe");

        // Multi-touch: two fingers hold two regions at once (virtual gamepad).
        input.PointerDown(map, 1, 40, 90);
        input.PointerDown(map, 2, 200, 90);
        AssertEqual(2, input.SampleActions().Count, "two touches hold two actions");
        var released = input.PointerUp(map, 1);
        AssertEqual(1, released.Count, "one touch up releases only its region");
        Assert(input.SampleActions().ContainsKey("fire"), "the other touch keeps its action");
        input.PointerUp(map, 2);

        // Analog channels: deadzone, rescale and invert, emitted on change only.
        input.UpdateGamepadAxis(map, "righttrigger", 1.0f);
        var changes = input.TakeAnalogChanges();
        AssertEqual(1, changes.Count, "analog change emitted");
        AssertEqual("throttle", changes[0].Channel, "channel name");
        AssertEqual((byte)255, changes[0].Value, "full trigger maps to 255");

        input.UpdateGamepadAxis(map, "righttrigger", 0.5f);
        changes = input.TakeAnalogChanges();
        AssertEqual((byte)116, changes[0].Value, "deadzone rescales the mid value");

        input.UpdateGamepadAxis(map, "righttrigger", 0.04f);
        changes = input.TakeAnalogChanges();
        AssertEqual((byte)0, changes[0].Value, "inside the deadzone collapses to rest");

        input.UpdateGamepadAxis(map, "leftx", -1f);
        changes = input.TakeAnalogChanges();
        AssertEqual("steer", changes[0].Channel, "steer channel");
        AssertEqual((byte)255, changes[0].Value, "invert flips the sign");
        AssertEqual(0, input.TakeAnalogChanges().Count, "unchanged values do not re-emit");

        // Analog channels enter the snapshot only when present and survive
        // restore; resumed runs reproduce the uninterrupted hash.
        var script = new InputScript();
        script.AnalogEvents.Add(new InputAnalogEvent { Tick = 1, Channel = "throttle", Value = 200 });
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        var session = new HeadlessSession(world, DemoGame.CreateSchedule(), script, startTick: 0, seed: 42);
        session.Step();
        var json = SnapshotSerializer.ToJson(session.ExportSnapshot());
        Assert(json.Contains("\"Analogs\""), "analogs are serialized when present");
        AssertEqual((byte)200, SnapshotSerializer.FromJson(json).Analogs["throttle"], "analog survives the snapshot");

        var resumed = HeadlessSession.FromSnapshot(
            DemoGame.CreateWorld(),
            DemoGame.CreateSchedule(),
            SnapshotSerializer.FromJson(json),
            new InputScript());
        for (var i = 0; i < 19; i++) { session.Step(); resumed.Step(); }
        AssertEqual(
            SnapshotSerializer.HashHex(session.ExportSnapshot()),
            SnapshotSerializer.HashHex(resumed.ExportSnapshot()),
            "analog resume is deterministic");

        var plainWorld = DemoGame.CreateWorld();
        DemoGame.Populate(plainWorld);
        var plain = new HeadlessSession(plainWorld, DemoGame.CreateSchedule(), null, startTick: 0, seed: 42);
        Assert(!SnapshotSerializer.ToJson(plain.ExportSnapshot()).Contains("\"Analogs\""),
            "analog-less games keep the historical canonical bytes");

        // JSON roundtrips and v1 compatibility for the new vocabularies.
        var restored = ActionMap.FromJson(map.ToJson());
        AssertEqual(2, restored.Swipes.Count, "swipes roundtrip");
        AssertEqual(2, restored.Analogs.Count, "analogs roundtrip");
        AssertEqual(true, restored.Analogs[1].Invert, "analog invert roundtrip");
        var v1 = ActionMap.FromJson("{\"bindings\":{\"Left\":\"move.left\"}}");
        AssertEqual(0, v1.Swipes.Count + v1.Analogs.Count, "v1 files load without swipes/analogs");
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson(
            "{\"bindings\":{},\"swipes\":[{\"direction\":\"diagonal\",\"action\":\"a\"}]}"));
        AssertThrows<InvalidDataException>(() => ActionMap.FromJson(
            "{\"bindings\":{},\"analogs\":[{\"channel\":\"c\",\"axis\":\"leftx\",\"range\":\"weird\"}]}"));
    }

    private static void ResourceQueries()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var inputs = Path.Combine(root, "examples", "inputs.json");

        // Scalar resources are addressable as single-segment query paths.
        var run = RunCli(
            "run", "--ticks", "200", "--seed", "42", "--input", inputs,
            "--get", "score", "--get", "player.Health.Hp", "--json");
        AssertEqual(0, run.ExitCode, "resource query exit");
        var values = JsonDocument.Parse(run.StdOut).RootElement.GetProperty("values");
        AssertEqual(1, values.GetProperty("score").GetInt32(), "resource query returns the value");
        AssertEqual(10, values.GetProperty("player.Health.Hp").GetInt32(), "field query still works");

        // Watch terms compare resources too: stop at the gem pickup tick.
        var stopped = RunCli(
            "run", "--ticks", "200", "--seed", "42", "--input", inputs,
            "--stop-when", "score >= 1", "--get", "score", "--json");
        var stoppedJson = JsonDocument.Parse(stopped.StdOut).RootElement;
        AssertEqual("watch", stoppedJson.GetProperty("stopReason").GetString(), "resource watch stops the run");
        AssertEqual(
            1,
            stoppedJson.GetProperty("values").GetProperty("score").GetInt32(),
            "run stopped right at the pickup");

        // Unknown resources fail helpfully and list the known ones.
        var missing = RunCli("run", "--ticks", "1", "--get", "nosuch", "--json");
        AssertEqual(1, missing.ExitCode, "unknown resource exit code");
        var message = JsonDocument.Parse(missing.StdOut).RootElement
            .GetProperty("error").GetProperty("message").GetString()!;
        Assert(message.Contains("score"), "error lists the known resources");
    }

    private static void CliRunOutputShapes()
    {
        // Regression for the shapes agents parse: a hand-written JSON writer
        // silently used to drop or crash on diagnostic objects.
        var run = RunCli(
            "run", "--ticks", "1200", "--seed", "42",
            "--stop-when", "player.Health.Hp<=0",
            "--why-died", "--trace",
            "--why-not-visible", "ghost", "--why-not-visible", "offscreen.sign",
            "--what-at", "44,94", "--what-at", "10,10",
            "--get", "player.Health.Hp",
            "--json");
        AssertEqual(0, run.ExitCode, "run exit code");

        var json = JsonDocument.Parse(run.StdOut).RootElement;
        AssertEqual(416, json.GetProperty("finalTick").GetInt32(), "watch stop tick");

        var chain = json.GetProperty("whyDied").GetProperty("chain");
        AssertEqual(3, chain.GetArrayLength(), "why-died chain length");
        AssertEqual("contact", chain[0].GetProperty("type").GetString(), "chain root");
        AssertEqual("died", chain[2].GetProperty("type").GetString(), "chain leaf");
        AssertEqual(24L, chain[1].GetProperty("causedBy").GetInt64(), "chain parent link");
        AssertEqual("player", chain[2].GetProperty("source").GetString(), "chain source");

        var events = json.GetProperty("events");
        Assert(events.GetArrayLength() > 0, "trace events present");
        AssertEqual("gem.spawned", events[0].GetProperty("type").GetString(), "event shape");
        Assert(events[0].TryGetProperty("data", out _), "event data present");

        var visibility = json.GetProperty("visibility");
        AssertEqual(2, visibility.GetArrayLength(), "repeatable why-not-visible");
        AssertEqual("Invisible", visibility[0].GetProperty("code").GetString(), "ghost reason");
        AssertEqual("Offscreen", visibility[1].GetProperty("code").GetString(), "sign reason");

        var whatAt = json.GetProperty("whatAt");
        AssertEqual(2, whatAt.GetArrayLength(), "repeatable what-at");
        Assert(whatAt[0].GetProperty("entityId").GetInt32() > 0, "pixel hit has an entity id");
        Assert(whatAt[0].GetProperty("entityName").GetString() is not null, "pixel hit has an entity name");
        Assert(!whatAt[0].GetProperty("background").GetBoolean(), "pixel hit is not background");
        Assert(whatAt[1].GetProperty("background").GetBoolean(), "pixel background");

        AssertEqual(0, json.GetProperty("values").GetProperty("player.Health.Hp").GetInt32(), "get value");

        // Render diagnostics ride along whenever a frame is rendered.
        var renderStats = json.GetProperty("renderStats");
        Assert(renderStats.GetProperty("drawCalls").GetInt32() > 0, "render stats report draw calls");
        Assert(renderStats.GetProperty("submitMs").GetDouble() >= 0d, "render stats report timing");
        AssertEqual(16, json.GetProperty("frameHash").GetString()!.Length, "frame hash in run output");

        var all = RunCli("run", "--ticks", "120", "--seed", "42", "--why-not-visible", "all", "--json");
        var allVisibility = JsonDocument.Parse(all.StdOut).RootElement.GetProperty("visibility");
        Assert(allVisibility.GetArrayLength() >= 5, "all reports every named entity");
        AssertEqual("player", allVisibility[0].GetProperty("entity").GetString(), "all starts at the player");
        Assert(allVisibility[0].GetProperty("drawn").GetBoolean(), "player is drawn");
    }

    private static void CliErrorEnvelope()
    {
        var usage = RunCli("run", "--ticks", "abc", "--json");
        AssertEqual(2, usage.ExitCode, "usage exit code");
        var usageError = JsonDocument.Parse(usage.StdOut).RootElement;
        Assert(!usageError.GetProperty("ok").GetBoolean(), "usage ok flag");
        AssertEqual("usage", usageError.GetProperty("error").GetProperty("code").GetString(), "usage code");

        var unknown = RunCli("nope", "--json");
        AssertEqual(2, unknown.ExitCode, "unknown command exit code");
        AssertEqual("usage", JsonDocument.Parse(unknown.StdOut).RootElement.GetProperty("error").GetProperty("code").GetString(), "unknown command code");

        var query = RunCli("run", "--ticks", "1", "--get", "player.Nope.Hp", "--json");
        AssertEqual(1, query.ExitCode, "query error exit code");
        AssertEqual(
            "query_failed",
            JsonDocument.Parse(query.StdOut).RootElement.GetProperty("error").GetProperty("code").GetString(),
            "query error code");
    }

    private static void CliReplayShapes()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var fixture = Path.Combine(root, "tasks", "fixtures", "demo-200.replay.json");

        var ok = RunCli("replay", fixture, "--json");
        AssertEqual(0, ok.ExitCode, "replay exit code");
        var okJson = JsonDocument.Parse(ok.StdOut).RootElement;
        AssertEqual(true, okJson.GetProperty("hashMatches").GetBoolean(), "replay matches");
        AssertEqual("3540e32c5b1fd5ae", okJson.GetProperty("expectedHash").GetString(), "replay hash");

        // A corrupted expected hash must be reported as a mismatch with exit 3.
        var broken = File.ReadAllText(fixture).Replace("3540e32c5b1fd5ae", "deadbeefdeadbeef");
        var brokenPath = Path.Combine(Path.GetTempPath(), "niantu-broken-replay.json");
        File.WriteAllText(brokenPath, broken);
        try
        {
            var mismatch = RunCli("replay", brokenPath, "--json");
            AssertEqual(3, mismatch.ExitCode, "mismatch exit code");
            var mismatchJson = JsonDocument.Parse(mismatch.StdOut).RootElement;
            AssertEqual(false, mismatchJson.GetProperty("hashMatches").GetBoolean(), "mismatch flag");
            AssertEqual(
                "replay_mismatch",
                mismatchJson.GetProperty("error").GetProperty("code").GetString(),
                "mismatch code");
        }
        finally
        {
            File.Delete(brokenPath);
        }
    }

    private static void ReplayMidRunAndCheckpoints()
    {
        var outDir = Path.Combine(Path.GetTempPath(), "niantu-replay-a3");
        Directory.CreateDirectory(outDir);
        try
        {
            // One uninterrupted run with all three input streams and
            // checkpoints every 10 ticks.
            var inputs = new InputScript();
            inputs.Events.Add(new InputEvent { Tick = 5, Action = "move.right", Down = true });
            inputs.Events.Add(new InputEvent { Tick = 20, Action = "move.right", Down = false });
            inputs.PointerEvents.Add(new InputPointerEvent { Tick = 10, X = 40, Y = 90, Down = true });
            inputs.PointerEvents.Add(new InputPointerEvent { Tick = 30, X = 41, Y = 91, Down = false });
            inputs.AnalogEvents.Add(new InputAnalogEvent { Tick = 15, Channel = "throttle", Value = 200 });

            var world = DemoGame.CreateWorld();
            DemoGame.Populate(world);
            var session = new HeadlessSession(world, DemoGame.CreateSchedule(), inputs, startTick: 0, seed: 42);
            var result = session.Run(new RunOptions { UntilTick = 40, CheckpointEvery = 10 });
            AssertEqual(4, result.Checkpoints.Count, "checkpoints captured every 10 ticks");
            AssertEqual(10, result.Checkpoints[0].Tick, "first checkpoint tick");
            AssertEqual(16, result.Checkpoints[0].Hash.Length, "checkpoint hash shape");

            // The replay file keeps every input stream and the checkpoints.
            var replay = new ReplayFile
            {
                Game = DemoGame.Id,
                Seed = 42,
                StartTick = 0,
                FinalTick = result.FinalTick,
                FinalHash = result.FinalHash,
                Inputs = result.EffectiveInputs.Events,
                PointerInputs = result.EffectiveInputs.PointerEvents,
                AnalogInputs = result.EffectiveInputs.AnalogEvents,
                Checkpoints = result.Checkpoints
            };
            var restored = ReplayFile.FromJson(replay.ToJson());
            AssertEqual(2, restored.Inputs.Count, "action inputs survive the replay file");
            AssertEqual(2, restored.PointerInputs.Count, "pointer inputs survive the replay file");
            AssertEqual(1, restored.AnalogInputs.Count, "analog inputs survive the replay file");
            AssertEqual(4, restored.Checkpoints.Count, "checkpoints survive the replay file");

            // CLI replay verifies the run and reports the checkpoint count.
            var replayPath = Path.Combine(outDir, "full.replay.json");
            File.WriteAllText(replayPath, replay.ToJson());
            var ok = RunCli("replay", replayPath, "--json");
            AssertEqual(0, ok.ExitCode, "full replay exit code");
            var okJson = JsonDocument.Parse(ok.StdOut).RootElement;
            AssertEqual(true, okJson.GetProperty("hashMatches").GetBoolean(), "full replay matches");
            AssertEqual(4, okJson.GetProperty("checkpointsVerified").GetInt32(), "checkpoints verified");

            // A tampered checkpoint is caught at its tick, before the final hash.
            var tampered = ReplayFile.FromJson(replay.ToJson());
            tampered.Checkpoints[1].Hash = "0123456789abcdef";
            var tamperedPath = Path.Combine(outDir, "tampered.replay.json");
            File.WriteAllText(tamperedPath, tampered.ToJson());
            var bad = RunCli("replay", tamperedPath, "--json");
            AssertEqual(3, bad.ExitCode, "tampered checkpoint exit code");
            var badJson = JsonDocument.Parse(bad.StdOut).RootElement;
            AssertEqual(
                "replay_mismatch",
                badJson.GetProperty("error").GetProperty("code").GetString(),
                "tampered checkpoint code");
            Assert(
                badJson.GetProperty("error").GetProperty("message").GetString()!.Contains("checkpoint hash mismatch at tick 20"),
                "tampered checkpoint names its tick");
            AssertEqual(1, badJson.GetProperty("checkpointsVerified").GetInt32(), "checkpoints before the bad one");

            // Mid-run start: a replay carrying the tick-20 snapshot and the
            // same absolute-tick inputs reproduces the uninterrupted hash.
            var midWorld = DemoGame.CreateWorld();
            DemoGame.Populate(midWorld);
            var mid = new HeadlessSession(midWorld, DemoGame.CreateSchedule(), inputs, startTick: 0, seed: 42);
            mid.Run(new RunOptions { UntilTick = 20 });
            var midReplay = new ReplayFile
            {
                Game = DemoGame.Id,
                StartTick = 20,
                StartSnapshot = SnapshotSerializer.ToJson(mid.ExportSnapshot()),
                FinalTick = result.FinalTick,
                FinalHash = result.FinalHash,
                Inputs = result.EffectiveInputs.Events,
                PointerInputs = result.EffectiveInputs.PointerEvents,
                AnalogInputs = result.EffectiveInputs.AnalogEvents
            };
            var midPath = Path.Combine(outDir, "mid.replay.json");
            File.WriteAllText(midPath, midReplay.ToJson());
            var midOk = RunCli("replay", midPath, "--json");
            AssertEqual(0, midOk.ExitCode, "mid-run replay exit code");
            var midJson = JsonDocument.Parse(midOk.StdOut).RootElement;
            AssertEqual(true, midJson.GetProperty("hashMatches").GetBoolean(), "mid-run replay matches");
            AssertEqual(20, midJson.GetProperty("startTick").GetInt32(), "mid-run start tick");

            // Validation: the two start modes are mutually exclusive and
            // mid-run starts must carry their snapshot.
            AssertThrows<InvalidDataException>(() => ReplayFile.FromJson(
                "{\"game\":\"x\",\"startTick\":0,\"finalTick\":1,\"finalHash\":\"0123456789abcdef\"," +
                "\"startSnapshot\":\"{}\"}"));
            AssertThrows<InvalidDataException>(() => ReplayFile.FromJson(
                "{\"game\":\"x\",\"startTick\":5,\"finalTick\":6,\"finalHash\":\"0123456789abcdef\"}"));
            AssertThrows<InvalidDataException>(() => ReplayFile.FromJson(
                "{\"game\":\"x\",\"startTick\":0,\"finalTick\":2,\"finalHash\":\"0123456789abcdef\"," +
                "\"checkpoints\":[{\"tick\":3,\"hash\":\"0123456789abcdef\",\"snapshot\":\"{}\"}]}"));
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }

    private static void EventsLogRoundtrip()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var inputPath = Path.Combine(root, "examples", "inputs.json");
        var outDir = Path.Combine(Path.GetTempPath(), "niantu-events-log");
        Directory.CreateDirectory(outDir);
        try
        {
            // Export: a run writes its event log with aggregates and a content hash.
            var logPath = Path.Combine(outDir, "run.events.json");
            var exported = RunCli("run", "--ticks", "200", "--seed", "42", "--input", inputPath,
                "--events-out", logPath, "--json");
            AssertEqual(0, exported.ExitCode, "events export exit code");

            var logJson = File.ReadAllText(logPath);
            var log = EventLogFile.FromJson(logJson, logPath);
            AssertEqual(1, log.Version, "events version");
            AssertEqual(8, log.EventCount, "event count for the reference run");
            AssertEqual(log.Events.Count, log.EventCount, "eventCount matches the events array");
            AssertEqual(0L, log.DroppedCount, "no events dropped under the default capacity");
            AssertEqual(16, log.Hash.Length, "events hash shape");
            AssertEqual(log.Events.Count, log.ByType.Values.Sum(), "byType sums to the event count");
            AssertEqual(logJson, log.ToJson(), "canonical roundtrip is byte identical");

            // Import (回灌): the same run against the persisted log matches by content and hash.
            var verified = RunCli("run", "--ticks", "200", "--seed", "42", "--input", inputPath,
                "--events-in", logPath, "--json");
            AssertEqual(0, verified.ExitCode, "events import exit code");
            var verifiedJson = JsonDocument.Parse(verified.StdOut).RootElement;
            AssertEqual(true, verifiedJson.GetProperty("eventsMatch").GetBoolean(), "events match");
            AssertEqual(log.Hash, verifiedJson.GetProperty("eventsHash").GetString(), "events hash reproduced");

            // A tampered event is caught with its first divergence point.
            var tampered = log.Events[3];
            log.Events[3] = new SimEvent
            {
                Id = tampered.Id, Tick = tampered.Tick, Type = "tampered.type",
                Source = tampered.Source, CausedBy = tampered.CausedBy, Data = tampered.Data
            };
            var tamperedPath = Path.Combine(outDir, "tampered.events.json");
            File.WriteAllText(tamperedPath, log.ToJson());
            var bad = RunCli("run", "--ticks", "200", "--seed", "42", "--input", inputPath,
                "--events-in", tamperedPath, "--json");
            AssertEqual(3, bad.ExitCode, "events mismatch exit code");
            var badJson = JsonDocument.Parse(bad.StdOut).RootElement;
            AssertEqual(
                "events_mismatch",
                badJson.GetProperty("error").GetProperty("code").GetString(),
                "events mismatch code");
            AssertEqual(
                3,
                badJson.GetProperty("error").GetProperty("firstDivergence").GetProperty("index").GetInt32(),
                "first divergence index");

            // Offline aggregate (聚合): reload the persisted log without re-running.
            var aggregate = RunCli("events", logPath, "--json");
            AssertEqual(0, aggregate.ExitCode, "events command exit code");
            var aggregateJson = JsonDocument.Parse(aggregate.StdOut).RootElement;
            AssertEqual(true, aggregateJson.GetProperty("hashMatches").GetBoolean(), "persisted hash validates");
            AssertEqual(8, aggregateJson.GetProperty("eventCount").GetInt32(), "aggregate event count");
            AssertEqual(
                6,
                aggregateJson.GetProperty("byType").GetProperty("gem.spawned").GetInt32(),
                "aggregate by-type count");

            // Filtering (采样): exact type filter and tick range.
            var filtered = RunCli("events", logPath, "--type", "gem.spawned", "--json");
            var filteredJson = JsonDocument.Parse(filtered.StdOut).RootElement;
            AssertEqual(6, filteredJson.GetProperty("matchedCount").GetInt32(), "type filter matches");
            AssertEqual(6, filteredJson.GetProperty("listedCount").GetInt32(), "type filter lists");
            var ranged = RunCli("events", logPath, "--tick-from", "0", "--tick-to", "10", "--limit", "3", "--json");
            var rangedJson = JsonDocument.Parse(ranged.StdOut).RootElement;
            Assert(rangedJson.GetProperty("matchedCount").GetInt32() >= 3, "tick range matches events");
            AssertEqual(3, rangedJson.GetProperty("listedCount").GetInt32(), "listing is capped by --limit");

            // The capacity ring reports how many events it dropped.
            var trace = new EventTrace { Capacity = 3 };
            for (var i = 0; i < 5; i++) trace.Emit(i, "tick.test", "probe");
            AssertEqual(2L, trace.DroppedCount, "ring drop count");
            trace.Clear();
            AssertEqual(0L, trace.DroppedCount, "drop count resets with the trace");

            // Validation: unknown versions and inconsistent counts are rejected.
            AssertThrows<InvalidDataException>(() => EventLogFile.FromJson(
                "{\"version\":2,\"game\":\"x\",\"finalTick\":1,\"eventCount\":0,\"hash\":\"0123456789abcdef\",\"events\":[]}"));
            AssertThrows<InvalidDataException>(() => EventLogFile.FromJson(
                "{\"version\":1,\"game\":\"x\",\"finalTick\":1,\"eventCount\":2,\"hash\":\"0123456789abcdef\",\"events\":[]}"));
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }

    private sealed class StubGame : IGame
    {
        public StubGame(string id) => Id = id;
        public string Id { get; }
        public int ViewportWidth => 320;
        public int ViewportHeight => 180;
        public IReadOnlyList<string> Actions { get; } = Array.Empty<string>();
        public ComponentCatalog CreateCatalog() => new();
        public World CreateWorld() => throw new NotSupportedException();
        public Schedule CreateSchedule(IReadOnlyList<string>? systems = null) =>
            throw new NotSupportedException();
        public void Populate(World world) { }
        public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
            throw new NotSupportedException();
        public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
            throw new NotSupportedException();
        public Dictionary<string, object?> Summary(World world) => new();
    }

    private static void GameRegistryRegistration()
    {
        var registry = new GameRegistry();
        registry.Register(new StubGame("ext.alpha"));
        registry.Register(new StubGame("ext.beta"));

        AssertEqual(2, registry.All.Count, "registered games listed");
        AssertEqual("ext.alpha", registry.Default.Id, "first registered is the default");
        AssertEqual("ext.beta", registry.Find("ext.beta").Id, "find by id");
        AssertThrows<KeyNotFoundException>(() => registry.Find("no.such.game"));
    }

    private static void GameRegistryPriority()
    {
        var registry = new GameRegistry();
        registry.RegisterBuiltins(new StubGame("builtin.alpha"), new StubGame("builtin.beta"));
        registry.Register(new StubGame("ext.solo"));

        AssertEqual(3, registry.All.Count, "explicit + built-ins");
        AssertEqual("ext.solo", registry.All[0].Id, "explicit games come first");
        AssertEqual("ext.solo", registry.Default.Id, "explicit game is the default");
        AssertEqual("builtin.alpha", registry.All[1].Id, "built-in order preserved");

        // Built-ins alone keep the historical default: the first entry.
        var plain = new GameRegistry();
        plain.RegisterBuiltins(new StubGame("builtin.alpha"));
        AssertEqual("builtin.alpha", plain.Default.Id, "built-in default");
    }

    private static void GameRegistryDuplicateIds()
    {
        var registry = new GameRegistry();
        registry.Register(new StubGame("ext.dup"));
        var clash = AssertThrows<InvalidOperationException>(
            () => registry.Register(new StubGame("ext.dup")));
        Assert(clash.Message.Contains("ext.dup"), "duplicate error names the id");

        // Built-in arrays may not repeat an id either. Explicit-vs-built-in
        // is a different story: see GameRegistryTwinShadowing.
        var seeded = new GameRegistry();
        AssertThrows<InvalidOperationException>(() =>
            seeded.RegisterBuiltins(new StubGame("builtin.alpha"), new StubGame("builtin.alpha")));
    }

    private static void GameRegistryTwinShadowing()
    {
        // Migration state: the external version of a game being moved out of
        // the repo runs with the same id while the built-in twin still ships
        // with the host entry. The explicit version wins in either seeding
        // order, and the twin never reaches the table.
        var builtinFirst = new GameRegistry();
        builtinFirst.RegisterBuiltins(new StubGame("builtin.alpha"), new StubGame("twin.game"));
        var external = new StubGame("twin.game");
        builtinFirst.Register(external);
        AssertEqual(2, builtinFirst.All.Count, "built-in twin is shadowed, not duplicated");
        Assert(ReferenceEquals(external, builtinFirst.Find("twin.game")), "explicit version resolves");
        AssertEqual("twin.game", builtinFirst.Default.Id, "shadowing game is the default");

        var explicitFirst = new GameRegistry();
        var external2 = new StubGame("twin.game");
        explicitFirst.Register(external2);
        explicitFirst.RegisterBuiltins(new StubGame("builtin.alpha"), new StubGame("twin.game"));
        AssertEqual(2, explicitFirst.All.Count, "shadowing does not depend on seeding order");
        AssertEqual("builtin.alpha", explicitFirst.All[1].Id, "untouched built-ins keep their order");
        Assert(ReferenceEquals(external2, explicitFirst.Find("twin.game")), "explicit version resolves");
    }

    private static void GameRegistryFreezing()
    {
        var registry = new GameRegistry();
        registry.Register(new StubGame("ext.one"));
        _ = registry.Find("ext.one"); // first resolve freezes the table

        var frozen = AssertThrows<InvalidOperationException>(
            () => registry.Register(new StubGame("ext.late")));
        Assert(frozen.Message.Contains("register"), "freeze error explains the rule");

        var seeds = new GameRegistry();
        seeds.RegisterBuiltins(new StubGame("builtin.alpha"));
        AssertThrows<InvalidOperationException>(
            () => seeds.RegisterBuiltins(new StubGame("builtin.beta")));
    }

    private static void HostLibrariesCarryNoBuiltins()
    {
        // docs/migration-plan.md section 7: the host entry libraries (CLI /
        // debug / play / eval) are pure engine surface; the built-in games
        // only travel with the stock host binaries (Niantu.*.App).
        var libraries = new[]
        {
            typeof(Niantu.Cli.CliHost).Assembly,
            typeof(Niantu.Debug.DebugHost).Assembly,
            typeof(Niantu.Play.PlayHost).Assembly,
            typeof(Niantu.Eval.TaskGrader).Assembly
        };
        foreach (var library in libraries)
        foreach (var reference in library.GetReferencedAssemblies())
        {
            Assert(reference.Name != "Niantu.Games",
                $"{library.GetName().Name} references no built-in games assembly");
            Assert(reference.Name != "Niantu.Demo",
                $"{library.GetName().Name} references no demo game assembly");
        }
    }

    private static void SokobanStepping()
    {
        // InputState.Pressed/Released: exactly one edge per transition.
        var state = new InputState();
        Assert(!state.Pressed("jump") && !state.Released("jump") && !state.IsDown("jump"),
            "no edge before any input");
        state.Set("jump", true);
        Assert(state.Pressed("jump") && !state.Released("jump") && state.IsDown("jump"),
            "press edge on the down tick");
        state.BeginTick();
        Assert(!state.Pressed("jump") && state.IsDown("jump"), "edge clears while the hold persists");
        state.Set("jump", true);
        Assert(!state.Pressed("jump"), "repeat-down is not a press");
        state.Set("jump", false);
        Assert(state.Released("jump") && !state.IsDown("jump"), "release edge on the up tick");
        state.Set("jump", true);
        Assert(state.Pressed("jump") && state.Released("jump"),
            "same-tick re-press is a press alongside the release edge");
        state.BeginTick();
        state.Set("jump", false);
        Assert(!state.Pressed("jump") && state.Released("jump") && !state.IsDown("jump"),
            "release leaves neither held nor pressed");

        // Sokoban: tap = exactly one grid step; hold walks slowly (the start
        // row has a four-cell runway to the right).
        AssertEqual(1, SokobanMoves(3, (1, "move.right", true), (2, "move.right", false)),
            "one tap is one step");
        AssertEqual(2, SokobanMoves(3,
                (1, "move.right", true), (2, "move.right", false), (2, "move.right", true), (3, "move.right", false)),
            "double tap is two steps");
        AssertEqual(3, SokobanMoves(45, (1, "move.right", true), (46, "move.right", false)),
            "hold auto-repeats one step per 15 ticks");
        AssertEqual(1, SokobanMoves(4,
                (1, "move.down", true), (2, "move.down", false), (3, "move.down", true), (4, "move.down", false)),
            "a blocked step never counts");
    }

    private static int SokobanMoves(int untilTick, params (int Tick, string Action, bool Down)[] events)
    {
        var game = GameCatalog.Find("niantu.games.sokoban");
        var world = game.CreateWorld();
        game.Populate(world);
        var script = new InputScript();
        foreach (var (tick, action, down) in events)
            script.Events.Add(new InputEvent { Tick = tick, Action = action, Down = down });
        var session = new HeadlessSession(world, game.CreateSchedule(), script, startTick: 0, seed: 0);
        session.Run(new RunOptions { UntilTick = untilTick });
        return (int)game.Summary(world)["moves"]!;
    }

    private static void PlayerSlots()
    {
        // Slots: shared 0 plus per-gamepad slots; union reads merge them.
        var state = new InputState();
        state.Set(0, "move.left", true);
        state.Set(2, "move.left", true);
        Assert(state.IsDown("move.left"), "union read sees any slot");
        Assert(state.IsDown(0, "move.left") && state.IsDown(2, "move.left"), "both slots hold");
        Assert(!state.IsDown(1, "move.left"), "slot 1 stays idle");
        state.Set(0, "move.left", false);
        Assert(state.IsDown("move.left"), "union stays down while slot 2 holds");
        Assert(!state.IsDown(0, "move.left"), "slot 0 released");
        state.Set(2, "move.left", false);
        Assert(!state.IsDown("move.left"), "union up when the last slot releases");

        // Edges are per slot and union-wide.
        state.BeginTick();
        state.Set(2, "jump", true);
        Assert(state.Pressed("jump") && state.Pressed(2, "jump") && !state.Pressed(1, "jump"),
            "press edge is union-wide and per slot");
        state.BeginTick();
        state.Set(2, "jump", false);
        Assert(state.Released("jump") && state.Released(2, "jump"), "release edge per slot");

        // Analog channels: merged keeps last-writer, per-slot reads stay clean.
        state.SetAnalog(1, "stick.x", 200);
        state.SetAnalog(2, "stick.x", 100);
        AssertEqual((byte)100, state.GetAnalog("stick.x"), "merged analog is last writer");
        AssertEqual((byte)200, state.GetAnalog(1, "stick.x"), "per-slot analog stays attributed");
        AssertEqual((byte)100, state.GetAnalog(2, "stick.x"), "per-slot analog for slot 2");
        AssertThrows<ArgumentOutOfRangeException>(
            () => state.Set(InputState.MaxPlayers, "jump", true), "slot range guard");

        // Two gamepads on one action: each slot keeps its own transitions.
        var map = ActionMap.Default();
        var pads = new ActionInputSource();
        var pad1Down = pads.UpdateGamepadButton(map, "a", true, 1);
        Assert(pad1Down is not null && pad1Down.Value.Down && pad1Down.Value.Player == 1, "pad 1 press carries its slot");
        var pad2Down = pads.UpdateGamepadButton(map, "a", true, 2);
        Assert(pad2Down is not null && pad2Down.Value.Player == 2, "pad 2 press carries its slot");
        var pad1Up = pads.UpdateGamepadButton(map, "a", false, 1);
        Assert(pad1Up is not null && !pad1Up.Value.Down && pads.SampleActions().ContainsKey("jump"),
            "pad 1 release leaves the union held by pad 2");
        var pad2Up = pads.UpdateGamepadButton(map, "a", false, 2);
        Assert(pad2Up is not null && !pads.SampleActions().ContainsKey("jump"), "pad 2 release empties the union");

        // Snapshot v2: per-player input state round-trips through JSON.
        var game = GameCatalog.Find("niantu.games.sokoban");
        var world = game.CreateWorld();
        game.Populate(world);
        var script = new InputScript();
        script.Events.Add(new InputEvent { Tick = 1, Action = "move.right", Down = true, Player = 2 });
        var session = new HeadlessSession(world, game.CreateSchedule(), script, startTick: 0, seed: 0);
        session.Run(new RunOptions { UntilTick = 3 });
        var snapshot = session.ExportSnapshot();
        AssertEqual(2, snapshot.Version, "multiplayer input marks the snapshot v2");
        AssertEqual(1, snapshot.Players.Count, "one occupied slot beyond the shared one");
        AssertEqual(2, snapshot.Players[0].P, "slot 2 recorded");
        AssertEqual("move.right", snapshot.Players[0].Held.Single(), "held action recorded per slot");

        var json = SnapshotSerializer.ToJson(snapshot);
        Assert(json.Contains("\"Players\""), "v2 JSON carries the Players block");
        var restored = SnapshotSerializer.FromJson(json);
        AssertEqual(json, SnapshotSerializer.ToJson(restored), "v2 snapshot round-trips byte-stable");
        var world2 = game.CreateWorld();
        game.Populate(world2);
        var resumed = HeadlessSession.FromSnapshot(world2, game.CreateSchedule(), restored);
        AssertEqual(json, SnapshotSerializer.ToJson(resumed.ExportSnapshot()),
            "a restored session re-exports the same state");

        // v1 stays byte-stable and player-less; the version gate fails fast.
        var plainWorld = game.CreateWorld();
        game.Populate(plainWorld);
        var plain = new HeadlessSession(plainWorld, game.CreateSchedule(), new InputScript(), startTick: 0, seed: 0);
        plain.Run(new RunOptions { UntilTick = 3 });
        var plainJson = SnapshotSerializer.ToJson(plain.ExportSnapshot());
        AssertEqual(1, plain.ExportSnapshot().Version, "single-player snapshots stay v1");
        Assert(!plainJson.Contains("Players"), "v1 JSON omits the Players block");
        AssertThrows<InvalidDataException>(
            () => SnapshotSerializer.FromJson(plainJson.Replace("\"Version\":1", "\"Version\":4")),
            "unknown snapshot version fails fast");

        // Replay scripts carry the optional player key and omit it for slot 0.
        var replay = new ReplayFile
        {
            Game = game.Id,
            Seed = 0,
            StartTick = 0,
            FinalTick = 3,
            FinalHash = "0000000000000000",
            Inputs = new List<InputEvent>
            {
                new() { Tick = 1, Action = "move.right", Down = true, Player = 2 },
                new() { Tick = 2, Action = "move.left", Down = true }
            }
        };
        var parsedReplay = ReplayFile.FromJson(replay.ToJson());
        AssertEqual(2, parsedReplay.Inputs[0].Player, "player key round-trips");
        AssertEqual(0, parsedReplay.Inputs[1].Player, "player defaults to the shared slot");
        replay.Inputs.RemoveAt(0);
        Assert(!replay.ToJson().Contains("player"), "single-player replay bytes are unchanged");
    }

    private sealed class RumbleSystem : ISystem
    {
        public string Name => "rumble";

        public void Tick(World world, TickContext ctx)
        {
            ctx.Rumble(1, 0.5f, 1f, 120);
            ctx.StopRumble(2);
        }
    }

    private static void ActionStrength()
    {
        // Held default is full strength; explicit values are analog magnitude.
        var state = new InputState();
        state.Set(0, "move.right", true);
        AssertEqual((byte)255, state.GetStrength("move.right"), "digital hold is full strength");
        AssertEqual((byte)0, state.GetStrength("move.left"), "up action has no strength");
        state.SetStrength(0, "move.right", 153);
        AssertEqual((byte)153, state.GetStrength("move.right"), "explicit analog strength");
        AssertEqual((byte)153, state.GetStrength(0, "move.right"), "per-slot strength");
        state.Set(2, "move.right", true);
        state.SetStrength(2, "move.right", 64);
        AssertEqual((byte)153, state.GetStrength("move.right"), "union read takes the strongest slot");
        state.Set(0, "move.right", false);
        AssertEqual((byte)64, state.GetStrength("move.right"), "releasing one slot leaves the other's strength");
        state.Set(2, "move.right", false);
        AssertEqual((byte)0, state.GetStrength("move.right"), "release clears strength");
        state.Set(2, "move.right", true);
        AssertEqual((byte)255, state.GetStrength(2, "move.right"), "re-press without an event is full again");

        // Source: axis magnitude drives strength, digital sources snap to full.
        var map = new ActionMap();
        map.BindAxis("leftx", "move.left", "move.right");
        map.BindButton("fire", "move.right");
        var source = new ActionInputSource();
        AssertEqual(1, source.UpdateGamepadAxis(map, "leftx", 0.6f, player: 1).Count, "axis press at threshold");
        var atPress = source.TakeStrengthChanges();
        AssertEqual(1, atPress.Count, "press strength follows the axis magnitude");
        AssertEqual("move.right", atPress[0].Action, "strength action");
        Assert(atPress[0].Value is > 140 and < 165, "strength is ~0.6 * 255");
        source.UpdateGamepadAxis(map, "leftx", 0.9f, player: 1);
        var onMove = source.TakeStrengthChanges();
        AssertEqual(1, onMove.Count, "magnitude change emits strength without a transition");
        Assert(onMove[0].Value is > 220, "strength is ~0.9 * 255");
        source.UpdateGamepadButton(map, "fire", true, player: 1);
        var snap = source.TakeStrengthChanges();
        AssertEqual(1, snap.Count, "digital source snaps the strength to full");
        AssertEqual((byte)255, snap[0].Value, "full strength event");
        source.UpdateGamepadButton(map, "fire", false, player: 1);
        var snapBack = source.TakeStrengthChanges();
        AssertEqual(1, snapBack.Count, "releasing the digital source returns to the axis magnitude");
        Assert(snapBack[0].Value is > 220, "back to the axis magnitude");
        AssertEqual(1, source.UpdateGamepadAxis(map, "leftx", 0.2f, player: 1).Count, "axis release below the threshold");
        AssertEqual(0, source.TakeStrengthChanges().Count, "release emits no strength (cleared with the hold)");

        // Strength state round-trips through snapshot v3 and the replay key.
        var game = GameCatalog.Find("niantu.games.sokoban");
        var world = game.CreateWorld();
        game.Populate(world);
        var script = new InputScript();
        script.Events.Add(new InputEvent { Tick = 1, Action = "move.right", Down = true, Player = 2 });
        script.StrengthEvents.Add(new InputStrengthEvent { Tick = 1, Action = "move.right", Value = 153, Player = 2 });
        var session = new HeadlessSession(world, game.CreateSchedule(), script, startTick: 0, seed: 0);
        session.Run(new RunOptions { UntilTick = 3 });
        var snapshot = session.ExportSnapshot();
        AssertEqual(3, snapshot.Version, "strength state marks the snapshot v3");
        AssertEqual((byte)153, snapshot.Players[0].Strengths["move.right"], "strength recorded per slot");
        var json = SnapshotSerializer.ToJson(snapshot);
        Assert(json.Contains("\"Strengths\""), "v3 JSON carries the strengths block");
        var restored = SnapshotSerializer.FromJson(json);
        AssertEqual(json, SnapshotSerializer.ToJson(restored), "v3 snapshot round-trips byte-stable");
        var world2 = game.CreateWorld();
        game.Populate(world2);
        var resumed = HeadlessSession.FromSnapshot(world2, game.CreateSchedule(), restored);
        AssertEqual(json, SnapshotSerializer.ToJson(resumed.ExportSnapshot()),
            "a restored session re-exports the same state");

        var replay = new ReplayFile
        {
            Game = game.Id,
            Seed = 0,
            StartTick = 0,
            FinalTick = 3,
            FinalHash = "0000000000000000",
            Inputs = { new InputEvent { Tick = 1, Action = "move.right", Down = true, Player = 2 } },
            StrengthInputs = { new InputStrengthEvent { Tick = 1, Action = "move.right", Value = 153, Player = 2 } }
        };
        var parsedReplay = ReplayFile.FromJson(replay.ToJson());
        AssertEqual((byte)153, parsedReplay.StrengthInputs[0].Value, "strength key round-trips");
        AssertEqual(2, parsedReplay.StrengthInputs[0].Player, "strength player round-trips");
    }

    private static void RelativeTextAndEcho()
    {
        // Relative deltas and text compose per tick and clear at BeginTick.
        var state = new InputState();
        state.AddRelative(12, -3);
        state.AddRelative(4, 2);
        AssertEqual(16, state.RelativeDx, "deltas accumulate within the tick");
        AssertEqual(-1, state.RelativeDy, "deltas can cancel");
        state.AppendText("ni");
        state.AppendText("an");
        AssertEqual("nian", state.TextEntered, "text composes within the tick");
        state.BeginTick();
        AssertEqual(0, state.RelativeDx, "BeginTick clears the delta");
        AssertEqual("", state.TextEntered, "BeginTick clears the text");

        // Echo is a per-tick edge that only fires for held actions.
        state.Set(0, "ui.down", true);
        state.MarkEcho(0, "ui.down");
        Assert(state.Echoed("ui.down") && state.Echoed(0, "ui.down"), "echo edge while held");
        state.BeginTick();
        Assert(!state.Echoed("ui.down"), "echo edge clears each tick");
        state.MarkEcho(0, "ui.down");
        Assert(state.Echoed("ui.down"), "held action echoes again next tick");
        state.Set(0, "ui.down", false);
        state.BeginTick();
        state.MarkEcho(0, "ui.down");
        Assert(!state.Echoed("ui.down"), "no echo for a released action");

        // Script application carries all three channels (and echo events
        // leave the held state untouched).
        var script = new InputScript();
        script.RelativeEvents.Add(new InputRelativeEvent { Tick = 1, Dx = 5, Dy = -2 });
        script.TextEvents.Add(new InputTextEvent { Tick = 1, Text = "hi" });
        script.Events.Add(new InputEvent { Tick = 1, Action = "ui.down", Down = true });
        script.Events.Add(new InputEvent { Tick = 2, Action = "ui.down", Down = true, Echo = true });
        var input = new InputState();
        input.BeginTick();
        script.Apply(input, 1);
        AssertEqual(5, input.RelativeDx, "script applies relative deltas");
        AssertEqual("hi", input.TextEntered, "script applies text");
        input.BeginTick();
        script.Apply(input, 2);
        Assert(input.Echoed("ui.down"), "script applies echo edges");
        Assert(input.IsDown("ui.down"), "echo does not change held state");

        // The replay keys round-trip; a plain script keeps its bytes.
        var replay = new ReplayFile
        {
            Game = "g",
            Seed = 1,
            StartTick = 0,
            FinalTick = 2,
            FinalHash = "0000000000000000",
            Inputs = { new InputEvent { Tick = 2, Action = "ui.down", Down = true, Echo = true } },
            RelativeInputs = { new InputRelativeEvent { Tick = 1, Dx = 5, Dy = -2 } },
            TextInputs = { new InputTextEvent { Tick = 1, Text = "hi" } }
        };
        var parsed = ReplayFile.FromJson(replay.ToJson());
        Assert(parsed.Inputs[0].Echo, "echo key round-trips");
        AssertEqual(5, parsed.RelativeInputs[0].Dx, "relative key round-trips");
        AssertEqual("hi", parsed.TextInputs[0].Text, "text key round-trips");
        var plain = new ReplayFile
        {
            Game = "g",
            Seed = 1,
            StartTick = 0,
            FinalTick = 2,
            FinalHash = "0000000000000000",
            Inputs = { new InputEvent { Tick = 1, Action = "ui.down", Down = true } }
        };
        Assert(!plain.ToJson().Contains("\"echo\""), "non-echo events keep their bytes");
    }

    private static void RumbleCommands()
    {
        // Command queue: validated and transient like audio cues.
        var ctx = new TickContext(1, new InputState(), new EventTrace(), new SimRng(0));
        ctx.Rumble(1, 0.5f, 1f, 120);
        ctx.StopRumble();
        AssertEqual(2, ctx.Rumbles.Count, "commands queue in call order");
        AssertEqual(1, ctx.Rumbles[0].Player, "slot targeted");
        AssertNear(0.5f, ctx.Rumbles[0].Low, "low motor strength");
        Assert(ctx.Rumbles[1].Stop, "stop command");
        AssertEqual(-1, ctx.Rumbles[1].Player, "stop defaults to every pad");
        AssertThrows<ArgumentOutOfRangeException>(() => ctx.Rumble(1.5f, 0f, 10), "strength range guard");
        AssertThrows<ArgumentOutOfRangeException>(() => ctx.Rumble(0f, 0f, -1), "duration range guard");
        AssertThrows<ArgumentOutOfRangeException>(() => ctx.Rumble(InputState.MaxPlayers, 0f, 0f, 10), "slot range guard");

        // System -> tick context -> session drain -> host haptics port.
        static World NewWorld()
        {
            var catalog = new ComponentCatalog();
            catalog.Register(new PositionCodec());
            return new World(catalog);
        }
        var session = new HeadlessSession(NewWorld(), new Schedule().Add(new RumbleSystem()), null, startTick: 0, seed: 0);
        session.Step();
        var rumbles = session.DrainRumbles();
        AssertEqual(2, rumbles.Count, "one command set per tick");
        Assert(!rumbles[0].Stop && rumbles[1].Stop, "pulse and stop drain in order");
        AssertEqual(0, session.DrainRumbles().Count, "drain clears the queue");

        // Rumble never touches state: same world, same ticks, same hash.
        var quiet = new HeadlessSession(NewWorld(), new Schedule(), null, startTick: 0, seed: 0);
        quiet.Run(new RunOptions { UntilTick = 3 });
        var loud = new HeadlessSession(NewWorld(), new Schedule().Add(new RumbleSystem()), null, startTick: 0, seed: 0);
        loud.Run(new RunOptions { UntilTick = 3 });
        AssertEqual(
            SnapshotSerializer.HashHex(quiet.ExportSnapshot()),
            SnapshotSerializer.HashHex(loud.ExportSnapshot()),
            "rumble commands never touch state");

        // The host port records what it is told (headless haptics).
        var haptics = new NullHaptics();
        haptics.Rumble(1, 0.5f, 1f, 120);
        haptics.Stop(2);
        AssertEqual(2, haptics.Commands.Count, "haptics port records commands");
        Assert(haptics.Commands[0].Milliseconds == 120 && haptics.Commands[1].Stop, "pulse and stop recorded");
    }

    private static void GameCatalogAndGames()
    {
        // Registry: three built-in games, the demo stays the default. The six
        // sample games (including the two relocated out of src/Niantu.Games)
        // live under examples/games/ outside Niantu.slnx; their behavior is
        // locked by CI's examples/games/verify.ps1, not here.
        AssertEqual(3, GameCatalog.All.Count, "built-in games");
        AssertEqual("niantu.demo.slimes", GameCatalog.Default.Id, "default game");
        AssertEqual("niantu.games.breakout", GameCatalog.Find("niantu.games.breakout").Id, "breakout registered");
        AssertThrows<KeyNotFoundException>(() => GameCatalog.Find("no.such.game"));

        // Breakout: a no-input run is deterministic and plays by itself.
        var breakout = GameCatalog.Find("niantu.games.breakout");
        var breakoutWorld = breakout.CreateWorld();
        breakout.Populate(breakoutWorld);
        var breakoutSession = new HeadlessSession(
            breakoutWorld, breakout.CreateSchedule(), new InputScript(), startTick: 0, seed: 0);
        var breakoutResult = breakoutSession.Run(new RunOptions { UntilTick = 300 });
        AssertEqual("125ec3632a10b5ff", breakoutResult.FinalHash, "breakout determinism");
        var breakoutSummary = breakout.Summary(breakoutWorld);
        AssertEqual(10, (int)breakoutSummary["score"]!, "breakout score");
        AssertEqual(1, (int)breakoutSummary["lives"]!, "breakout lives");
        AssertEqual(22, (int)breakoutSummary["bricksLeft"]!, "breakout bricks left");

        // Sokoban: an idle run is deterministic.
        var sokoban = GameCatalog.Find("niantu.games.sokoban");
        var idleWorld = sokoban.CreateWorld();
        sokoban.Populate(idleWorld);
        var idleSession = new HeadlessSession(
            idleWorld, sokoban.CreateSchedule(), new InputScript(), startTick: 0, seed: 0);
        var idleResult = idleSession.Run(new RunOptions { UntilTick = 50 });
        AssertEqual("eb3bc975dc54fec8", idleResult.FinalHash, "sokoban idle determinism");

        // Sokoban: the scripted twelve-tap solve pushes both boxes on target.
        var taps = new[]
        {
            "move.left", "move.left", "move.up", "move.up", "move.down", "move.down",
            "move.right", "move.right", "move.right", "move.right", "move.up", "move.up"
        };
        var solve = new InputScript();
        for (var i = 0; i < taps.Length; i++)
        {
            solve.Events.Add(new InputEvent { Tick = i + 1, Action = taps[i], Down = true });
            solve.Events.Add(new InputEvent { Tick = i + 2, Action = taps[i], Down = false });
        }
        var solveWorld = sokoban.CreateWorld();
        sokoban.Populate(solveWorld);
        var solveSession = new HeadlessSession(
            solveWorld, sokoban.CreateSchedule(), solve, startTick: 0, seed: 0);
        var solveResult = solveSession.Run(new RunOptions { UntilTick = 20 });
        AssertEqual("eb7db06929694c96", solveResult.FinalHash, "sokoban solve determinism");
        var solveSummary = sokoban.Summary(solveWorld);
        AssertEqual(12, (int)solveSummary["moves"]!, "solve moves");
        AssertEqual(1, (int)solveSummary["solved"]!, "solve solved");
        AssertEqual(2, (int)solveSummary["boxesOnTargets"]!, "solve boxes on targets");

        // CLI wiring: --game dispatches, unknown games carry a stable code.
        var run = RunCli("run", "--game", "niantu.games.breakout", "--ticks", "30", "--seed", "0", "--json");
        AssertEqual(0, run.ExitCode, "breakout cli run exit code");
        var runJson = JsonDocument.Parse(run.StdOut).RootElement;
        AssertEqual("niantu.games.breakout", runJson.GetProperty("game").GetString(), "cli game id");
        Assert(runJson.TryGetProperty("bricksLeft", out _), "cli merges game summary fields");
        AssertEqual(false, runJson.TryGetProperty("playerHp", out _), "no demo fields for other games");

        var unknown = RunCli("run", "--game", "no.such.game", "--ticks", "30", "--json");
        AssertEqual(
            "unsupported_game",
            JsonDocument.Parse(unknown.StdOut).RootElement.GetProperty("error").GetProperty("code").GetString(),
            "unknown game error code");

        var describe = RunCli("describe", "--game", "niantu.games.sokoban", "--json");
        var describeJson = JsonDocument.Parse(describe.StdOut).RootElement;
        AssertEqual("niantu.games.sokoban", describeJson.GetProperty("game").GetString(), "describe follows --game");
        AssertEqual(3, describeJson.GetProperty("games").GetArrayLength(), "describe lists every game");

        // Eval tasks bind to a game and reject unknown ones at load time.
        var task = TaskSpec.FromJson(
            "{\"id\":\"t\",\"kind\":\"behavior\",\"game\":\"niantu.games.sokoban\"," +
            "\"checks\":[{\"type\":\"final-hash\",\"expect\":\"0123456789abcdef\"}]}", "<memory>");
        AssertEqual("niantu.games.sokoban", task.Game, "task game binding");
        AssertThrows<InvalidDataException>(() => TaskSpec.FromJson(
            "{\"id\":\"t\",\"game\":\"no.such.game\"," +
            "\"checks\":[{\"type\":\"final-hash\",\"expect\":\"0123456789abcdef\"}]}", "<memory>"));
    }

    private static void EvalBankDiagnose()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var tasksDir = Path.Combine(root, "tasks");

        // The shipped bank is healthy: stable, alive and duplicate-free.
        var tasks = TaskSpec.Load(tasksDir);
        var answers = TaskGrader.LoadAnswers(Path.Combine(tasksDir, "answers.sample.json"));
        var report = TaskGrader.Diagnose(tasks, answers, runs: 2);
        AssertEqual(true, (bool)report["ok"]!, "shipped bank is healthy");
        AssertEqual(36, (int)report["tasks"]!, "bank size");
        AssertEqual(0, ((List<object?>)report["flaky"]!).Count, "no flaky tasks");
        AssertEqual(0, ((List<object?>)report["liveness"]!).Count, "no dead checks");
        AssertEqual(0, ((List<object?>)report["duplicates"]!).Count, "no duplicate tasks");

        // A dead events check and a copy-pasted task are flagged.
        var dir = Path.Combine(Path.GetTempPath(), "niantu-diagnose-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"),
                "{\"id\":\"dead-check\",\"kind\":\"behavior\",\"game\":\"niantu.games.sokoban\",\"seed\":0," +
                "\"untilTick\":5,\"checks\":[{\"type\":\"events\",\"eventType\":\"nothing.happens\",\"expect\":0}]}");
            File.WriteAllText(Path.Combine(dir, "b.json"),
                "{\"id\":\"dup-a\",\"kind\":\"behavior\",\"game\":\"niantu.games.sokoban\",\"seed\":0," +
                "\"untilTick\":5,\"checks\":[{\"type\":\"query\",\"path\":\"moves\",\"expect\":0}]}");
            File.WriteAllText(Path.Combine(dir, "c.json"),
                "{\"id\":\"dup-b\",\"kind\":\"behavior\",\"game\":\"niantu.games.sokoban\",\"seed\":0," +
                "\"untilTick\":5,\"checks\":[{\"type\":\"query\",\"path\":\"moves\",\"expect\":0}]}");
            var flagged = TaskGrader.Diagnose(TaskSpec.Load(dir), null, runs: 1);
            AssertEqual(false, (bool)flagged["ok"]!, "findings make the bank unhealthy");
            AssertEqual(1, ((List<object?>)flagged["liveness"]!).Count, "dead check flagged");
            AssertEqual(1, ((List<object?>)flagged["duplicates"]!).Count, "duplicate pair flagged");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void ObservePanel()
    {
        var run = RunCli("run", "--game", "niantu.demo.slimes", "--seed", "42", "--ticks", "60", "--json");
        AssertEqual(0, run.ExitCode, "reference run succeeds");
        var observe = RunCli("observe", "--game", "niantu.demo.slimes", "--seed", "42",
            "--ticks", "60", "--every", "20", "--columns", "40", "--json");
        AssertEqual(0, observe.ExitCode, "observe runs");

        using var runDoc = JsonDocument.Parse(run.StdOut);
        using var observeDoc = JsonDocument.Parse(observe.StdOut);
        AssertEqual(
            runDoc.RootElement.GetProperty("finalHash").GetString(),
            observeDoc.RootElement.GetProperty("finalHash").GetString(),
            "observation through the protocol never changes the hash");

        var panels = observeDoc.RootElement.GetProperty("panels");
        AssertEqual(3, panels.GetArrayLength(), "one panel every 20 ticks");
        var first = panels[0];
        AssertEqual(20, first.GetProperty("tick").GetInt32(), "first panel at the interval");
        Assert(
            first.GetProperty("summary").GetString()!.Contains("tick=20"),
            "panel carries the one-line summary");
    }

    private static void LayerBoundaries()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");

        // Three-layer taxonomy (docs/layering.md): 1 engine core, 2 genre kits
        // (Niantu.Genres), 3 game-specific code which exists in the repository
        // as examples only. Dependency direction is 1 <- 2 <- 3.
        var layer1 = new[]
        {
            "Niantu.Abstractions", "Niantu.Core", "Niantu.Std2D", "Niantu.Assets",
            "Niantu.Content", "Niantu.Headless", "Niantu.Input", "Niantu.GameApi",
            "Niantu.CodeGen", "Niantu.Platform.SDL3", "Niantu.Play", "Niantu.Cli",
            "Niantu.Debug", "Niantu.Eval"
        };
        var stockHosts = new[] { "Niantu.Cli.App", "Niantu.Play.App", "Niantu.Debug.App" };
        var layer3 = new[] { "Niantu.Games", "Niantu.Demo" };
        var hosts = new[] { "Niantu.Platform.SDL3", "Niantu.Play", "Niantu.Cli", "Niantu.Debug", "Niantu.Eval" };

        string Csproj(string project) =>
            Path.Combine(root!, "src", project, project + ".csproj");
        string ExampleCsproj(string project) =>
            Path.Combine(root!, "examples", "games", project, project + ".csproj");

        // Layer 3 lives under examples/games and never ships as a package
        // (docs/layering.md: game-specific code exists in the repo as examples).
        // The six v3 sample games are also layer 3 here (solution-external,
        // explicit registration); CI's verify.ps1 locks their behavior.
        var samples = new[] { "Platformer", "Vn", "Arpg", "Party", "LifeSim", "Brawler" };
        foreach (var project in layer3.Concat(samples))
        {
            var csproj = ExampleCsproj(project);
            Assert(File.Exists(csproj), $"{project} lives under examples/games");
            Assert(
                File.ReadAllText(csproj).Contains("<IsPackable>false</IsPackable>", StringComparison.Ordinal),
                $"{project} is never packed");
        }

        // Layer 1 never references layer 2 or layer 3.
        foreach (var project in layer1)
        {
            var text = File.ReadAllText(Csproj(project));
            foreach (var forbidden in layer3.Append("Niantu.Genres"))
            {
                Assert(
                    !text.Contains(forbidden + ".csproj", StringComparison.OrdinalIgnoreCase),
                    $"{project} must not reference {forbidden}");
            }
        }

        // Layer 2 (genre kits) builds on layer 1 only: no games, no hosts.
        var genres = File.ReadAllText(Csproj("Niantu.Genres"));
        foreach (var forbidden in layer3.Concat(hosts))
        {
            Assert(
                !genres.Contains(forbidden + ".csproj", StringComparison.OrdinalIgnoreCase),
                $"Niantu.Genres must not reference {forbidden}");
        }

        // Layer 3 is referenced only by the stock *.App hosts and the tests --
        // an engine library that drags example games along is a boundary break.
        foreach (var project in layer3)
        {
            foreach (var csproj in Directory.GetFiles(root!, "*.csproj", SearchOption.AllDirectories))
            {
                if (csproj.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    csproj.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) ||
                    csproj.Contains(Path.DirectorySeparatorChar + "out" + Path.DirectorySeparatorChar) ||
                    csproj.Contains(Path.DirectorySeparatorChar + "artifacts" + Path.DirectorySeparatorChar))
                    continue;
                if (!File.ReadAllText(csproj).Contains(project + ".csproj", StringComparison.OrdinalIgnoreCase))
                    continue;
                var name = Path.GetFileNameWithoutExtension(csproj);
                Assert(
                    stockHosts.Contains(name) || name == "Niantu.Tests" || layer3.Contains(name),
                    $"{name} must not reference layer-3 {project}");
            }
        }

        // Architecture lock (design 3.1): simulation layers are platform-free
        // and never reference host layers -- observation, hosting and tooling
        // sit above the simulation, never inside it.
        var simulation = new[]
        {
            ("Niantu.Core", Csproj("Niantu.Core")),
            ("Niantu.Std2D", Csproj("Niantu.Std2D")),
            ("Niantu.Headless", Csproj("Niantu.Headless")),
            ("Niantu.Assets", Csproj("Niantu.Assets")),
            ("Niantu.Content", Csproj("Niantu.Content")),
            ("Niantu.Genres", Csproj("Niantu.Genres")),
            ("Niantu.Games", ExampleCsproj("Niantu.Games")),
            ("Niantu.Demo", ExampleCsproj("Niantu.Demo"))
        };
        foreach (var (project, csproj) in simulation)
        {
            var text = File.ReadAllText(csproj);
            foreach (var host in hosts)
            {
                Assert(
                    !text.Contains(host + ".csproj", StringComparison.OrdinalIgnoreCase),
                    $"{project} must not reference host layer {host}");
            }
        }

        // Content is a capability extension package (design §9-25): it keeps
        // the loosest possible coupling to the engine body -- zero engine
        // dependencies at all.
        var content = File.ReadAllText(Csproj("Niantu.Content"));
        foreach (var other in new[] { "Niantu.Abstractions", "Niantu.Core", "Niantu.Std2D", "Niantu.Headless", "Niantu.Games", "Niantu.Demo", "Niantu.Assets", "Niantu.Input" })
        {
            Assert(
                !content.Contains(other + ".csproj", StringComparison.OrdinalIgnoreCase),
                $"Niantu.Content must not reference {other} (zero engine dependencies)");
        }

        // Core is the base: nothing below it, nothing beside it except the
        // abstractions port.
        var core = File.ReadAllText(Csproj("Niantu.Core"));
        foreach (var other in new[] { "Niantu.Std2D", "Niantu.Headless", "Niantu.Games", "Niantu.Demo", "Niantu.Assets", "Niantu.Content", "Niantu.Genres" })
        {
            Assert(
                !core.Contains(other + ".csproj", StringComparison.OrdinalIgnoreCase),
                $"Niantu.Core must not reference {other}");
        }
    }

    private static void EventTimeline()
    {
        var eventsPath = Path.Combine(Path.GetTempPath(), "niantu-timeline-" + Guid.NewGuid().ToString("n") + ".json");
        try
        {
            var run = RunCli("run", "--game", "niantu.demo.slimes", "--seed", "42",
                "--ticks", "1200", "--stop-when", "player.Health.Hp<=0",
                "--events-out", eventsPath, "--json");
            AssertEqual(0, run.ExitCode, "run writes the event log");

            var timeline = RunCli("events", eventsPath, "--timeline", "--json");
            AssertEqual(0, timeline.ExitCode, "timeline renders");
            using var doc = JsonDocument.Parse(timeline.StdOut);
            var roots = doc.RootElement.GetProperty("timeline");
            Assert(roots.GetArrayLength() > 0, "timeline has chains");

            var nested = false;
            var deathChain = false;
            void Walk(JsonElement node, int depth)
            {
                if (node.GetProperty("type").GetString() == "died" && depth > 0) deathChain = true;
                foreach (var child in node.GetProperty("children").EnumerateArray())
                {
                    if (depth == 0) nested = true;
                    Walk(child, depth + 1);
                }
            }

            foreach (var root in roots.EnumerateArray())
                Walk(root, 0);
            Assert(nested, "causal links become nested chains");
            Assert(deathChain, "the death chain hangs under its cause");
        }
        finally
        {
            if (File.Exists(eventsPath)) File.Delete(eventsPath);
        }
    }

    private static void FrameEvidence()
    {
        var framesDir = Path.Combine(Path.GetTempPath(), "niantu-frames-" + Guid.NewGuid().ToString("n"));
        var sheet = Path.Combine(Path.GetTempPath(), "niantu-sheet-" + Guid.NewGuid().ToString("n") + ".png");
        try
        {
            var plain = RunCli("run", "--ticks", "30", "--seed", "42", "--json");
            var captured = RunCli("run", "--ticks", "30", "--seed", "42",
                "--frames-out", framesDir, "--frames-every", "10",
                "--sheet-out", sheet, "--sheet-columns", "2", "--json");
            AssertEqual(0, captured.ExitCode, "capture run succeeds");

            using var plainJson = JsonDocument.Parse(plain.StdOut);
            using var captureJson = JsonDocument.Parse(captured.StdOut);
            AssertEqual(
                plainJson.RootElement.GetProperty("finalHash").GetString(),
                captureJson.RootElement.GetProperty("finalHash").GetString(),
                "observation never changes the hash");
            AssertEqual(
                4,
                captureJson.RootElement.GetProperty("frameCount").GetInt32(),
                "tick 0/10/20/30 captured");

            var files = Directory.GetFiles(framesDir, "*.png");
            AssertEqual(4, files.Length, "one png per capture");
            var magic = File.ReadAllBytes(files[0]);
            Assert(
                magic[0] == 0x89 && magic[1] == 0x50 && magic[2] == 0x4e && magic[3] == 0x47,
                "frame is a png");
            Assert(File.ReadAllBytes(sheet)[0] == 0x89, "sprite sheet is a png");
        }
        finally
        {
            if (Directory.Exists(framesDir)) Directory.Delete(framesDir, recursive: true);
            if (File.Exists(sheet)) File.Delete(sheet);
        }
    }

    private static void GameScaffolding()
    {
        var outDir = Path.Combine(Path.GetTempPath(), "niantu-scaffold-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(outDir);
        try
        {
            // A registry in the generated shape: last entry without a comma.
            File.WriteAllText(Path.Combine(outDir, "Builtins.cs"),
                "namespace Niantu.Games;\n" +
                "public static class Builtins\n" +
                "{\n" +
                "    public static readonly IGame[] Games =\n" +
                "    {\n" +
                "        new DemoGameDescriptor(),\n" +
                "        new Breakout.BreakoutGame()\n" +
                "    };\n" +
                "}\n");

            var result = GameScaffold.Generate("niantu.games.asteroids", outDir);
            AssertEqual("inserted", result["registration"], "registry patched");
            Assert(File.Exists(Path.Combine(outDir, "Asteroids", "AsteroidsGame.cs")), "game file written");
            Assert(File.Exists(Path.Combine(outDir, "Asteroids", "Components.cs")), "components written");
            Assert(File.Exists(Path.Combine(outDir, "Asteroids", "Systems.cs")), "systems written");

            var catalog = File.ReadAllText(Path.Combine(outDir, "Builtins.cs"));
            Assert(catalog.Contains("new Breakout.BreakoutGame(),"), "previous entry gains a comma");
            Assert(catalog.Contains("new Asteroids.AsteroidsGame(),"), "new entry registered");

            // Idempotent: re-running never double-registers.
            var again = GameScaffold.Generate("niantu.games.asteroids", outDir, force: true);
            AssertEqual("already-registered", again["registration"], "no double registration");
            AssertEqual(
                1,
                System.Text.RegularExpressions.Regex.Matches(catalog, "AsteroidsGame").Count,
                "registry lists the game once");

            // Invalid ids fail loudly with the rule.
            var usage = AssertThrows<CliUsageException>(() => GameScaffold.Generate("Bad Id!", outDir));
            Assert(usage.Message.Contains("letters"), "id validation explains the rule");
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }

    private static void ExternalGameScaffolding()
    {
        var root = Path.Combine(Path.GetTempPath(), "niantu-scaffold-ext-" + Guid.NewGuid().ToString("n"));
        var engineDir = Path.Combine(root, "engine");
        var outDir = Path.Combine(root, "games");
        Directory.CreateDirectory(Path.Combine(engineDir, "src", "Niantu.GameApi"));
        File.WriteAllText(Path.Combine(engineDir, "Niantu.slnx"), "<Solution></Solution>");
        try
        {
            var result = GameScaffold.GenerateExternal("my.asteroids", outDir, engineDir);
            AssertEqual("external", result["mode"], "mode is external");
            AssertEqual("explicit", result["registration"], "explicit registration, no catalog surgery");

            var gameDir = Path.Combine(outDir, "Asteroids");
            Assert(File.Exists(Path.Combine(gameDir, "Asteroids.csproj")), "project file written");
            Assert(File.Exists(Path.Combine(gameDir, "Program.cs")), "entry point written");
            Assert(File.Exists(Path.Combine(gameDir, "Components.cs")), "components written");
            Assert(File.Exists(Path.Combine(gameDir, "Systems.cs")), "systems written");
            Assert(File.Exists(Path.Combine(gameDir, "AsteroidsGame.cs")), "game written");
            Assert(File.Exists(Path.Combine(gameDir, ".gitignore")), "gitignore written");
            Assert(!File.Exists(Path.Combine(outDir, "Builtins.cs")), "no Builtins.cs surgery");

            // The csproj restores the engine packages from the feed pinned in
            // nuget.config; the codec generator hangs off the analyzer slot
            // and no built-in games ship with the project. The pinned version
            // follows the engine assembly (same rule as GameScaffold).
            var engineVersion = typeof(GameScaffold).Assembly.GetName().Version!;
            var packageVersion = $"{engineVersion.Major}.{engineVersion.Minor}.{engineVersion.Build}";
            var csproj = File.ReadAllText(Path.Combine(gameDir, "Asteroids.csproj"));
            Assert(csproj.Contains($"<PackageReference Include=\"Niantu.GameApi\" Version=\"{packageVersion}\""), "contract layer packaged");
            Assert(csproj.Contains($"<PackageReference Include=\"Niantu.Cli\" Version=\"{packageVersion}\""), "CLI host packaged");
            Assert(csproj.Contains($"<PackageReference Include=\"Niantu.Debug\" Version=\"{packageVersion}\""), "debug host packaged");
            Assert(csproj.Contains($"<PackageReference Include=\"Niantu.Play\" Version=\"{packageVersion}\""), "play host packaged");
            Assert(csproj.Contains("OutputItemType=\"Analyzer\""), "CodeGen hangs as analyzer");
            Assert(!csproj.Contains("ProjectReference"), "packages, not project references");
            Assert(!csproj.Contains("Niantu.Games"), "built-in games not referenced");

            // nuget.config pins the feed (default: <engine>/artifacts/packages,
            // overridable with --feed).
            var nugetConfig = File.ReadAllText(Path.Combine(gameDir, "nuget.config"));
            Assert(nugetConfig.Contains("artifacts/packages"), "default feed pinned");
            // XML comments must stay parseable (an XML comment cannot contain
            // "--"; this bit us three times already).
            System.Xml.Linq.XDocument.Parse(csproj);
            System.Xml.Linq.XDocument.Parse(nugetConfig);
            AssertEqual(
                Path.Combine(engineDir, "artifacts", "packages"),
                result["feed"]?.ToString()?.Replace('/', Path.DirectorySeparatorChar),
                "feed resolves under the engine root");

            GameScaffold.GenerateExternal("my.custom", Path.Combine(root, "custom"), feed: "https://feed.example/v3/index.json");
            var custom = File.ReadAllText(Path.Combine(root, "custom", "Custom", "nuget.config"));
            Assert(custom.Contains("https://feed.example/v3/index.json"), "custom feed pinned");

            // The entry point is the slice-3 pattern: the game owns main().
            var program = File.ReadAllText(Path.Combine(gameDir, "Program.cs"));
            Assert(program.Contains("CliHost.Run(args, new AsteroidsGame())"), "explicit registration line");
            Assert(program.Contains("PlayHost.Run(args[1..], new AsteroidsGame())"), "play subcommand");
            Assert(program.Contains("DebugHost.Run(args[1..], new AsteroidsGame())"), "debug-server subcommand");

            // Game code is namespaced to the game itself, not Niantu.Games
            // (the contract namespace is imported, not squatted).
            var game = File.ReadAllText(Path.Combine(gameDir, "AsteroidsGame.cs"));
            Assert(game.Contains("namespace Asteroids;"), "game-owned namespace");
            Assert(game.Contains("using Niantu.Games;"), "contract namespace imported");
            Assert(!game.Contains("namespace Niantu.Games"), "not squatting Niantu.Games");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void ExternalScaffoldProjectRef()
    {
        // Engine development form (--project-ref): relative project
        // references into the engine tree instead of packages.
        var root = Path.Combine(Path.GetTempPath(), "niantu-scaffold-ref-" + Guid.NewGuid().ToString("n"));
        var engineDir = Path.Combine(root, "engine");
        var outDir = Path.Combine(root, "games");
        Directory.CreateDirectory(Path.Combine(engineDir, "src", "Niantu.GameApi"));
        File.WriteAllText(Path.Combine(engineDir, "Niantu.slnx"), "<Solution></Solution>");
        try
        {
            GameScaffold.GenerateExternal("my.asteroids", outDir, engineDir, projectRef: true);
            var gameDir = Path.Combine(outDir, "Asteroids");
            Assert(!File.Exists(Path.Combine(gameDir, "nuget.config")), "no feed config in project-ref mode");

            // The csproj points at the engine root with relative project
            // references; the codec generator hangs off the analyzer slot and
            // the built-in games assembly is not referenced at all.
            var csproj = File.ReadAllText(Path.Combine(gameDir, "Asteroids.csproj"));
            Assert(csproj.Contains("../../engine/src/Niantu.GameApi/Niantu.GameApi.csproj"), "contract layer referenced relatively");
            Assert(csproj.Contains("src/Niantu.Cli/Niantu.Cli.csproj"), "CLI host referenced");
            Assert(csproj.Contains("src/Niantu.Debug/Niantu.Debug.csproj"), "debug host referenced");
            Assert(csproj.Contains("src/Niantu.Play/Niantu.Play.csproj"), "play host referenced");
            Assert(csproj.Contains("OutputItemType=\"Analyzer\""), "CodeGen hangs as analyzer");
            Assert(!csproj.Contains("Niantu.Games.csproj"), "built-in games not referenced");
            System.Xml.Linq.XDocument.Parse(csproj);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void ExternalScaffoldEngineRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "niantu-scaffold-eng-" + Guid.NewGuid().ToString("n"));
        var outDir = Path.Combine(root, "games");
        var empty = Path.Combine(root, "empty");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(empty);
        try
        {
            // A directory without Niantu.slnx / src/Niantu.GameApi is rejected
            // with the rule spelled out.
            var usage = AssertThrows<CliUsageException>(
                () => GameScaffold.GenerateExternal("my.game", outDir, empty));
            Assert(usage.Message.Contains("engine root"), "engine root validation explains the rule");

            // Without --engine the probe walks up from the test binary to the
            // repo root (Niantu.slnx + src/Niantu.GameApi).
            var result = GameScaffold.GenerateExternal("my.game", outDir, null);
            var engine = (string)result["engine"]!;
            Assert(File.Exists(Path.Combine(engine, "Niantu.slnx")), "probe found the engine root");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void GradingFollowsGroundTruth()
    {
        // A wrong key must not fail a correct answer: grading recomputes the
        // ground truth and follows it; the key mismatch surfaces separately.
        var task = TaskSpec.FromJson(
            "{\"id\":\"t-key\",\"kind\":\"answer\",\"game\":\"niantu.demo.slimes\"," +
            "\"seed\":0,\"untilTick\":10," +
            "\"checks\":[{\"type\":\"query\",\"path\":\"score\",\"expect\":999}]}",
            "t-key.json");

        var right = new Dictionary<string, JsonElement?>
        {
            ["t-key"] = JsonDocument.Parse("0").RootElement.Clone()
        };
        var passed = TaskGrader.Grade(new[] { task }, right);
        var passedResult = (Dictionary<string, object?>)((List<object?>)passed["results"]!)[0]!;
        AssertEqual("passed", passedResult["status"], "correct answer passes despite the wrong key");
        AssertEqual(true, passedResult["keyMismatch"], "key mismatch is surfaced");

        var wrong = new Dictionary<string, JsonElement?>
        {
            ["t-key"] = JsonDocument.Parse("5").RootElement.Clone()
        };
        var failed = TaskGrader.Grade(new[] { task }, wrong);
        var failedResult = (Dictionary<string, object?>)((List<object?>)failed["results"]!)[0]!;
        AssertEqual("failed", failedResult["status"], "wrong answer fails against the ground truth");
    }

    private static void BlindBankAndWorkDir()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");
        var bank = Path.Combine(root, "tasks");
        var outDir = Path.Combine(Path.GetTempPath(), "niantu-blind-" + Guid.NewGuid().ToString("n"));
        var workDir = Path.Combine(Path.GetTempPath(), "niantu-work-" + Guid.NewGuid().ToString("n"));
        try
        {
            TaskSpec.EmitBlind(bank, outDir);

            // 1) The agent-facing bank hides every answer and is encoding-proof.
            var sample = File.ReadAllText(Path.Combine(outDir, "answer-death-tick.json"));
            Assert(!sample.Contains("\"expect\""), "blind bank strips expect values");
            Assert(sample.All(c => c < 128), "blind bank prompts are ASCII-escaped");
            Assert(!File.Exists(Path.Combine(outDir, "answers.sample.json")), "blind bank hides the sample key");
            Assert(File.Exists(Path.Combine(outDir, "scenarios", "ghost-bug.json")), "blind bank ships the work surface");

            // 3) Work-product surfaces ship as starting states, never as the
            //    bank's reference solution.
            var stub = File.ReadAllText(Path.Combine(outDir, "fixtures", "creative-script-sokoban.inputs.json"));
            Assert(!stub.Contains("move.left"), "answer surface ships as an empty stub");
            using (var shipped = JsonDocument.Parse(
                       File.ReadAllText(Path.Combine(outDir, "scenarios", "creative-ghost.json"))))
            {
                var ghost = shipped.RootElement
                    .GetProperty("snapshot")
                    .GetProperty("Entities")
                    .EnumerateArray()
                    .First(entity => entity
                        .GetProperty("Components")
                        .GetProperty("Name")
                        .GetProperty("Value")
                        .GetString() == "ghost");
                AssertEqual(
                    0,
                    ghost.GetProperty("Components").GetProperty("Size").GetProperty("W").GetInt32(),
                    "scenario surface ships the starting state, not the reference");
            }
            Assert(
                !File.Exists(Path.Combine(outDir, "scenarios", "creative-ghost.json.base")),
                "starting states ship under the scenario path only");

            // 2) The work root shadows scenario resolution: an edited copy
            //    grades green against the authoritative checks.
            Directory.CreateDirectory(Path.Combine(workDir, "scenarios"));
            var scenario = File.ReadAllText(Path.Combine(bank, "scenarios", "ghost-bug.json"));
            var fixedScenario = System.Text.RegularExpressions.Regex.Replace(
                scenario, "\"W\"\\s*:\\s*0", "\"W\": 8");
            Assert(fixedScenario != scenario, "the scenario really changes");
            File.WriteAllText(Path.Combine(workDir, "scenarios", "ghost-bug.json"), fixedScenario);

            TaskSpec.WorkRoot = workDir;
            try
            {
                var ghost = TaskSpec.Load(bank).First(task => task.Id == "behavior-fix-ghost");
                var report = TaskGrader.Grade(new[] { ghost });
                AssertEqual(1, (int)report["passed"]!, "work-dir fix grades green");
            }
            finally
            {
                TaskSpec.WorkRoot = null;
            }
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
        }
    }

    private static void StartGameBinding()
    {
        var protocol = new DebugProtocol();

        // gameId on the default session binds the game (was silently ignored:
        // the protocol pre-created a demo session and ran the wrong game).
        var first = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"debug/start\",\"params\":{\"gameId\":\"niantu.games.breakout\",\"seed\":0}}")!);
        AssertEqual(
            "niantu.games.breakout",
            first.RootElement.GetProperty("result").GetProperty("game").GetString(),
            "start binds gameId on the default session");
        var summary = first.RootElement.GetProperty("result").GetProperty("summary").GetString()!;
        Assert(
            summary.Contains("tick=0") && summary.Contains("hash=") && summary.Contains("score="),
            "state results carry a one-line summary");

        // Restarting the same session with another game rebinds it.
        var second = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"debug/start\",\"params\":{\"gameId\":\"niantu.demo.slimes\",\"seed\":7}}")!);
        AssertEqual(
            "niantu.demo.slimes",
            second.RootElement.GetProperty("result").GetProperty("game").GetString(),
            "start rebinds a different game on the same session");
        AssertEqual(
            7UL,
            second.RootElement.GetProperty("result").GetProperty("seed").GetUInt64(),
            "restart carries the new seed");

        // Named sessions bind on creation as well.
        var named = ParseResponse(protocol.HandleLine(
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"debug/start\",\"params\":{\"sessionId\":\"g1\",\"gameId\":\"niantu.games.sokoban\",\"seed\":0}}")!);
        AssertEqual(
            "niantu.games.sokoban",
            named.RootElement.GetProperty("result").GetProperty("game").GetString(),
            "named session binds gameId");
    }

    private static void FrameDiffAndReplayBatch()
    {
        var game = GameCatalog.Default;
        var world = game.CreateWorld();
        game.Populate(world);
        var headless = new HeadlessSession(world, game.CreateSchedule(), new InputScript(), startTick: 0, seed: 42);
        headless.Run(new RunOptions { UntilTick = 2 });
        var early = headless.ExportSnapshot();
        headless.Run(new RunOptions { UntilTick = 4 });
        var late = headless.ExportSnapshot();
        var lateHash = SnapshotSerializer.HashHex(late);

        var session = new DebugSession(game);
        session.Start(42);

        // Same snapshot twice: no differences at all.
        var clean = session.FrameDiff(early, early);
        AssertEqual(0, (int)clean["changedPixels"]!, "identical frames diff empty");
        AssertEqual(clean["frameHashA"], clean["frameHashB"], "identical frame hashes");
        Assert(clean["bounds"] is null, "no bounds without differences");
        AssertEqual(0, ((List<object?>)clean["samples"]!).Count, "no samples without differences");

        // Two ticks apart: the moving entities show up as changed pixels.
        var moved = session.FrameDiff(early, late);
        Assert((int)moved["changedPixels"]! > 0, "changed pixels reported");
        Assert(moved["bounds"] is not null, "changed bounds reported");
        Assert(((List<object?>)moved["samples"]!).Count > 0, "sample differences reported");
        AssertEqual((object?)game.Id, moved["game"], "frame diff names the game");

        // Either side defaults to the current state.
        AssertEqual(0, (int)session.FrameDiff(null, null)["changedPixels"]!, "current state against itself");

        // Replay batch: one good file and one with a wrong expected hash.
        var good = ReplayFile.FromJson(new ReplayFile
        {
            Game = game.Id,
            Seed = 42,
            StartTick = 0,
            FinalTick = 4,
            FinalHash = lateHash
        }.ToJson());
        var bad = ReplayFile.FromJson(new ReplayFile
        {
            Game = game.Id,
            Seed = 42,
            StartTick = 0,
            FinalTick = 4,
            FinalHash = "0000000000000000"
        }.ToJson());

        var batch = DebugSession.VerifyReplayBatch(new List<KeyValuePair<string, ReplayFile>>
        {
            new("good.json", good),
            new("bad.json", bad)
        });
        AssertEqual(false, (bool)batch["ok"]!, "batch reports failure");
        AssertEqual(2, (int)batch["total"]!, "batch total");
        AssertEqual(1, (int)batch["passed"]!, "one replay passes");
        AssertEqual(1, (int)batch["failed"]!, "one replay fails");
        var results = (List<object?>)batch["results"]!;
        AssertEqual("good.json", ((Dictionary<string, object?>)results[0]!)["file"], "results keep input order");
    }

    private static void MathContract()
    {
        var root = FindRepoRoot();
        if (root is null) throw new TestSkippedException("repository root not found");

        // Contract: simulation math must stay cross-platform deterministic.
        // Integer ops and + - * /, Sqrt (IEEE-754 exact rounding), Min/Max/
        // Clamp/Floor/Abs are portable; platform transcendentals (Sin/Cos/
        // Atan2/Pow/Log...) come from the OS libm and differ per platform, so
        // they are forbidden in simulation code (host code may use them).
        // A line may opt out with a "// math-contract: allow" marker comment.
        var forbidden = new System.Text.RegularExpressions.Regex(
            @"Math(F)?\.(Sin|Cos|Tan|Asin|Acos|Atan2?|Pow|Exp|Log2?|Log10|Sinh|Cosh|Tanh|Asinh|Acosh|Atanh)\b",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var simDirectories = new[]
            { "Niantu.Core", "Niantu.Std2D", "Niantu.Headless", "Niantu.Input", "Niantu.Genres" };
        var simRoots = simDirectories.Select(directory => Path.Combine(root, "src", directory))
            .Append(Path.Combine(root, "examples", "games", "Niantu.Demo"))
            .Append(Path.Combine(root, "examples", "games", "Niantu.Games"));
        foreach (var full in simRoots)
        {
            if (!Directory.Exists(full)) continue;
            foreach (var file in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) ||
                    file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                    continue;
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//") || trimmed.StartsWith("*")) continue;
                    if (lines[i].Contains("math-contract: allow")) continue;
                    if (forbidden.IsMatch(lines[i]))
                        throw new InvalidOperationException(
                            $"transcendental math in simulation code: {file}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        // Hash corpus: frozen hashes that must match on every CI platform (the
        // tests execute there too). A divergence means some simulation math
        // stopped being portable.
        var demo = GameCatalog.Default;
        var script = new InputScript();
        var taps = new (int Tick, string Action, bool Down)[]
        {
            (1, "move.right", true), (10, "move.right", false), (10, "move.up", true),
            (30, "move.up", false), (30, "move.left", true), (60, "move.left", false)
        };
        foreach (var (tick, action, down) in taps)
            script.Events.Add(new InputEvent { Tick = tick, Action = action, Down = down });
        var demoWorld = demo.CreateWorld();
        demo.Populate(demoWorld);
        var demoSession = new HeadlessSession(demoWorld, demo.CreateSchedule(), script, startTick: 0, seed: 2026);
        var demoResult = demoSession.Run(new RunOptions { UntilTick = 777 });
        AssertEqual("c3153242b94cb775", demoResult.FinalHash, "demo 777t seed 2026 corpus hash");

        // The gameover freeze: exactly one gameover event, lives stop at 0.
        var breakout = GameCatalog.Find("niantu.games.breakout");
        var breakoutWorld = breakout.CreateWorld();
        breakout.Populate(breakoutWorld);
        var breakoutSession = new HeadlessSession(
            breakoutWorld, breakout.CreateSchedule(), new InputScript(), startTick: 0, seed: 0);
        var breakoutResult = breakoutSession.Run(new RunOptions { UntilTick = 1000 });
        AssertEqual("a05cd6fe13931431", breakoutResult.FinalHash, "breakout 1000t corpus hash");
        AssertEqual(0, (int)breakout.Summary(breakoutWorld)["lives"]!, "game over freezes lives at zero");
        AssertEqual(
            1,
            breakoutSession.Events.Events.Count(simEvent => simEvent.Type == "gameover"),
            "gameover fires exactly once");
    }

    private static void AtlasText()
    {
        // A synthetic atlas: four 2x2 glyphs in a row of an 8x2 texture.
        // The renderer treats glyph texels as alpha coverage; colour comes
        // from the text command (the tinted-text rule).
        var atlas = FontAtlas.FromJson(
            "{\"texture\":\"atlas\",\"lineHeight\":8,\"baseline\":6,\"glyphs\":[" +
            $"{{\"cp\":{(int)'A'},\"x\":0,\"y\":0,\"w\":2,\"h\":2,\"advance\":4}}," +
            $"{{\"cp\":{(int)'B'},\"x\":2,\"y\":0,\"w\":2,\"h\":2,\"advance\":4}}," +
            $"{{\"cp\":{(int)'中'},\"x\":4,\"y\":0,\"w\":2,\"h\":2,\"advance\":8}}," +
            $"{{\"cp\":{(int)'。'},\"x\":6,\"y\":0,\"w\":2,\"h\":2,\"advance\":8}}]}}");
        AssertEqual("atlas", atlas.Texture, "atlas texture name");
        AssertEqual(4, atlas.Find('A')!.Value.Advance, "glyph advance");
        Assert(atlas.Find('Z') is null, "missing codepoint has no glyph");
        AssertEqual(4, atlas.DefaultAdvance, "default advance for missing glyphs");

        // Integer metrics make layout exact: measure, wrap, align, kinsoku.
        AssertEqual("8,8", Measure(atlas, "AB"), "measure one line");
        AssertEqual("4,16", Measure(atlas, "A\nB"), "explicit newline");
        AssertEqual("16,8", Measure(atlas, "中中", 16f), "two wide glyphs fit exactly");

        var placed = new List<GlyphQuad>();
        TextLayout.Place("AB", atlas, 1, 0f, 0, 0f, 10f, 20f, placed);
        AssertEqual(2, placed.Count, "two glyphs placed");
        AssertNear(10f, placed[0].Dest.X, "first glyph x");
        AssertNear(14f, placed[1].Dest.X, "advance 4 pen");
        AssertNear(20f, placed[0].Dest.Y, "glyph y");

        placed.Clear();
        TextLayout.Place("AB", atlas, 1, 16f, 2, 0f, 0f, 0f, placed);
        AssertNear(8f, placed[0].Dest.X, "right-aligned line offset");

        // CJK wrap at width 16: "中中中" breaks between glyphs -> "中" / "中中".
        placed.Clear();
        TextLayout.Place("中中中", atlas, 1, 16f, 0, 0f, 0f, 0f, placed);
        AssertEqual(3, placed.Count, "three glyphs");
        AssertNear(0f, placed[1].Dest.X, "wrap: second line starts at the left");
        AssertNear(8f, placed[2].Dest.X, "wrap: third glyph beside the second");

        // Kinsoku: "。" may not start a line, so "中。中" wraps as "中。" / "中".
        placed.Clear();
        TextLayout.Place("中。中", atlas, 1, 16f, 0, 0f, 0f, 0f, placed);
        AssertNear(8f, placed[1].Dest.X, "kinsoku keeps the punctuation on the line");
        AssertNear(0f, placed[2].Dest.X, "the next glyph starts the new line");

        // Missing codepoints lay out as tofu boxes (empty source, default advance).
        placed.Clear();
        TextLayout.Place("Z", atlas, 1, 0f, 0, 0f, 0f, 0f, placed);
        AssertEqual(1, placed.Count, "one tofu glyph");
        AssertNear(0f, placed[0].Source.Width, "tofu has an empty source");
        AssertNear(3f, placed[0].Dest.Width, "tofu box width = default advance - 1");

        placed.Clear();
        TextLayout.Place("A", atlas, 2, 0f, 0, 0f, 0f, 0f, placed);
        AssertNear(4f, placed[0].Dest.Width, "scale multiplies glyph boxes");

        // Extraction: atlas labels carry pre-laid-out glyphs and a texture
        // name; unknown fonts are diagnosed instead of crashing.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new TextFontCodec());
        var world = new World(catalog);
        var label = world.Create();
        world.Set(label, new Name { Value = "label" });
        world.Set(label, new Position { X = 1f, Y = 1f });
        world.Set(label, new Text { Value = "AB", Color = 0xFF0000FFu, Alpha = 1f, Scale = 1 });
        world.Set(label, new TextFont { Font = "atlas", WrapWidth = 0f, Align = 0, LineSpacing = 0f });
        var missing = world.Create();
        world.Set(missing, new Name { Value = "missing" });
        world.Set(missing, new Position { X = 1f, Y = 1f });
        world.Set(missing, new Text { Value = "A", Color = 0xFFFFFFFFu, Alpha = 1f, Scale = 1 });
        world.Set(missing, new TextFont { Font = "nope", WrapWidth = 0f, Align = 0, LineSpacing = 0f });

        var fonts = new FontStore();
        fonts.Register("atlas", atlas);
        var frame = FrameExtractor.Extract(world, 8, 4, default, fonts: fonts);
        AssertEqual(1, frame.Texts.Count, "atlas label extracted");
        AssertEqual(2, frame.Texts[0].Glyphs!.Count, "two laid-out glyphs");
        AssertEqual("atlas", frame.Texts[0].Texture, "glyph texture name");
        AssertEqual("MissingFont",
            frame.NotDrawn.Single(entry => entry.EntityName == "missing").Code,
            "unknown font is diagnosed");

        // Tinted alpha-mask rendering: texel alpha is coverage, the fill
        // colour comes from the text; zero-alpha texels draw nothing.
        // The B glyph box (x 2..4) is the zero-coverage one.
        var texels = new uint[16];
        for (var i = 0; i < texels.Length; i++)
            texels[i] = i % 8 >= 2 && i % 8 < 4 ? 0x12345600u : 0x123456FFu;
        var textures = new TextureStore();
        textures.Register(new TextureData("atlas", 8, 2, texels));
        var renderer = new SoftwareRenderer(8, 4, textures, 0x000000FFu);
        renderer.Submit(frame);
        AssertEqual("FF0000FF", renderer.Pixels[1 * 8 + 1].ToString("X8"), "glyph fills with the text colour");
        AssertEqual("000000FF", renderer.Pixels[1 * 8 + 5].ToString("X8"), "zero-alpha glyph draws nothing");

        // TextFont is snapshot state: the presentation config round-trips.
        var resumed = new World(catalog);
        resumed.ImportState(world.ExportState(tick: 0, rngState: 0));
        var restored = resumed.Get<TextFont>(resumed.FindByName("label"));
        AssertEqual("atlas", restored.Font, "font name survives snapshots");
        AssertEqual(0, (int)restored.Align, "alignment survives snapshots");

        static string Measure(FontAtlas font, string text, float wrapWidth = 0f)
        {
            var (width, height) = TextLayout.Measure(text, font, 1, wrapWidth, 0f);
            return $"{width},{height}";
        }
    }

    private static void ChineseTextSample()
    {
        // Host asset mount: `fonts/` carries the shipped sample atlas
        // (metrics + pixels), loaded exactly the way the CLI/Play/debug hosts
        // load it.
        var textures = new TextureStore();
        var fonts = new FontStore();
        var loaded = FontLoader.LoadDir("fonts", fonts, textures);
        Assert(loaded.Contains("cjk-sample"), "sample atlas registers under its file name");
        Assert(textures.Contains("cjk-sample"), "atlas pixels register under the JSON texture name");

        // The demo scenario's every character must have a glyph: the charset
        // file and the scenario only drift apart when someone forgets one.
        using var scenarioJson = JsonDocument.Parse(File.ReadAllText("examples/cjk.scenario.json"));
        var atlas = fonts.TryGet("cjk-sample")!;
        foreach (var entity in scenarioJson.RootElement.GetProperty("snapshot").GetProperty("Entities").EnumerateArray())
        {
            if (!entity.GetProperty("Components").TryGetProperty("Text", out var text)) continue;
            foreach (var ch in text.GetProperty("Value").GetString()!)
            {
                if (ch == '\n') continue;
                Assert(atlas.Find(ch) is not null, $"sample atlas covers U+{(int)ch:X4} ('{ch}')");
            }
        }

        // The demo renders end to end: scenario restore (custom text
        // components round-trip through the codecs) -> layout -> tinted
        // alpha-mask glyphs. The frame hash freezes the whole chain; re-freeze
        // it only when the atlas or the demo text deliberately changes.
        var scenario = Scenario.Load("examples/cjk.scenario.json");
        var world = DemoGame.CreateWorld();
        world.ImportState(scenario.Snapshot);
        var frame = DemoGame.ExtractFrame(world, textures, fonts);
        AssertEqual(4, frame.Texts.Count, "four labels extracted");
        AssertEqual(126, frame.Texts.Sum(text => text.Glyphs?.Count ?? 0), "laid-out glyph count");

        var renderer = new SoftwareRenderer(frame.Width, frame.Height, textures);
        renderer.Submit(frame);
        AssertEqual("2295950f224f599b", renderer.ComputeFrameHash(), "cjk demo frame hash");
    }

    private static void NineSliceGrid()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextureRefCodec());
        catalog.Register(new NineSliceCodec());
        catalog.Register(new RotationCodec());
        var world = new World(catalog);

        var textures = new TextureStore();
        textures.Register(new TextureData("skin", 32, 32, new uint[32 * 32]));

        Entity Spawn(string name, float x, float y, float w, float h, NineSlice? nine = null, bool textured = false, float turn = 0f)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = y });
            world.Set(entity, new Size { W = w, H = h });
            world.Set(entity, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = true, Alpha = 1f });
            if (textured)
                world.Set(entity, new TextureRef { Name = "skin", SourceX = 0f, SourceY = 0f, SourceW = 32f, SourceH = 32f });
            if (nine is not null) world.Set(entity, nine.Value);
            if (turn != 0f) world.Set(entity, new Rotation { Degrees = turn });
            return entity;
        }

        // Slices from one entity share the full sort key, so the sort may
        // permute them: locate by position, never by emission index.
        DrawCommand Slice(List<DrawCommand> all, float x, float y) =>
            all.First(c => Math.Abs(c.Bounds.X - x) < 0.01f && Math.Abs(c.Bounds.Y - y) < 0.01f);

        // 32x32 source with 8px borders over a 100x50 dest: corners keep 8x8,
        // edges and the middle stretch.
        Spawn("panel", 10f, 20f, 100f, 50f, new NineSlice { Left = 8f, Top = 8f, Right = 8f, Bottom = 8f }, textured: true);
        var frame = FrameExtractor.Extract(world, 200, 120, default, textures: textures);
        var slices = frame.Commands.Where(c => c.EntityName == "panel").ToList();
        AssertEqual(9, slices.Count, "nine-patch expands to nine slices");

        var tl = Slice(slices, 10f, 20f);
        AssertNear(8f, tl.Bounds.Width, "tl width stays the border");
        AssertNear(8f, tl.Bounds.Height, "tl height stays the border");
        AssertNear(0f, tl.Source.X, "tl source x");
        AssertNear(0f, tl.Source.Y, "tl source y");
        AssertNear(8f, tl.Source.Width, "tl source w");

        var middle = Slice(slices, 18f, 28f);
        AssertNear(84f, middle.Bounds.Width, "middle stretches to dest minus borders");
        AssertNear(34f, middle.Bounds.Height, "middle height stretches");
        AssertNear(8f, middle.Source.X, "middle source x");
        AssertNear(16f, middle.Source.Width, "middle source is the source minus borders");

        var br = Slice(slices, 102f, 62f);
        AssertNear(8f, br.Bounds.Width, "br width");
        AssertNear(24f, br.Source.X, "br source x");
        AssertNear(24f, br.Source.Y, "br source y");
        AssertEqual("skin", br.Texture, "slices carry the texture");

        // Insets clamp proportionally in source space (20+20 > 32 -> 16/16),
        // then dest insets shrink to fit a tiny entity (12 < 32 -> 6/6): the
        // middle collapses and four corners remain.
        Spawn("tiny", 0f, 0f, 12f, 12f, new NineSlice { Left = 20f, Top = 20f, Right = 20f, Bottom = 20f }, textured: true);
        var tinyFrame = FrameExtractor.Extract(world, 200, 120, default, textures: textures);
        var tiny = tinyFrame.Commands.Where(c => c.EntityName == "tiny").ToList();
        AssertEqual(4, tiny.Count, "degenerate middle collapses the grid to four corners");
        AssertNear(6f, Slice(tiny, 0f, 0f).Bounds.Width, "dest insets shrink to fit");
        AssertNear(16f, Slice(tiny, 0f, 0f).Source.Width, "source insets clamp to half the source");

        // Rotation/Flip cannot be reproduced per slice: the entity is skipped
        // with a stable reason instead of drawing something wrong.
        Spawn("turned", 0f, 0f, 40f, 40f, new NineSlice { Left = 4f, Top = 4f, Right = 4f, Bottom = 4f }, textured: true, turn: 45f);
        var turnedFrame = FrameExtractor.Extract(world, 200, 120, default, textures: textures);
        AssertEqual(0, turnedFrame.Commands.Count(c => c.EntityName == "turned"), "oriented nine-slice draws nothing");
        AssertEqual(
            "NineSliceOrientation",
            turnedFrame.NotDrawn.First(n => n.EntityName == "turned").Code,
            "oriented nine-slice reports a stable reason");

        // Flat fallback: no Texture means every slice keeps the empty source
        // and the renderer draws plain colour quads.
        Spawn("flat", 40f, 20f, 60f, 30f, new NineSlice { Left = 8f, Top = 8f, Right = 8f, Bottom = 8f });
        var flatFrame = FrameExtractor.Extract(world, 200, 120, default, textures: textures);
        var flat = flatFrame.Commands.Where(c => c.EntityName == "flat").ToList();
        AssertEqual(9, flat.Count, "flat nine-patch still expands to nine slices");
        Assert(flat.All(c => !c.Textured), "flat slices stay untextured");
    }

    private static void UiLayoutStacks()
    {
        // Row: items run left to right from padding, spacing between; align
        // positions them on the cross (vertical) axis inside the padded area.
        var area = new RectF(10f, 20f, 200f, 100f);
        var sizes = new List<Size>
        {
            new() { W = 30f, H = 20f },
            new() { W = 50f, H = 40f },
            new() { W = 20f, H = 10f },
        };

        var top = UiLayout.Row(area, 5f, 10f, sizes);
        AssertEqual(3, top.Count, "row returns one rect per item");
        AssertNear(20f, top[0].X, "row item 0 x");
        AssertNear(30f, top[0].Y, "row item 0 y at padding");
        AssertNear(55f, top[1].X, "row item 1 x after spacing");
        AssertNear(110f, top[2].X, "row item 2 x");

        var centred = UiLayout.Row(area, 5f, 10f, sizes, align: 1);
        AssertNear(60f, centred[0].Y, "row centres on the cross axis");
        AssertNear(90f, UiLayout.Row(area, 5f, 10f, sizes, align: 2)[0].Y, "row aligns to the end");

        // Column: same rules on the other axis; align works horizontally.
        var tall = new RectF(0f, 0f, 100f, 200f);
        var two = new List<Size> { new() { W = 10f, H = 20f }, new() { W = 30f, H = 10f } };
        var column = UiLayout.Column(tall, 4f, 2f, two, align: 2);
        AssertNear(88f, column[0].X, "column aligns to the end");
        AssertNear(2f, column[0].Y, "column item 0 y at padding");
        AssertNear(26f, column[1].Y, "column item 1 y after spacing");

        // Grid: uniform cells of the largest item, row-major placement.
        var grid = UiLayout.Grid(new RectF(5f, 5f, 100f, 100f), 3, 2f, 4f,
            new List<Size> { new() { W = 10f, H = 8f }, new() { W = 12f, H = 8f }, new() { W = 10f, H = 10f }, new() { W = 10f, H = 8f } });
        AssertNear(19f, grid[1].X, "grid cell column step");
        AssertNear(5f, grid[2].Y, "grid row 0");
        AssertNear(19f, grid[3].Y, "grid wraps to row 1");

        // Anchor places a rect inside an area by per-axis alignment.
        var anchored = UiLayout.Anchor(new RectF(0f, 0f, 100f, 50f), new RectF(0f, 0f, 20f, 10f), 1, 2);
        AssertNear(40f, anchored.X, "anchor centres horizontally");
        AssertNear(40f, anchored.Y, "anchor aligns to the bottom");

        // Apply writes the result into entity Position/Size.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        var world = new World(catalog);
        var first = world.Create();
        var second = world.Create();
        UiLayout.Apply(world, new List<Entity> { first, second }, top.GetRange(0, 2));
        AssertNear(20f, world.Get<Position>(first).X, "apply writes Position.X");
        AssertNear(50f, world.Get<Size>(second).W, "apply writes Size.W");
    }

    private static void UiInteractionPicks()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new UiElementCodec());
        catalog.Register(new UiFocusCodec());
        var world = new World(catalog);

        Entity Spawn(string name, float x, float y, byte interactive = 1, byte disabled = 0, bool sprite = true, int order = 0)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = y });
            world.Set(entity, new Size { W = 40f, H = 40f });
            if (sprite)
                world.Set(entity, new Sprite { Color = 0xFFFFFFFF, Layer = 0, Visible = true, Alpha = 1f });
            world.Set(entity, new UiElement { Interactive = interactive, Disabled = disabled, FocusOrder = order });
            return entity;
        }

        // Two overlapping elements: the later one (higher id) is on top. The
        // disabled one and the plain entity take no part in picking.
        var under = Spawn("under", 10f, 10f);
        var over = Spawn("over", 20f, 20f);
        Spawn("disabled", 20f, 20f, disabled: 1);
        var zone = Spawn("zone", 60f, 0f, sprite: false);
        var plain = world.Create();
        world.Set(plain, new Name { Value = "plain" });
        world.Set(plain, new Position { X = 10f, Y = 10f });
        world.Set(plain, new Size { W = 40f, H = 40f });

        AssertEqual(over, UiInteraction.Pick(world, 30f, 30f, default), "picking returns the topmost element");
        var hits = UiInteraction.PickAll(world, 30f, 30f, default);
        AssertEqual(2, hits.Count, "overlaps collect every hit");
        AssertEqual(over, hits[0], "topmost first");
        AssertEqual(under, hits[1], "underneath second");
        AssertEqual(under, UiInteraction.Pick(world, 12f, 12f, default), "picks the only hit");
        AssertEqual(zone, UiInteraction.Pick(world, 65f, 5f, default), "invisible click zones still pick");
        Assert(UiInteraction.Pick(world, 200f, 200f, default).IsNone, "a miss returns Entity.None");

        // Picking works in screen space against the camera like extraction.
        AssertEqual(zone, UiInteraction.Pick(world, 15f, 5f, new Camera { X = 50f, Y = 0f }), "camera shifts pick rects");

        // Focus: exactly one marker, disabled targets refuse.
        Assert(UiInteraction.SetFocus(world, over), "focus moves to an eligible element");
        AssertEqual(over, UiInteraction.Focused(world), "focused reports the marker");
        Assert(!UiInteraction.SetFocus(world, world.FindByName("disabled")), "disabled elements cannot take focus");
        AssertEqual(over, UiInteraction.Focused(world), "refused focus leaves the old marker");
        AssertEqual(1, world.Query<UiFocus>().Count(), "focus marker is unique");

        // Spatial navigation on a cross layout: nearest centre in the
        // direction wins, a diagonal loses to the straight neighbour.
        var navWorld = new World(catalog);
        Entity Nav(string name, float x, float y, int order = 0, byte disabled = 0)
        {
            var entity = navWorld.Create();
            navWorld.Set(entity, new Name { Value = name });
            navWorld.Set(entity, new Position { X = x, Y = y });
            navWorld.Set(entity, new Size { W = 20f, H = 20f });
            navWorld.Set(entity, new UiElement { Interactive = 1, Disabled = disabled, FocusOrder = order });
            return entity;
        }

        var centre = Nav("centre", 100f, 100f);
        var right = Nav("right", 140f, 100f);
        Nav("right-disabled", 125f, 100f, disabled: 1);
        Nav("up-right", 140f, 60f);
        Nav("left", 60f, 100f);
        var up = Nav("up", 100f, 60f);
        Nav("down", 100f, 140f);
        var readingFirst = Nav("reading-first", 0f, 0f);

        Assert(UiInteraction.Focused(navWorld).IsNone, "no marker means no focus");
        AssertEqual(readingFirst, UiInteraction.Move(navWorld, UiInteraction.Up),
            "without focus the reading-order first element takes it");
        navWorld.Destroy(readingFirst); // keeps it out of the directional queries below

        Assert(UiInteraction.SetFocus(navWorld, centre), "focus the cross centre");
        AssertEqual(right, UiInteraction.Move(navWorld, UiInteraction.Right), "right moves to the straight neighbour");
        AssertEqual(centre, UiInteraction.Move(navWorld, UiInteraction.Left), "left moves back");
        AssertEqual(up, UiInteraction.Move(navWorld, UiInteraction.Up), "up moves up");
        AssertEqual(centre, UiInteraction.Move(navWorld, UiInteraction.Down), "down moves back");
        AssertEqual(up, UiInteraction.Move(navWorld, UiInteraction.Up), "up moves up again");
        AssertEqual(up, UiInteraction.Move(navWorld, UiInteraction.Up), "no candidate keeps the focus");

        // Tab cycling over FocusOrder (smaller first, wrapping); a disabled
        // order takes no part.
        var orderWorld = new World(catalog);
        Entity Ordered(string name, int order, byte disabled = 0)
        {
            var entity = orderWorld.Create();
            orderWorld.Set(entity, new Name { Value = name });
            orderWorld.Set(entity, new Position { X = 0f, Y = 0f });
            orderWorld.Set(entity, new Size { W = 8f, H = 8f });
            orderWorld.Set(entity, new UiElement { Interactive = 1, Disabled = disabled, FocusOrder = order });
            return entity;
        }

        var second = Ordered("second", 2);
        var first = Ordered("first", 1);
        var third = Ordered("third", 3);
        Ordered("skipped", 4, disabled: 1);

        AssertEqual(first, UiInteraction.MoveOrder(orderWorld, 1), "tab starts at the smallest order");
        AssertEqual(second, UiInteraction.MoveOrder(orderWorld, 1), "tab steps forward");
        AssertEqual(third, UiInteraction.MoveOrder(orderWorld, 1), "tab keeps going");
        AssertEqual(first, UiInteraction.MoveOrder(orderWorld, 1), "tab wraps forward");
        AssertEqual(third, UiInteraction.MoveOrder(orderWorld, -1), "tab wraps backward");
    }

    private static void UiDemoScenario()
    {
        // The shipped UI demo restores through the codecs and mounts its
        // assets exactly like the hosts: `textures/` + `fonts/`.
        var textures = new TextureStore();
        var fonts = new FontStore();
        TextureLoader.LoadDir("textures", textures);
        FontLoader.LoadDir("fonts", fonts, textures);
        Assert(textures.Contains("ui-panel"), "ui skin mounts from textures/");

        // Every demo character needs a glyph (charset drift guard).
        using var scenarioJson = JsonDocument.Parse(File.ReadAllText("examples/ui.scenario.json"));
        var atlas = fonts.TryGet("cjk-sample")!;
        foreach (var entity in scenarioJson.RootElement.GetProperty("snapshot").GetProperty("Entities").EnumerateArray())
        {
            if (!entity.GetProperty("Components").TryGetProperty("Text", out var text)) continue;
            foreach (var ch in text.GetProperty("Value").GetString()!)
            {
                if (ch == '\n') continue;
                Assert(atlas.Find(ch) is not null, $"sample atlas covers U+{(int)ch:X4} ('{ch}')");
            }
        }

        var scenario = Scenario.Load("examples/ui.scenario.json");
        var world = DemoGame.CreateWorld();
        world.ImportState(scenario.Snapshot);

        // The dialog panel expands through nine-patch, labels extract as text
        // runs, and focus sits on the bright confirm button.
        var frame = DemoGame.ExtractFrame(world, textures, fonts);
        AssertEqual(9, frame.Commands.Count(c => c.EntityName == "dialog-panel"), "panel draws as nine slices");
        AssertEqual(3, frame.Texts.Count(text => text.EntityName.StartsWith("label-", StringComparison.Ordinal)),
            "three button labels");
        AssertEqual("button-ok", world.TryGetNameById(UiInteraction.Focused(world).Id),
            "focus sits on the confirm button");

        // Picking follows the draw order and skips disabled elements: the
        // disabled save button covers its area but never picks.
        AssertEqual("button-ok", world.TryGetNameById(UiInteraction.Pick(world, 160f, 140f, default).Id),
            "picking hits the confirm button");
        Assert(UiInteraction.Pick(world, 265f, 140f, default).IsNone, "disabled buttons never pick");
        Assert(!UiInteraction.SetFocus(world, world.FindByName("button-save")), "disabled buttons refuse focus");

        var renderer = new SoftwareRenderer(frame.Width, frame.Height, textures);
        renderer.Submit(frame);
        AssertEqual("132b2e1c6b3b1024", renderer.ComputeFrameHash(), "ui demo frame hash");
    }

    private static void YSortOrdering()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new YSortCodec());
        var world = new World(catalog);

        // One layer, four ordering rules: feet sort (lower draws later), a
        // custom key, the historical key-0 plane for entities without YSort,
        // and EntityId tiebreaks for equal keys.
        void Spawn(World target, string name, float x, float y, bool ySort, byte mode = 0, float key = 0f)
        {
            var entity = target.Create();
            target.Set(entity, new Name { Value = name });
            target.Set(entity, new Position { X = x, Y = y });
            target.Set(entity, new Size { W = 4f, H = 4f });
            target.Set(entity, new Sprite { Color = 0xFFFFFFFF, Layer = 0, Visible = true, Alpha = 1f });
            if (ySort) target.Set(entity, new YSort { Mode = mode, Key = key });
        }

        // Staggered X keeps the sprites out of each other's occlusion shadow.
        Spawn(world, "a.high", 8f, 0f, true);            // feet = 4
        Spawn(world, "b.low", 24f, 20f, true);           // feet = 24, spawned before e -> draws first of the tie
        Spawn(world, "c.custom", 0f, 0f, true, 1, -1f);  // custom key -1 -> drawn first
        Spawn(world, "d.plain", 16f, 30f, false);        // no YSort -> key 0 (historical plane)
        Spawn(world, "e.tie", 32f, 20f, true);           // feet = 24, ties with b

        var order = string.Join(" ", FrameExtractor.Extract(world, 64, 48, default)
            .Commands.Select(command => command.EntityName));
        AssertEqual("c.custom d.plain a.high b.low e.tie", order,
            "y-sort: custom keys, feet, historical plane and id tiebreaks");

        // The historical contract: without any YSort the order stays
        // (Layer, EntityId) no matter how the sprites sit in Y.
        var plain = new World(catalog);
        Spawn(plain, "p1", 0f, 40f, false);
        Spawn(plain, "p2", 8f, 0f, false);
        var plainOrder = string.Join(" ", FrameExtractor.Extract(plain, 64, 48, default)
            .Commands.Select(command => command.EntityName));
        AssertEqual("p1 p2", plainOrder, "no y-sort keeps entity-id order");

        // YSort is snapshot state: the order survives export/import.
        var resumed = new World(catalog);
        resumed.ImportState(world.ExportState(tick: 7, rngState: 0));
        var resumedOrder = string.Join(" ", FrameExtractor.Extract(resumed, 64, 48, default)
            .Commands.Select(command => command.EntityName));
        AssertEqual(order, resumedOrder, "y-sort order survives snapshots");
    }

    private static void TouchChannel()
    {
        // InputState: active points enumerate in ascending id order with
        // quantized pressure; lifting removes one point.
        var state = new InputState();
        state.SetTouch(2, 10, 20, 200);
        state.SetTouch(1, 30, 40, 50);
        AssertEqual(2, state.Touches.Count, "two touch points");
        AssertEqual(1, state.Touches[0].Id, "touches enumerate by id");
        AssertEqual(50, (int)state.Touches[0].Pressure, "first pressure");
        AssertEqual(200, (int)state.Touches[1].Pressure, "second pressure");
        state.ClearTouch(1);
        AssertEqual(1, state.Touches.Count, "lift removes the point");

        // Script stream: touch events roundtrip through JSON and validate.
        var script = new InputScript();
        script.TouchEvents.Add(new InputTouchEvent { Tick = 1, Id = 2, X = 10, Y = 20, Pressure = 200, Down = true });
        script.TouchEvents.Add(new InputTouchEvent { Tick = 1, Id = 1, X = 30, Y = 40, Pressure = 50, Down = true });
        script.TouchEvents.Add(new InputTouchEvent { Tick = 3, Id = 2, X = 12, Y = 22, Pressure = 210, Down = true });
        script.TouchEvents.Add(new InputTouchEvent { Tick = 5, Id = 2, Down = false });
        script.Validate("<memory>");
        var reloaded = InputScript.FromJson(script.ToJson());
        AssertEqual(4, reloaded.TouchEvents.Count, "touch events roundtrip");
        AssertEqual(200, (int)reloaded.TouchEvents[0].Pressure, "pressure roundtrip");
        AssertEqual(3, reloaded.UpToTick(3).TouchEvents.Count, "up-to-tick keeps the prefix");

        // The sim sees the points at their effective ticks (the probe sums
        // every point every tick, so the hash covers the dependency).
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        var world = new World(catalog);
        world.DeclareResource<int>("touchSum", 0);
        var full = new HeadlessSession(
            world, new Schedule().Add(new TouchProbeSystem()), script, startTick: 0, seed: 7);
        full.Run(new RunOptions { UntilTick = 4 });
        // ticks 1-2: (10+20+200+2) + (30+40+50+1); ticks 3-4: (12+22+210+2) + (30+40+50+1)
        AssertEqual(2 * 353 + 2 * 367, world.GetResource<int>("touchSum"), "touches reach the sim per tick");

        var mid = full.ExportSnapshot();
        AssertEqual(2, mid.Touches.Count, "snapshot carries the active touches");
        AssertEqual(1, mid.Touches[0].Id, "snapshot touches are ordered by id");
        AssertEqual(12, mid.Touches[1].X, "snapshot carries the moved position");
        AssertEqual(210, (int)mid.Touches[1].Pressure, "snapshot carries pressure");

        // Canonical bytes roundtrip and stay hash-stable.
        var roundtrip = SnapshotSerializer.FromJson(SnapshotSerializer.ToJson(mid));
        AssertEqual(
            SnapshotSerializer.HashHex(mid),
            SnapshotSerializer.HashHex(roundtrip),
            "touch snapshot bytes are canonical");

        // A mid-run snapshot with active touches continues to the same hash
        // as the uninterrupted run.
        var restoredWorld = new World(catalog);
        restoredWorld.DeclareResource<int>("touchSum", 0);
        var continued = HeadlessSession.FromSnapshot(
            restoredWorld, new Schedule().Add(new TouchProbeSystem()), mid, script);
        var continuedResult = continued.Run(new RunOptions { UntilTick = 8 });

        var freshWorld = new World(catalog);
        freshWorld.DeclareResource<int>("touchSum", 0);
        var fresh = new HeadlessSession(
            freshWorld, new Schedule().Add(new TouchProbeSystem()), script, startTick: 0, seed: 7);
        var freshResult = fresh.Run(new RunOptions { UntilTick = 8 });
        AssertEqual(freshResult.FinalHash, continuedResult.FinalHash, "touch restore continues to the same hash");

        // Replay files carry touch input too (record -> replay symmetry).
        var replay = new ReplayFile
        {
            Game = "test.game",
            Seed = 7,
            StartTick = 0,
            FinalTick = 8,
            FinalHash = freshResult.FinalHash,
            Inputs = script.Events,
            PointerInputs = script.PointerEvents,
            AnalogInputs = script.AnalogEvents,
            TouchInputs = script.TouchEvents
        };
        var roundtripReplay = ReplayFile.FromJson(replay.ToJson());
        AssertEqual(4, roundtripReplay.TouchInputs.Count, "replay files carry touch input");
        var replayWorld = new World(catalog);
        replayWorld.DeclareResource<int>("touchSum", 0);
        var replayed = new HeadlessSession(
            replayWorld, new Schedule().Add(new TouchProbeSystem()), roundtripReplay.ToInputScript(), startTick: 0, seed: 7);
        var replayedResult = replayed.Run(new RunOptions { UntilTick = 8 });
        AssertEqual(freshResult.FinalHash, replayedResult.FinalHash, "replay preserves touch input");

        // Touch-less scripts keep working (historical formats stay valid).
        var plain = InputScript.FromJson("{\"events\":[{\"tick\":1,\"action\":\"a\",\"down\":true}]}");
        AssertEqual(0, plain.TouchEvents.Count, "touch events are optional");
    }

    private sealed class TouchProbeSystem : ISystem
    {
        public string Name => "touch.probe";

        public void Tick(World world, TickContext ctx)
        {
            var sum = world.GetResource<int>("touchSum");
            foreach (var touch in ctx.Input.Touches)
                sum += touch.X + touch.Y + touch.Pressure + touch.Id;
            world.SetResource("touchSum", sum);
        }
    }

    private static void OcclusionCulling()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        var world = new World(catalog);

        // A small sprite (layer 0) fully hidden under a later opaque one
        // (layer 1) plus a translucent overlay that must not occlude.
        void Spawn(string name, float x, float y, float w, float h, uint color, int layer, float alpha)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = y });
            world.Set(entity, new Size { W = w, H = h });
            world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = true, Alpha = alpha });
        }
        Spawn("hidden", 10, 10, 4, 4, 0xFF0000FF, 0, 1f);
        Spawn("cover", 8, 8, 8, 8, 0x00FF00FF, 1, 1f);
        Spawn("glass", 20, 10, 10, 10, 0x0000FFFF, 1, 0.5f);
        Spawn("under-glass", 22, 12, 4, 4, 0xFFFFFFFF, 0, 1f);

        var frame = FrameExtractor.Extract(world, 64, 64, default);
        AssertEqual(3, frame.Commands.Count, "the covered sprite is culled");
        AssertEqual(1, frame.NotDrawn.Count, "one occlusion report");
        AssertEqual("Occluded", frame.NotDrawn[0].Code, "occlusion reason code");
        AssertEqual("hidden", frame.NotDrawn[0].EntityName, "occluded entity name");

        // Pixels are identical with and without the culling: the covering
        // sprite paints over the hidden one anyway.
        var culledRenderer = new SoftwareRenderer(64, 64);
        culledRenderer.Submit(frame);
        var culledPixels = culledRenderer.Pixels;

        var manual = new DrawList(64, 64, new List<DrawCommand>
        {
            new(0, "hidden", 0, new RectF(10, 10, 4, 4), 0xFF0000FF, 1f, null, default),
            new(0, "under-glass", 0, new RectF(22, 12, 4, 4), 0xFFFFFFFF, 1f, null, default),
            new(0, "cover", 1, new RectF(8, 8, 8, 8), 0x00FF00FF, 1f, null, default),
            new(0, "glass", 1, new RectF(20, 10, 10, 10), 0x0000FFFF, 0.5f, null, default)
        }, new List<NotDrawn>());
        var manualRenderer = new SoftwareRenderer(64, 64);
        manualRenderer.Submit(manual);
        var manualPixels = manualRenderer.Pixels;

        for (var i = 0; i < culledPixels.Length; i++)
            AssertEqual(manualPixels[i], culledPixels[i], $"pixel {i} preserved by culling");

        // The diagnostics agree: the covered entity reports Occluded.
        var report = FrameExtractor.Diagnose(world, frame, "hidden");
        AssertEqual("Occluded", report.Code, "diagnose reports the occlusion");
    }

    private static void CompressedTextureDecode()
    {
        // DDS BC1: solid white block, interpolated block, transparent block.
        var bc1 = BuildDds(12, 4, fourCc: "DXT1", new byte[]
        {
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // c0>c1, all index 0 -> white
            0xFF, 0xFF, 0x00, 0x00, 0xAA, 0xAA, 0xAA, 0xAA, // all index 2 -> (2c0+c1)/3
            0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF  // c0<=c1, all index 3 -> transparent
        });
        var bc1Texture = TextureLoader.Decode(bc1, "bc1");
        AssertEqual(12, bc1Texture.Width, "bc1 width");
        AssertEqual(4, bc1Texture.Height, "bc1 height");
        AssertEqual(0xFFFFFFFFu, bc1Texture.Pixels[0], "bc1 white");
        AssertEqual(0xAAAAAAFFu, bc1Texture.Pixels[4], "bc1 interpolated");
        AssertEqual(0xAAAAAAFFu, bc1Texture.Pixels[7], "bc1 interpolated block last");
        AssertEqual(0x00000000u, bc1Texture.Pixels[8], "bc1 transparent slot");
        AssertEqual(0x00000000u, bc1Texture.Pixels[11], "bc1 transparent block last");

        // DDS BC3: interpolated alpha block drives the alpha channel.
        var bc3 = BuildDds(8, 4, fourCc: "DXT5", new byte[]
        {
            0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // alpha index 0 -> 255
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // colour block: all white
            0xFF, 0x00, 0x33, 0x33, 0x33, 0x33, 0x33, 0x33, // alpha index 3 -> (4*255+3*0)/7 = 145
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        });
        var bc3Texture = TextureLoader.Decode(bc3, "bc3");
        AssertEqual(0xFFFFFFFFu, bc3Texture.Pixels[0], "bc3 opaque");
        AssertEqual(0xFFFFFFB6u, bc3Texture.Pixels[4], "bc3 interpolated alpha");

        // DDS uncompressed BGRA with channel masks.
        var bgra = BuildDds(2, 1, fourCc: null, new byte[]
        {
            0x10, 0x20, 0x30, 0x40, // B,G,R,A
            0x00, 0x00, 0xFF, 0xFF
        });
        var bgraTexture = TextureLoader.Decode(bgra, "bgra");
        AssertEqual(0x30201040u, bgraTexture.Pixels[0], "bgra masked channels");
        AssertEqual(0xFF0000FFu, bgraTexture.Pixels[1], "bgra red pixel");

        // KTX uncompressed RGBA, both byte orders.
        var ktxLe = BuildKtx(2, 1, glFormat: 0x1908, internalFormat: 0x1908, littleEndian: true,
            new byte[] { 1, 2, 3, 4, 0x80, 0x81, 0x82, 0x83 });
        var ktxLeTexture = TextureLoader.Decode(ktxLe, "ktx-le");
        AssertEqual(0x01020304u, ktxLeTexture.Pixels[0], "ktx little-endian rgba");
        AssertEqual(0x80818283u, ktxLeTexture.Pixels[1], "ktx little-endian second pixel");

        var ktxBe = BuildKtx(2, 1, glFormat: 0x1908, internalFormat: 0x1908, littleEndian: false,
            new byte[] { 1, 2, 3, 4, 0x80, 0x81, 0x82, 0x83 });
        var ktxBeTexture = TextureLoader.Decode(ktxBe, "ktx-be");
        AssertEqual(0x01020304u, ktxBeTexture.Pixels[0], "ktx big-endian rgba");
        AssertEqual(0x80818283u, ktxBeTexture.Pixels[1], "ktx big-endian second pixel");

        // KTX ETC1: split subblocks (flip=0: x<2 is subblock 1), index 0 = +2.
        var ktxEtc1 = BuildKtx(4, 4, glFormat: 0, internalFormat: 0x8D64, littleEndian: true,
            new byte[] { 0xE1, 0xE1, 0xE1, 0x00, 0x00, 0x00, 0x00, 0x00 });
        var etc1 = TextureLoader.Decode(ktxEtc1, "etc1");
        AssertEqual(0xF0F0F0FFu, etc1.Pixels[0], "etc1 subblock one");
        AssertEqual(0xF0F0F0FFu, etc1.Pixels[2 * 4 + 1], "etc1 subblock one bottom");
        AssertEqual(0x131313FFu, etc1.Pixels[3], "etc1 subblock two");
        AssertEqual(0x131313FFu, etc1.Pixels[0 * 4 + 2], "etc1 column-major index");

        // Unsupported payloads fail loudly instead of guessing.
        var dx10 = BuildDds(4, 4, fourCc: "DX10", new byte[128]);
        var dx10Error = AssertThrows<InvalidDataException>(() => TextureLoader.Decode(dx10, "dx10"));
        Assert(dx10Error.Message.Contains("DX10"), "dds dx10 names the reason");

        var ktxEtc2 = BuildKtx(4, 4, glFormat: 0, internalFormat: 0x9274, littleEndian: true, new byte[8]);
        var etc2Error = AssertThrows<InvalidDataException>(() => TextureLoader.Decode(ktxEtc2, "etc2"));
        Assert(etc2Error.Message.Contains("ETC1"), "ktx etc2 lists what is supported");
    }

    /// <summary>Builds a minimal DDS container (128-byte header + payload).</summary>
    private static byte[] BuildDds(int width, int height, string? fourCc, byte[] payload)
    {
        var data = new byte[128 + payload.Length];
        data[0] = (byte)'D';
        data[1] = (byte)'D';
        data[2] = (byte)'S';
        data[3] = (byte)' ';
        WriteUInt32(data, 4, 124);
        WriteUInt32(data, 12, (uint)height);
        WriteUInt32(data, 16, (uint)width);
        WriteUInt32(data, 76, 32); // pixel format size
        if (fourCc is not null)
        {
            WriteUInt32(data, 80, 0x4); // DDPF_FOURCC
            for (var i = 0; i < 4; i++) data[84 + i] = (byte)fourCc[i];
        }
        else
        {
            WriteUInt32(data, 80, 0x40 | 0x1); // DDPF_RGB | DDPF_ALPHAPIXELS
            WriteUInt32(data, 88, 32);
            WriteUInt32(data, 92, 0x00FF0000); // R mask
            WriteUInt32(data, 96, 0x0000FF00); // G mask
            WriteUInt32(data, 100, 0x000000FF); // B mask
            WriteUInt32(data, 104, 0xFF000000); // A mask
        }
        Array.Copy(payload, 0, data, 128, payload.Length);
        return data;
    }

    /// <summary>Builds a minimal KTX 1 container around one mip level.</summary>
    private static byte[] BuildKtx(
        int width, int height, uint glFormat, uint internalFormat, bool littleEndian, byte[] payload)
    {
        var header = new List<byte>
        {
            0xAB, 0x4B, 0x54, 0x58, 0x20, 0x31, 0x31, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A
        };
        void Field(uint value)
        {
            var bytes = BitConverter.GetBytes(value);
            if (!littleEndian) Array.Reverse(bytes);
            header.AddRange(bytes);
        }
        Field(glFormat == 0 ? 0u : 0x1401u); // glType: 0 for compressed, UNSIGNED_BYTE otherwise
        Field(1); // glTypeSize
        Field(glFormat);
        Field(internalFormat);
        Field(glFormat == 0 ? 0x1907u : glFormat); // glBaseInternalFormat
        Field((uint)width);
        Field((uint)height);
        Field(0); // depth
        Field(0); // array elements
        Field(1); // faces
        Field(1); // mip levels
        Field(0); // key/value bytes
        Field((uint)payload.Length); // image size
        header.AddRange(payload);
        return header.ToArray();
    }

    private static void WriteUInt32(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)value;
        data[offset + 1] = (byte)(value >> 8);
        data[offset + 2] = (byte)(value >> 16);
        data[offset + 3] = (byte)(value >> 24);
    }

    private static (int ExitCode, string StdOut, string StdErr) RunCli(params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exitCode = global::Niantu.Cli.CliHost.Run(args);
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static string TaskStatus(Dictionary<string, object?> report, int index)
    {
        var results = (List<object?>)report["results"]!;
        var entry = (Dictionary<string, object?>)results[index]!;
        return (string)entry["status"]!;
    }

    private static string TaskStatusById(Dictionary<string, object?> report, string id)
    {
        var results = (List<object?>)report["results"]!;
        foreach (var entry in results)
        {
            var dict = (Dictionary<string, object?>)entry!;
            if ((string)dict["id"]! == id) return (string)dict["status"]!;
        }
        throw new InvalidOperationException($"no task '{id}' in the report");
    }

    private static string? FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Niantu.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    private static void TextRendering()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextCodec());
        var world = new World(catalog);

        Entity MakeLabel(string name, float x, float y, string value, float alpha = 1f, int scale = 1)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = y });
            world.Set(entity, new Text { Value = value, Color = 0xFFFFFFFF, Alpha = alpha, Scale = scale });
            return entity;
        }

        MakeLabel("label", 4f, 4f, "HP 10");
        MakeLabel("empty", 40f, 4f, "");
        MakeLabel("faded", 60f, 4f, "x", alpha: 0f);
        MakeLabel("offscreen", 500f, 4f, "x");
        var hidden = MakeLabel("hidden", 80f, 4f, "x");
        world.Set(hidden, new Sprite { Color = 0xFFFFFFFF, Layer = 1, Visible = false, Alpha = 1f });

        var frame = FrameExtractor.Extract(world, 320, 180, default);
        AssertEqual(1, frame.Texts.Count, "one text command");
        var command = frame.Texts[0];
        AssertEqual("HP 10", command.Text, "text payload");
        AssertNear(4f, command.Bounds.X, "label x");
        AssertNear(4f, command.Bounds.Y, "label y");
        AssertEqual(
            BitmapFont.Measure("HP 10", 1).Width,
            command.Bounds.Width,
            "bounds follow the font metrics");

        AssertEqual("EmptyText", DemoGame.DiagnoseVisibility(world, frame, "empty").Code, "empty text reason");
        AssertEqual("AlphaZero", DemoGame.DiagnoseVisibility(world, frame, "faded").Code, "zero alpha reason");
        AssertEqual("Offscreen", DemoGame.DiagnoseVisibility(world, frame, "offscreen").Code, "offscreen reason");
        AssertEqual("Invisible", DemoGame.DiagnoseVisibility(world, frame, "hidden").Code, "hidden sprite reason");

        // Glyph pixels hit-test to the label entity through the id buffer.
        var renderer = new SoftwareRenderer(frame.Width, frame.Height);
        renderer.Submit(frame);
        var owned = 0;
        for (var y = 4; y < 4 + BitmapFont.GlyphHeight; y++)
        {
            for (var x = 4; x < 60; x++)
            {
                if (renderer.HitAt(x, y).EntityName == "label") owned++;
            }
        }
        Assert(owned > 10, $"glyph pixels belong to the label (got {owned})");
        AssertEqual(0, renderer.HitAt(39, 12).EntityId, "the blank column between glyphs is background");

        // Glyph sanity: space is empty, a letter is not, tofu draws a box.
        Assert(!BitmapFont.Pixel(' ', 3, 3), "space glyph is empty");
        var lit = 0;
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                if (BitmapFont.Pixel('A', x, y)) lit++;
        Assert(lit > 8, "letter glyph has pixels");
        Assert(BitmapFont.Pixel('你', 0, 0) && !BitmapFont.Pixel('你', 3, 3), "unsupported glyphs render as a box");

        // Orientation: row bytes are LSB-left. 'L' leans its stem to the left
        // and 'S' opens top-right - mirrored glyphs would flip these (the
        // "HP 10" style symmetric samples cannot catch mirroring).
        Assert(BitmapFont.Pixel('L', 0, 0) && !BitmapFont.Pixel('L', 7, 0), "glyphs are not mirrored (L orientation)");
        Assert(BitmapFont.Pixel('S', 1, 0) && !BitmapFont.Pixel('S', 6, 0), "glyphs are not mirrored (S orientation)");

        renderer.WritePng(Path.Combine("out", "text-sample.png"));
    }

    private static void AudioCues()
    {
        // Cue pipeline: system -> tick context -> session drain -> host.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        var world = new World(catalog);
        var session = new HeadlessSession(world, new Schedule().Add(new CueSystem()), null, startTick: 0, seed: 0);
        session.Step();
        session.Step();
        var cues = session.DrainCues();
        AssertEqual(2, cues.Count, "one cue per tick");
        AssertEqual("tick", cues[0].Cue, "cue name in order");
        AssertNear(0.5f, cues[1].Volume, "cue volume");
        AssertEqual(0, session.DrainCues().Count, "drain clears the queue");

        // Demo wiring: the death run plays nine hits and one die cue. None of
        // it touches state — the frozen hashes prove that independently.
        var death = RunFresh(1200, 42, new InputScript(), WatchExpression.Parse("player.Health.Hp<=0"));
        var played = death.Session.DrainCues().Select(cue => cue.Cue).ToList();
        AssertEqual(10, played.Count, "damage cues on the death run");
        AssertEqual(9, played.Count(cue => cue == "hit"), "hit cues");
        AssertEqual(1, played.Count(cue => cue == "die"), "die cue");
        AssertEqual("a10206b32284c574", death.Result.FinalHash, "audio commands never touch state");

        // SDL3 backend: pipeline and missing-asset failure mode (headless-safe).
        var assetRoot = Path.Combine(Path.GetTempPath(), "niantu-audio-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(assetRoot);
        try
        {
            File.WriteAllBytes(Path.Combine(assetRoot, "blip.wav"), TestWav());

            var audio = new Sdl3Audio(assetRoot);
            using (audio)
            {
                audio.Play("blip");
                audio.Play("missing");
                AssertEqual(2, audio.Played.Count, "cues are recorded regardless of assets");
                AssertEqual(1, audio.Misses.Count, "missing asset is recorded, never fatal");
                audio.StopAll();
            }
        }
        finally
        {
            Directory.Delete(assetRoot, recursive: true);
        }

        // The shipped cue assets (audio/*.wav and compressed variants) load
        // through the real pipeline.
        var root = FindRepoRoot();
        if (root is not null)
        {
            using var shipped = new Sdl3Audio(Path.Combine(root, "audio"));
            shipped.Play("gem.collected");
            shipped.Play("hit");
            shipped.Play("die");
            shipped.Play("hit.ogg");
            shipped.Play("hit.mp3");
            AssertEqual(5, shipped.Played.Count, "shipped cue assets load");
            AssertEqual(0, shipped.Misses.Count, "no shipped cue asset is missing");
        }

        // Music commands queue like cues and drain to the music channel.
        var musicCatalog = new ComponentCatalog();
        musicCatalog.Register(new PositionCodec());
        var musicWorld = new World(musicCatalog);
        var musicSession = new HeadlessSession(
            musicWorld, new Schedule().Add(new MusicSystem()), null, startTick: 0, seed: 0);
        musicSession.Step(); // tick 1: start
        musicSession.Step(); // tick 2: stop
        var music = musicSession.DrainMusic();
        AssertEqual(2, music.Count, "music commands per tick");
        AssertEqual("theme", music[0].Track, "music track name");
        AssertEqual(0.5f, music[0].Volume, "music volume");
        AssertEqual(true, music[0].Loop, "music loops by default");
        AssertEqual(true, music[1].Stop, "stop command");
        AssertEqual(0, musicSession.DrainMusic().Count, "music drain clears");

        // Host side: the music channel records plays and stops; missing
        // tracks are recorded like cue misses and are never fatal.
        var host = new NullAudio();
        host.PlayMusic("theme", 0.5f, loop: true);
        host.StopMusic();
        AssertEqual("theme", host.Music[0], "host music trace");
        AssertEqual("stop", host.Music[1], "host stop trace");

        var musicAssets = Path.Combine(Path.GetTempPath(), "niantu-music-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(musicAssets);
        try
        {
            File.WriteAllBytes(Path.Combine(musicAssets, "theme.wav"), TestWav());
            using var audio = new Sdl3Audio(musicAssets);
            audio.PlayMusic("theme", 0.5f, loop: true);
            audio.Pump();
            audio.PlayMusic("missing.theme");
            audio.StopMusic();
            AssertEqual(1, audio.Misses.Count, "missing music asset is recorded, never fatal");
            AssertEqual("theme", audio.Music[0], "sdl music trace");
        }
        finally
        {
            Directory.Delete(musicAssets, recursive: true);
        }
    }

    private sealed class MusicSystem : ISystem
    {
        public string Name => "music";

        public void Tick(World world, TickContext ctx)
        {
            if (ctx.Tick == 1) ctx.PlayMusic("theme", 0.5f);
            if (ctx.Tick == 2) ctx.StopMusic();
        }
    }

    private sealed class CueSystem : ISystem
    {
        public string Name => "cue";

        public void Tick(World world, TickContext ctx) =>
            ctx.PlayCue("tick", volume: ctx.Tick == 2 ? 0.5f : 1f);
    }

    /// <summary>Minimal 16-bit stereo WAV: header plus 100 silent frames.</summary>
    private static byte[] TestWav()
    {
        var dataLength = 100 * 2 * 2;
        var wav = new byte[44 + dataLength];
        void WriteAscii(int offset, string text)
        {
            for (var i = 0; i < text.Length; i++) wav[offset + i] = (byte)text[i];
        }

        WriteAscii(0, "RIFF");
        BitConverter.TryWriteBytes(wav.AsSpan(4), 36 + dataLength);
        WriteAscii(8, "WAVEfmt ");
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)2);
        BitConverter.TryWriteBytes(wav.AsSpan(24), 44100);
        BitConverter.TryWriteBytes(wav.AsSpan(28), 44100 * 2 * 2);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)4);
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);
        WriteAscii(36, "data");
        BitConverter.TryWriteBytes(wav.AsSpan(40), dataLength);
        return wav;
    }

    /// <summary>
    /// Flexible RIFF/WAVE builder: fmt (PCM or extensible) plus data and an
    /// optional extra chunk, all word-aligned like real writers do.
    /// </summary>
    private static byte[] BuildWav(
        ushort formatTag,
        ushort channels,
        int sampleRate,
        ushort bitsPerSample,
        byte[] payload,
        ushort? subFormat = null,
        (string Id, byte[] Body)? extraChunk = null)
    {
        static byte[] Chunk(string id, byte[] body)
        {
            var chunk = new byte[8 + body.Length + body.Length % 2];
            for (var i = 0; i < 4; i++) chunk[i] = (byte)id[i];
            BitConverter.TryWriteBytes(chunk.AsSpan(4), body.Length);
            body.CopyTo(chunk, 8);
            return chunk;
        }

        var extensible = subFormat.HasValue;
        var fmt = new byte[extensible ? 40 : 16];
        BitConverter.TryWriteBytes(fmt.AsSpan(0), formatTag);
        BitConverter.TryWriteBytes(fmt.AsSpan(2), channels);
        BitConverter.TryWriteBytes(fmt.AsSpan(4), sampleRate);
        var blockAlign = (ushort)(channels * ((bitsPerSample + 7) / 8));
        BitConverter.TryWriteBytes(fmt.AsSpan(8), sampleRate * blockAlign);
        BitConverter.TryWriteBytes(fmt.AsSpan(12), blockAlign);
        BitConverter.TryWriteBytes(fmt.AsSpan(14), bitsPerSample);
        if (extensible)
        {
            BitConverter.TryWriteBytes(fmt.AsSpan(16), (ushort)22); // cbSize
            BitConverter.TryWriteBytes(fmt.AsSpan(18), bitsPerSample); // valid bits
            BitConverter.TryWriteBytes(fmt.AsSpan(24), subFormat!.Value); // SubFormat GUID head
        }

        var chunks = new List<byte[]> { Chunk("fmt ", fmt) };
        if (extraChunk is var (id, body)) chunks.Add(Chunk(id, body));
        chunks.Add(Chunk("data", payload));

        var riffSize = 4;
        foreach (var chunk in chunks) riffSize += chunk.Length;
        var wav = new byte[8 + riffSize];
        for (var i = 0; i < 4; i++) wav[i] = (byte)"RIFF"[i];
        BitConverter.TryWriteBytes(wav.AsSpan(4), riffSize);
        for (var i = 0; i < 4; i++) wav[8 + i] = (byte)"WAVE"[i];
        var offset = 12;
        foreach (var chunk in chunks)
        {
            chunk.CopyTo(wav, offset);
            offset += chunk.Length;
        }
        return wav;
    }

    private static void WavDecoding()
    {
        // 16-bit stereo passes through unchanged, with the fmt metadata intact.
        var stereo = new byte[] { 0x34, 0x12, 0xCC, 0xFD, 0x00, 0x80, 0xFF, 0x7F };
        var clip = AudioLoader.Decode(BuildWav(1, 2, 44100, 16, stereo), "stereo");
        AssertEqual(44100, clip.SampleRate, "wav sample rate");
        AssertEqual(2, clip.Channels, "wav channels");
        AssertEqual(2, clip.FrameCount, "wav frame count");
        Assert(clip.Samples.SequenceEqual(stereo), "s16le wav passes through unchanged");

        // 8-bit unsigned PCM: 0x00 -> -32768, 0x80 -> 0, 0xFF -> 32512.
        var u8 = AudioLoader.Decode(BuildWav(1, 1, 22050, 8, new byte[] { 0x00, 0x80, 0xFF }), "u8");
        AssertEqual(22050, u8.SampleRate, "u8 sample rate");
        AssertEqual(-32768, ReadS16(u8, 0), "u8 low");
        AssertEqual(0, ReadS16(u8, 1), "u8 mid");
        AssertEqual(32512, ReadS16(u8, 2), "u8 high");

        // 24-bit PCM keeps the top 16 bits, sign-extended.
        var s24 = AudioLoader.Decode(
            BuildWav(1, 1, 48000, 24, new byte[] { 0x56, 0x34, 0x12, 0x00, 0x00, 0x80 }), "s24");
        AssertEqual(0x1234, ReadS16(s24, 0) & 0xFFFF, "s24 positive");
        AssertEqual(-32768, ReadS16(s24, 1), "s24 negative floor");

        // 32-bit int PCM keeps the top 16 bits.
        var s32 = AudioLoader.Decode(
            BuildWav(1, 1, 48000, 32, new byte[]
            {
                0x78, 0x56, 0x34, 0x12, 0x00, 0x00, 0x00, 0x80
            }), "s32");
        AssertEqual(0x1234, ReadS16(s32, 0) & 0xFFFF, "s32 positive");
        AssertEqual(-32768, ReadS16(s32, 1), "s32 negative floor");

        // IEEE float32 scales 32768 and clamps at the rails.
        var f32Bytes = new byte[16];
        BitConverter.TryWriteBytes(f32Bytes.AsSpan(0), 0.5f);
        BitConverter.TryWriteBytes(f32Bytes.AsSpan(4), -1f);
        BitConverter.TryWriteBytes(f32Bytes.AsSpan(8), 1f);
        BitConverter.TryWriteBytes(f32Bytes.AsSpan(12), 0f);
        var f32 = AudioLoader.Decode(BuildWav(3, 1, 44100, 32, f32Bytes), "f32");
        AssertEqual(16384, ReadS16(f32, 0), "f32 half");
        AssertEqual(-32768, ReadS16(f32, 1), "f32 negative rail");
        AssertEqual(32767, ReadS16(f32, 2), "f32 positive rail clamps");
        AssertEqual(0, ReadS16(f32, 3), "f32 silence");

        // WAVE_FORMAT_EXTENSIBLE resolves the SubFormat tag.
        var extensible = AudioLoader.Decode(
            BuildWav(0xFFFE, 2, 44100, 16, stereo, subFormat: 1), "extensible");
        Assert(extensible.Samples.SequenceEqual(stereo), "extensible fmt decodes as PCM");

        // Extra chunks are skipped and odd sizes carry their pad byte.
        var padded = AudioLoader.Decode(
            BuildWav(1, 2, 44100, 16, stereo, extraChunk: ("LIST", new byte[] { 1, 2, 3 })),
            "padded");
        Assert(padded.Samples.SequenceEqual(stereo), "extra odd-size chunk is skipped with its pad");

        // Streaming: chunked reads concatenate to the whole decode, Rewind
        // replays identically and the end of stream is a steady 0.
        using var stream = AudioLoader.OpenStream(BuildWav(1, 2, 44100, 16, stereo), "streamed");
        AssertEqual(44100, stream.SampleRate, "stream sample rate");
        AssertEqual(2, stream.Channels, "stream channels");
        var streamed = new List<byte>();
        var buffer = new byte[4]; // one stereo frame per read
        int read;
        while ((read = stream.Read(buffer)) > 0)
            streamed.AddRange(buffer.Take(read));
        Assert(streamed.SequenceEqual(stereo), "chunked reads concatenate to the decode");
        AssertEqual(0, stream.Read(buffer), "end of stream stays at 0");

        stream.Rewind();
        var replayed = new List<byte>();
        while ((read = stream.Read(buffer)) > 0)
            replayed.AddRange(buffer.Take(read));
        Assert(replayed.SequenceEqual(stereo), "rewind replays identically");
        stream.Rewind();
        stream.Rewind();
        AssertEqual(stereo.Length, stream.Read(new byte[stereo.Length]), "rewind is idempotent at end");
        AssertThrows<ArgumentException>(() => stream.Read(new byte[2]), "buffer smaller than one frame");

        // File entry points agree with the byte entry points.
        var tempDir = Path.Combine(Path.GetTempPath(), "niantu-wav-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "clip.wav");
            File.WriteAllBytes(path, BuildWav(1, 2, 44100, 16, stereo));
            var fromFile = AudioLoader.LoadFile(path);
            AssertEqual("clip", fromFile.Name, "file clip takes the file name");
            Assert(fromFile.Samples.SequenceEqual(stereo), "LoadFile decodes like Decode");
            using var fileStream = AudioLoader.OpenFile(path);
            AssertEqual(44100, fileStream.SampleRate, "OpenFile streams like OpenStream");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // Failure modes name the asset and never decode garbage silently.
        var empty = AssertThrows<InvalidDataException>(() => AudioLoader.Decode(Array.Empty<byte>(), "empty"));
        Assert(empty.Message.Contains("empty"), "empty data says so");
        var foreign = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }, "foreign"));
        Assert(foreign.Message.Contains("supported formats"), "unknown container lists what is supported");
        var noFmtBytes = new byte[12 + 8 + stereo.Length]; // RIFF/WAVE head plus a lone data chunk
        for (var i = 0; i < 4; i++) noFmtBytes[i] = (byte)"RIFF"[i];
        BitConverter.TryWriteBytes(noFmtBytes.AsSpan(4), noFmtBytes.Length - 8);
        for (var i = 0; i < 4; i++) noFmtBytes[8 + i] = (byte)"WAVE"[i];
        for (var i = 0; i < 4; i++) noFmtBytes[12 + i] = (byte)"data"[i];
        BitConverter.TryWriteBytes(noFmtBytes.AsSpan(16), stereo.Length);
        stereo.CopyTo(noFmtBytes, 20);
        var noFmt = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(noFmtBytes, "no-fmt"));
        Assert(noFmt.Message.Contains("no fmt chunk"), "missing fmt chunk says so");
        var badDepth = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(BuildWav(1, 1, 44100, 12, new byte[] { 1, 2, 3 }), "bad-depth"));
        Assert(badDepth.Message.Contains("bit depth"), "unsupported bit depth says so");
        var badTag = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(BuildWav(2, 1, 44100, 16, new byte[] { 1, 2 }), "bad-tag"));
        Assert(badTag.Message.Contains("format tag"), "unsupported format tag says so");
        var zeroChannels = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(BuildWav(1, 0, 44100, 16, Array.Empty<byte>()), "zero-channels"));
        Assert(zeroChannels.Message.Contains("channel"), "zero channels says so");
        var ragged = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(BuildWav(1, 1, 44100, 16, new byte[] { 1, 2, 3 }), "ragged"));
        Assert(ragged.Message.Contains("whole number of frames"), "ragged data chunk says so");
    }

    private static short ReadS16(PcmAudio clip, int sampleIndex) =>
        BitConverter.ToInt16(clip.Samples.Slice(sampleIndex * 2, 2));

    private static void OggDecoding()
    {
        // Structural contract: rate/channels exact, duration near the source.
        var ogg = OggFixture.Sine(44100, 2, frequency: 440, durationSeconds: 0.5f, volume: 0.2f);
        var clip = AudioLoader.Decode(ogg, "sine");
        AssertEqual("sine", clip.Name, "ogg clip name");
        AssertEqual(44100, clip.SampleRate, "ogg sample rate");
        AssertEqual(2, clip.Channels, "ogg channels");
        var expectedFrames = 44100 / 2; // 0.5s
        Assert(Math.Abs(clip.FrameCount - expectedFrames) < expectedFrames / 20,
            $"ogg duration near 0.5s (got {clip.FrameCount} frames)");

        // Content contract with tolerance (lossy decode): the sine survives
        // with its RMS near volume/sqrt(2) = 0.2/1.414 of full scale.
        var rms = Rms(clip);
        var expectedRms = 0.2f / MathF.Sqrt(2f) * 32768f;
        Assert(Math.Abs(rms - expectedRms) < expectedRms * 0.25f,
            $"ogg sine rms near {expectedRms:F0} (got {rms:F0})");

        // Mono at a different rate decodes with its own geometry.
        var mono = AudioLoader.Decode(OggFixture.Sine(22050, 1, 330, 0.25f), "mono");
        AssertEqual(22050, mono.SampleRate, "ogg mono sample rate");
        AssertEqual(1, mono.Channels, "ogg mono channels");
        Assert(Math.Abs(mono.FrameCount - 22050 / 4) < 22050 / 4 / 10,
            $"ogg mono duration near 0.25s (got {mono.FrameCount} frames)");

        // Streaming: chunked reads concatenate to the whole decode and rewind
        // replays the track identically (loop semantics for music).
        using var stream = AudioLoader.OpenStream(ogg, "streamed");
        AssertEqual(44100, stream.SampleRate, "ogg stream sample rate");
        var streamed = new List<byte>();
        var buffer = new byte[2 * 2 * 7]; // awkward size: 7 stereo frames per read
        int read;
        while ((read = stream.Read(buffer)) > 0)
            streamed.AddRange(buffer.Take(read));
        Assert(streamed.SequenceEqual(clip.Samples.ToArray()), "ogg chunked reads concatenate to the decode");
        AssertEqual(0, stream.Read(buffer), "ogg end of stream stays at 0");

        stream.Rewind();
        var replayed = new List<byte>();
        while ((read = stream.Read(buffer)) > 0)
            replayed.AddRange(buffer.Take(read));
        Assert(replayed.SequenceEqual(streamed), "ogg rewind replays identically");

        // Two decodes of the same bytes agree bit for bit (determinism).
        var again = AudioLoader.Decode(ogg, "sine");
        Assert(again.Samples.SequenceEqual(clip.Samples), "ogg decode is deterministic");

        // Failure modes: an Ogg container with a corrupt payload reports the
        // asset; foreign bytes list what is supported.
        var corrupt = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 1, 2, 3, 4 }, "corrupt"));
        Assert(corrupt.Message.Contains("corrupt"), "corrupt ogg names the asset");
        var foreign = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9 }, "foreign"));
        Assert(foreign.Message.Contains("supported formats"), "foreign bytes list what is supported");
    }

    private static void Mp3Decoding()
    {
        // Structural contract on the frozen MP3 fixtures (docs/audio-gaps-plan.md):
        // rate/channels exact, duration near the source tone (lossy encoders add
        // and trim padding, so duration gets a tolerance).
        var stereoBytes = File.ReadAllBytes("tests/fixtures/audio-samples/tone-stereo.mp3");
        var stereo = AudioLoader.Decode(stereoBytes, "tone-stereo");
        AssertEqual(44100, stereo.SampleRate, "mp3 sample rate");
        AssertEqual(2, stereo.Channels, "mp3 channels");
        var expectedFrames = 44100 / 2; // 0.5s
        Assert(Math.Abs(stereo.FrameCount - expectedFrames) < expectedFrames / 10,
            $"mp3 duration near 0.5s (got {stereo.FrameCount} frames)");

        // Content contract with tolerance (lossy decode): the sine survives
        // with its RMS near volume/sqrt(2) = 0.2/1.414 of full scale.
        var rms = Rms(stereo);
        var expectedRms = 0.2f / MathF.Sqrt(2f) * 32768f;
        Assert(Math.Abs(rms - expectedRms) < expectedRms * 0.25f,
            $"mp3 sine rms near {expectedRms:F0} (got {rms:F0})");

        // Mono geometry decodes with its own shape. (The fixture generator's
        // MP3 encoder normalizes to 44.1 kHz; rate diversity is covered by the
        // WAV and OGG suites.)
        var mono = AudioLoader.Decode(File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.mp3"), "tone-mono");
        AssertEqual(44100, mono.SampleRate, "mp3 mono sample rate");
        AssertEqual(1, mono.Channels, "mp3 mono channels");
        Assert(Math.Abs(mono.FrameCount - 44100 / 4) < 44100 / 4 / 5,
            $"mp3 mono duration near 0.25s (got {mono.FrameCount} frames)");

        // Streaming: chunked reads concatenate to the whole decode and rewind
        // replays the track identically (loop semantics for music).
        using var stream = AudioLoader.OpenStream(stereoBytes, "streamed");
        AssertEqual(44100, stream.SampleRate, "mp3 stream sample rate");
        var streamed = new List<byte>();
        var buffer = new byte[2 * 2 * 7]; // awkward size: 7 stereo frames per read
        int read;
        while ((read = stream.Read(buffer)) > 0)
            streamed.AddRange(buffer.Take(read));
        Assert(streamed.SequenceEqual(stereo.Samples.ToArray()), "mp3 chunked reads concatenate to the decode");
        AssertEqual(0, stream.Read(buffer), "mp3 end of stream stays at 0");

        stream.Rewind();
        var replayed = new List<byte>();
        while ((read = stream.Read(buffer)) > 0)
            replayed.AddRange(buffer.Take(read));
        Assert(replayed.SequenceEqual(streamed), "mp3 rewind replays identically");

        // Two decodes of the same bytes agree bit for bit (determinism).
        var again = AudioLoader.Decode(stereoBytes, "tone-stereo");
        Assert(again.Samples.SequenceEqual(stereo.Samples), "mp3 decode is deterministic");

        // Failure modes: MPEG-synced garbage reports the asset; foreign bytes
        // list what is supported.
        var corruptBytes = new byte[64];
        corruptBytes[0] = 0xFF;
        corruptBytes[1] = 0xFB;
        corruptBytes[2] = 0x90;
        var corrupt = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(corruptBytes, "corrupt"));
        Assert(corrupt.Message.Contains("corrupt"), "corrupt mp3 names the asset");
        var foreign = AssertThrows<InvalidDataException>(
            () => AudioLoader.Decode(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9 }, "foreign"));
        Assert(foreign.Message.Contains("supported formats"), "foreign bytes list what is supported");
    }

    private static void AudioPipelineFormats()
    {
        // Cue resolution order is a contract: an extension-less name tries
        // wav, then ogg, then mp3; an explicit extension is used as-is.
        var assetRoot = Path.Combine(Path.GetTempPath(), "niantu-formats-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(assetRoot);
        try
        {
            File.WriteAllBytes(Path.Combine(assetRoot, "blip.wav"), TestWav());
            File.WriteAllBytes(
                Path.Combine(assetRoot, "whoosh.ogg"),
                File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.ogg"));
            File.WriteAllBytes(
                Path.Combine(assetRoot, "thud.mp3"),
                File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.mp3"));
            File.WriteAllBytes(Path.Combine(assetRoot, "multi.wav"), TestWav());
            File.WriteAllBytes(
                Path.Combine(assetRoot, "multi.ogg"),
                File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.ogg"));

            using var audio = new Sdl3Audio(assetRoot);
            audio.Play("blip");      // wav
            audio.Play("whoosh");    // resolved from .ogg
            audio.Play("thud");      // resolved from .mp3
            audio.Play("multi");     // wav wins over ogg in the fixed order
            audio.Play("whoosh.ogg"); // explicit extension plays as-is
            audio.Play("absent");
            AssertEqual(6, audio.Played.Count, "every cue is recorded");
            AssertEqual(1, audio.Misses.Count, "only the absent cue is a miss");
            AssertEqual("absent", audio.Misses[0], "the miss names the cue");

            // Music streams over the same resolution; the trace survives even
            // headless (no playback device) like the cue trace.
            audio.PlayMusic("thud", volume: 0.5f, loop: true);
            audio.Pump();
            audio.PlayMusic("absent");
            audio.StopMusic();
            AssertEqual(2, audio.Misses.Count, "missing music is a miss like cues");
            AssertEqual("thud", audio.Music[0], "music trace");
            AssertEqual("stop", audio.Music[^1], "music stop trace");
        }
        finally
        {
            Directory.Delete(assetRoot, recursive: true);
        }

        // LoopingPcmStream is the music loop contract: one-shots finish once,
        // loops wrap around seamlessly and empty sources never spin.
        using var clip = AudioLoader.OpenStream(
            File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.ogg"), "looped");
        var frameBytes = 2 * clip.Channels;
        var buffer = new byte[frameBytes * 3]; // reads are deliberately smaller than the clip
        var oneShot = new LoopingPcmStream(clip, loop: false);
        var once = new List<byte>();
        int read;
        while ((read = oneShot.Read(buffer)) > 0)
            once.AddRange(buffer.Take(read));
        Assert(once.Count > 0, "one-shot produces audio");
        AssertEqual(true, oneShot.Finished, "one-shot reports finished at the end");
        AssertEqual(0, oneShot.Read(buffer), "finished one-shot stays silent");

        using var loopClip = AudioLoader.OpenStream(
            File.ReadAllBytes("tests/fixtures/audio-samples/tone-mono.ogg"), "looping");
        var looping = new LoopingPcmStream(loopClip, loop: true);
        var looped = new List<byte>();
        for (var i = 0; i < once.Count * 2 / buffer.Length + 4; i++)
        {
            read = looping.Read(buffer);
            Assert(read > 0, "looping stream keeps producing audio");
            looped.AddRange(buffer.Take(read));
        }
        Assert(looped.Take(once.Count).SequenceEqual(once), "loop wraps to the same audio");
        AssertEqual(false, looping.Finished, "looping stream never finishes");

        // Empty source: the loop guard marks it finished instead of spinning
        // on rewind forever.
        using var empty = AudioLoader.OpenStream(
            BuildWav(1, 1, 44100, 16, Array.Empty<byte>()), "empty");
        var emptyLoop = new LoopingPcmStream(empty, loop: true);
        AssertEqual(0, emptyLoop.Read(new byte[2]), "empty loop reads nothing");
        AssertEqual(true, emptyLoop.Finished, "empty loop reports finished instead of spinning");
    }

    private static float Rms(PcmAudio clip)
    {
        double sum = 0;
        for (var i = 0; i < clip.Samples.Length; i += 2)
        {
            var sample = (double)BitConverter.ToInt16(clip.Samples.Slice(i, 2));
            sum += sample * sample;
        }
        return (float)Math.Sqrt(sum / (clip.Samples.Length / 2));
    }

    private static void ParticlesAndFrameEvents()
    {
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new ParticleCodec());
        catalog.Register(new AnimatorCodec());
        var world = new World(catalog);

        void MakeParticle(string name, float x, float vx, int life)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = 0f });
            world.Set(entity, new Velocity { X = vx, Y = 0f });
            world.Set(entity, new Particle { Life = life });
        }

        MakeParticle("short", 0f, 1f, 1);
        MakeParticle("long", 10f, 2f, 3);
        var fx = world.Create();
        world.Set(fx, new Name { Value = "fx" });
        world.Set(fx, new Animator { FrameCount = 2, TicksPerFrame = 1, Loop = true });

        var schedule = new Schedule().Add(new ParticleSystem()).Add(new AnimationSystem());
        var session = new HeadlessSession(world, schedule, null, startTick: 0, seed: 0);

        session.Step();
        Assert(!world.IsAlive(world.FindByName("short")), "short-lived particle expired");
        var survivor = world.FindByName("long");
        Assert(world.IsAlive(survivor), "long-lived particle alive");
        AssertNear(12f, world.Get<Position>(survivor).X, "particles move by their velocity");

        session.Step();
        session.Step();
        Assert(!world.IsAlive(survivor), "particle destroyed when its lifetime ran out");
        AssertEqual(1, world.EntityCount, "only the animator survives");

        // TicksPerFrame=1 advances the frame every tick: three frame events,
        // no finish event for the looping animator.
        AssertEqual(3, session.Events.Events.Count(e => e.Type == "animation.frame"), "frame events");
        AssertEqual(0, session.Events.Events.Count(e => e.Type == "animation.finished"), "looping never finishes");
        AssertEqual("fx", session.Events.Events.First(e => e.Type == "animation.frame").Source, "frame event source");
    }

    private static void TexturesAndSheets()
    {
        // PNG decode: our own writer's output roundtrips exactly.
        var pixels = new uint[8 * 4];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (uint)(0x01020304 + i * 0x0305070B);
        var decoded = TextureLoader.Decode(SoftwareRenderer.EncodePng(8, 4, pixels), "src");
        AssertEqual(8, decoded.Width, "roundtrip width");
        for (var i = 0; i < pixels.Length; i++)
            AssertEqual(pixels[i], decoded.Pixel(i % 8, i / 8), $"roundtrip pixel {i}");

        // Hand-built PNGs exercise the unfilter paths (Sub/Up/Average/Paeth),
        // RGB and palette colour types.
        var rgb = TextureLoader.Decode(BuildPng(2, 2, colorType: 2, palette: null,
            rows: new byte[][]
            {
                new byte[] { 255, 0, 0, 0, 255, 0 },
                new byte[] { 0, 0, 255, 10, 20, 30 }
            },
            filters: new byte[] { 1, 4 }), "rgb");
        AssertEqual(0xFF0000FFu, rgb.Pixel(0, 0), "rgb sub-filter pixel");
        AssertEqual(0x00FF00FFu, rgb.Pixel(1, 0), "rgb sub-filter pixel 2");
        AssertEqual(0x0000FFFFu, rgb.Pixel(0, 1), "rgb paeth-filter pixel 1");
        AssertEqual(0x0A141EFFu, rgb.Pixel(1, 1), "rgb paeth-filter pixel 2");

        var palette = TextureLoader.Decode(BuildPng(2, 1, colorType: 3,
            palette: new byte[] { 1, 2, 3, 200, 100, 50 },
            rows: new byte[][] { new byte[] { 0, 1 } },
            filters: new byte[] { 0 }), "pal");
        AssertEqual(0x010203FFu, palette.Pixel(0, 0), "palette pixel 0");
        AssertEqual(0xC86432FFu, palette.Pixel(1, 0), "palette pixel 1");

        AssertThrows<InvalidDataException>(() => TextureLoader.Decode(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, "bad"));
        AssertThrows<InvalidDataException>(() => TextureLoader.Decode(Array.Empty<byte>(), "empty"));

        // Variants the old hand-written reader rejected now decode: gray,
        // 16-bit samples and interlacing (a 1x1 interlaced PNG is exactly one
        // valid Adam7 pass, so the old fixture becomes a success case).
        var gray = TextureLoader.Decode(BuildPng(2, 1, colorType: 0, palette: null,
            rows: new[] { new byte[] { 0, 128 } },
            filters: new byte[] { 0 }), "gray");
        AssertEqual(0x000000FFu, gray.Pixel(0, 0), "gray 0 pixel");
        AssertEqual(0x808080FFu, gray.Pixel(1, 0), "gray expands to rgb");

        var deep = TextureLoader.Decode(BuildPng(1, 1, colorType: 2, palette: null,
            rows: new[] { new byte[] { 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC } },
            filters: new byte[] { 0 }, bitDepth: 16), "deep");
        AssertEqual(0x12569AFFu, deep.Pixel(0, 0), "16-bit samples collapse to their high bytes");

        var interlaced = TextureLoader.Decode(
            BuildPng(1, 1, 2, null, new[] { new byte[] { 0, 0, 0 } }, new byte[] { 0 }, interlace: 1), "interlaced");
        AssertEqual(0x000000FFu, interlaced.Pixel(0, 0), "interlaced 1x1 decodes");

        // Extraction: sprite sheets carry the texture name and source rect.
        var store = new TextureStore();
        store.Register(new TextureData("sheet", 4, 4, SheetPixels()));

        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextureRefCodec());
        var world = new World(catalog);

        void MakeSprite(string name, float x, string texture, float sourceW = 0f)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position { X = x, Y = 0f });
            world.Set(entity, new Size { W = 4f, H = 4f });
            world.Set(entity, new Sprite { Color = 0xFF00FFFF, Layer = 1, Visible = true, Alpha = 1f });
            world.Set(entity, new TextureRef { Name = texture, SourceX = 2f, SourceY = 2f, SourceW = sourceW, SourceH = 2f });
        }

        MakeSprite("whole", 0f, "sheet");
        MakeSprite("sub", 20f, "sheet", sourceW: 2f);
        MakeSprite("unnamed", 40f, "");
        MakeSprite("absent", 60f, "missing");

        var frame = FrameExtractor.Extract(world, 320, 180, default, store);
        AssertEqual(2, frame.Commands.Count, "two textured commands");
        AssertEqual("sheet", frame.Commands[0].Texture, "texture name");
        AssertEqual(0f, frame.Commands[0].Source.Width, "zero source means the whole texture");
        AssertEqual(2f, frame.Commands[1].Source.Width, "sprite sheet source rect");
        AssertEqual("NoTexture", DemoGame.DiagnoseVisibility(world, frame, "unnamed").Code, "empty texture name");
        AssertEqual("MissingTexture", DemoGame.DiagnoseVisibility(world, frame, "absent").Code, "missing asset reason");

        // Nearest sampling: the 2x upscaled source rect maps texels to 2x2
        // blocks; the whole-texture quad samples 1:1.
        var renderer = new SoftwareRenderer(frame.Width, frame.Height, store);
        renderer.Submit(frame);
        var sheet = store.TryGet("sheet")!;
        AssertEqual(sheet.Pixel(0, 0), renderer.Pixels[0], "whole-texture quad samples texel 0,0");
        AssertEqual(sheet.Pixel(3, 3), renderer.Pixels[3 * 320 + 3], "whole-texture quad samples texel 3,3");
        AssertEqual(sheet.Pixel(2, 2), renderer.Pixels[20], "source rect top-left texel");
        AssertEqual(sheet.Pixel(2, 2), renderer.Pixels[21], "nearest upsampling keeps a 2x2 block");
        AssertEqual(sheet.Pixel(3, 3), renderer.Pixels[3 * 320 + 23], "source rect bottom-right texel");

        // Missing texture at render time falls back to the flat colour.
        var fallback = new DrawList(320, 180,
            new List<DrawCommand> { new(9, "ghost-asset", 0, new RectF(100, 100, 4, 4), 0x112233FF, 1f, "nope") },
            Array.Empty<NotDrawn>());
        var plain = new SoftwareRenderer(320, 180, store);
        plain.Submit(fallback);
        AssertEqual(0x112233FFu, plain.Pixels[100 * 320 + 100], "fallback fill uses the flat colour");
    }

    private static uint[] SheetPixels()
    {
        // Opaque texels so sampling comparisons are exact (alpha blending is
        // covered by the translucent parity case).
        var pixels = new uint[16];
        for (var i = 0; i < 16; i++) pixels[i] = (uint)((0x10203040u + i * 0x01010101u) | 0xFFu);
        return pixels;
    }

    /// <summary>Builds a minimal PNG with per-row scanline filters (tests the decoder).</summary>
    private static byte[] BuildPng(
        int width,
        int height,
        byte colorType,
        byte[]? palette,
        byte[][] rows,
        byte[] filters,
        byte interlace = 0,
        byte bitDepth = 8)
    {
        var channels = colorType switch { 0 or 3 => 1, 2 => 3, _ => 4 };
        var bytesPerSample = bitDepth / 8;
        var stride = width * channels * bytesPerSample;
        using var raw = new MemoryStream();
        var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var row = rows[y];
            var filtered = new byte[row.Length];
            var bpp = channels * bytesPerSample;
            for (var i = 0; i < row.Length; i++)
            {
                var left = i >= bpp ? row[i - bpp] : (byte)0;
                var up = previous[i];
                var upLeft = i >= bpp ? previous[i - bpp] : (byte)0;
                filtered[i] = filters[y] switch
                {
                    0 => row[i],
                    1 => (byte)(row[i] - left),
                    2 => (byte)(row[i] - up),
                    3 => (byte)(row[i] - ((left + up) >> 1)),
                    _ => (byte)(row[i] - Paeth(left, up, upLeft))
                };
            }
            raw.WriteByte(filters[y]);
            raw.Write(filtered);
            previous = row;
        }

        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[12] = interlace;
        WriteChunk(png, "IHDR", ihdr);
        if (palette is not null) WriteChunk(png, "PLTE", palette);

        using (var compressed = new MemoryStream())
        {
            using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Fastest))
            {
                zlib.Write(raw.ToArray());
            }
            WriteChunk(png, "IDAT", compressed.ToArray());
        }
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static byte Paeth(byte left, byte up, byte upLeft)
    {
        var p = left + up - upLeft;
        var pa = Math.Abs(p - left);
        var pb = Math.Abs(p - up);
        var pc = Math.Abs(p - upLeft);
        return pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        var crcInput = typeBytes.Concat(data).ToArray();
        var crc = Crc32(crcInput);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static string WriteResource<T>(IResourceCodec<T> codec, T value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            codec.Write(writer, value);
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void AssertNear(float expected, float actual, string what, float tolerance = 0.001f)
    {
        if (MathF.Abs(expected - actual) > tolerance)
            throw new InvalidOperationException($"{what}: expected ~{expected}, got {actual}");
    }

    private static TException AssertThrows<TException>(Action action, string what) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"{what}: expected {typeof(TException).Name}, but none was thrown");
    }

    private static string AssertDebugCode(Action action)
    {
        try
        {
            action();
        }
        catch (DebugException exception)
        {
            return exception.Code;
        }
        throw new InvalidOperationException("expected DebugException, but no exception was thrown");
    }

    private static JsonDocument ParseResponse(string line) => JsonDocument.Parse(line);

    private static string ErrorCode(JsonDocument response) =>
        response.RootElement.GetProperty("error").GetProperty("data").GetProperty("code").GetString()!;

    private static string WriteComponent<T>(IComponentCodec<T> codec, T value) where T : struct
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            codec.Write(writer, value);
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static JsonElement ParseElement(string json) =>
        JsonDocument.Parse(json).RootElement.Clone();

    private sealed class PositionCodecResource : IResourceCodec<Position>
    {
        public void Write(Utf8JsonWriter writer, Position value) => new PositionCodec().Write(writer, value);

        public Position Read(JsonElement element) => new PositionCodec().Read(element);
    }

    private static int MaxChannelDiff(ReadOnlySpan<uint> expected, uint[] actual, out string at)
    {
        var worst = 0;
        at = "n/a";
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = Math.Max(
                Math.Abs((int)((expected[i] >> 24) & 0xFF) - (int)((actual[i] >> 24) & 0xFF)),
                Math.Max(
                    Math.Abs((int)((expected[i] >> 16) & 0xFF) - (int)((actual[i] >> 16) & 0xFF)),
                    Math.Max(
                        Math.Abs((int)((expected[i] >> 8) & 0xFF) - (int)((actual[i] >> 8) & 0xFF)),
                        Math.Abs((int)(expected[i] & 0xFF) - (int)(actual[i] & 0xFF)))));
            if (diff > worst)
            {
                worst = diff;
                at = $"{i % 320},{i / 320}";
            }
        }
        return worst;
    }

    private static int MaxRgbDiff(ReadOnlySpan<uint> expected, uint[] actual, out string at)
    {
        var worst = 0;
        at = "n/a";
        for (var i = 0; i < expected.Length; i++)
        {
            var diff = Math.Max(
                Math.Abs((int)((expected[i] >> 24) & 0xFF) - (int)((actual[i] >> 24) & 0xFF)),
                Math.Max(
                    Math.Abs((int)((expected[i] >> 16) & 0xFF) - (int)((actual[i] >> 16) & 0xFF)),
                    Math.Abs((int)((expected[i] >> 8) & 0xFF) - (int)((actual[i] >> 8) & 0xFF))));
            if (diff > worst)
            {
                worst = diff;
                at = $"{i % 320},{i / 320}";
            }
        }
        return worst;
    }

    private static (HeadlessSession Session, RunResult Result) RunFresh(
        int untilTick,
        ulong seed,
        InputScript script,
        WatchExpression? watch = null)
    {
        var world = DemoGame.CreateWorld();
        DemoGame.Populate(world);
        var session = new HeadlessSession(world, DemoGame.CreateSchedule(), script, startTick: 0, seed: seed);
        var result = session.Run(new RunOptions { UntilTick = untilTick, StopWhen = watch });
        return (session, result);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected '{expected}', got '{actual}'");
    }

    private static TException AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"expected {typeof(TException).Name}, but no exception was thrown");
    }
}

/// <summary>Raised by a test body that cannot run in this environment; counted as skipped, never as a failure.</summary>
internal sealed class TestSkippedException : Exception
{
    public TestSkippedException(string message) : base(message) { }
}
