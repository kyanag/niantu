using System.Text;

namespace Niantu.Cli;

/// <summary>
/// Game scaffolding ("niantu new-game"): writes the three files every game
/// needs (Components / Systems / Game) and registers the new game in
/// GameCatalog. The generated code compiles and runs out of the box; the
/// comments mark exactly where gameplay goes. Struct names are prefixed with
/// the game name because generated codecs share one namespace.
/// </summary>
public static class GameScaffold
{
    public static Dictionary<string, object?> Generate(string id, string outDir, bool force = false)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new CliUsageException("new-game needs a game id (e.g. niantu.games.asteroids)");
        foreach (var ch in id)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_'))
                throw new CliUsageException($"game id '{id}' may only contain letters, digits, '.', '-' and '_'");
        }

        var segments = id.Split('.');
        var last = segments[^1];
        if (last.Length == 0)
            throw new CliUsageException($"game id '{id}' has an empty last segment");
        var pascal = char.ToUpperInvariant(last[0]) + last[1..];

        var gameDir = Path.Combine(outDir, pascal);
        var files = new Dictionary<string, string>
        {
            [$"{pascal}/Components.cs"] = ComponentsSource(pascal),
            [$"{pascal}/Systems.cs"] = SystemsSource(pascal),
            [$"{pascal}/{pascal}Game.cs"] = GameSource(id, pascal)
        };

        var written = new List<object?>();
        foreach (var pair in files)
        {
            var path = Path.Combine(outDir, pair.Key);
            if (File.Exists(path) && !force)
                throw new CliFailure("exists", $"'{path}' already exists; pass --force to overwrite the scaffold");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, pair.Value, new UTF8Encoding(false));
            written.Add(Path.GetFullPath(path));
        }

        var (registration, registrationLine) = RegisterInCatalog(Path.Combine(outDir, "GameCatalog.cs"), pascal, force);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["id"] = id,
            ["class"] = $"{pascal}Game",
            ["files"] = written,
            ["registration"] = registration,
            ["registrationLine"] = registrationLine
        };
    }

    private static (string Status, string Line) RegisterInCatalog(string catalogPath, string pascal, bool force)
    {
        var line = $"        new {pascal}.{pascal}Game(),";
        if (!File.Exists(catalogPath))
            return ("manual", line);

        var text = File.ReadAllText(catalogPath);
        if (text.Contains($"new {pascal}.{pascal}Game()", StringComparison.Ordinal))
            return ("already-registered", line);

        // Insert before the registry array's closing brace: the first line
        // that closes "IGame[] Games = { ... }". When the file drifted from
        // the generated shape, fall back to a manual instruction -- never a
        // silent wrong edit.
        var lines = text.Split('\n').ToList();
        var insertAt = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith("};", StringComparison.Ordinal) && i > 0 &&
                lines[i - 1].Contains("Game()", StringComparison.Ordinal))
            {
                insertAt = i;
                break;
            }
        }

        if (insertAt < 0)
            return ("manual", line);

        // The last registry entry has no trailing comma: add one before the
        // insertion so the array stays valid.
        if (insertAt > 0 && !lines[insertAt - 1].TrimEnd().EndsWith(","))
            lines[insertAt - 1] = lines[insertAt - 1].TrimEnd() + ",";
        lines.Insert(insertAt, line);
        File.WriteAllText(catalogPath, string.Join('\n', lines), new UTF8Encoding(false));
        return ("inserted", line);
    }

    private static string ComponentsSource(string pascal) => $@"using Niantu.Core;

namespace Niantu.Games.{pascal};

// Game-specific components on top of the general 2D components
// (Position/Size/Sprite/Velocity/Name live in Niantu.Std2D).
// Struct names are prefixed with the game name: generated codecs
// (Niantu.Generated) share one namespace across games.

[Component(""{pascal}Pawn"")]
public struct {pascal}Pawn
{{
}}

[Component(""{pascal}Energy"")]
public struct {pascal}Energy
{{
    public int Value;
}}
";

    private static string SystemsSource(string pascal) => $@"using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games.{pascal};

/// <summary>Drives the named ""player"" from the held actions.</summary>
public sealed class {pascal}InputSystem : ISystem
{{
    public string Name => ""input.move"";

    public void Tick(World world, TickContext ctx)
    {{
        var player = world.FindByName(""player"");
        if (player.IsNone) return;

        var dx = (ctx.Input.IsDown(""move.right"") ? 1f : 0f) - (ctx.Input.IsDown(""move.left"") ? 1f : 0f);
        var dy = (ctx.Input.IsDown(""move.down"") ? 1f : 0f) - (ctx.Input.IsDown(""move.up"") ? 1f : 0f);
        world.Set(player, new Velocity {{ X = dx, Y = dy }});
    }}
}}

/// <summary>Integrates pawn velocity, clamps to the viewport, scores bounces.</summary>
public sealed class {pascal}DriftSystem : ISystem
{{
    public string Name => ""pawn.drift"";

    public void Tick(World world, TickContext ctx)
    {{
        foreach (var entity in world.Query<{pascal}Pawn>())
        {{
            if (!world.TryGet<Position>(entity, out var position)) continue;
            world.TryGet<Velocity>(entity, out var velocity);

            position.X += velocity.X;
            position.Y += velocity.Y;

            var bounced = false;
            if (position.X < 0f) {{ position.X = 0f; velocity.X = -velocity.X; bounced = true; }}
            if (position.Y < 0f) {{ position.Y = 0f; velocity.Y = -velocity.Y; bounced = true; }}
            if (position.X > {pascal}Game.ViewportWidth - 8f) {{ position.X = {pascal}Game.ViewportWidth - 8f; velocity.X = -velocity.X; bounced = true; }}
            if (position.Y > {pascal}Game.ViewportHeight - 8f) {{ position.Y = {pascal}Game.ViewportHeight - 8f; velocity.Y = -velocity.Y; bounced = true; }}

            world.Set(entity, position);
            world.Set(entity, velocity);
            if (bounced)
            {{
                ctx.Emit(""bounce"", world.TryGetNameById(entity.Id) ?? ""pawn"");
                world.SetResource(""score"", world.GetResource<int>(""score"") + 1);
            }}
        }}
    }}
}}
";

    private static string GameSource(string id, string pascal) => $@"using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Games.{pascal};

/// <summary>
/// Scaffolded game: a player pad and drifting pawns. Replace Populate,
/// the systems and the summary with real gameplay -- determinism rules are
/// in design 3.1 (fixed tick order, explicit RNG, no transcendental math).
/// </summary>
public sealed class {pascal}Game : IGame
{{
    public const string GameId = ""{id}"";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions {{ get; }} =
        new[] {{ ""move.left"", ""move.right"", ""move.up"", ""move.down"" }};

    public ComponentCatalog CreateCatalog()
    {{
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new {pascal}PawnCodec());
        catalog.Register(new {pascal}EnergyCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new TextFontCodec());
        catalog.Register(new NineSliceCodec());
        catalog.Register(new UiElementCodec());
        catalog.Register(new UiFocusCodec());
        catalog.Register(new TextureRefCodec());
        return catalog;
    }}

    public World CreateWorld()
    {{
        var world = new World(CreateCatalog());
        world.DeclareResource<int>(""score"", 0);
        return world;
    }}

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {{
        systems ??= new[] {{ ""input.move"", ""pawn.drift"" }};
        var schedule = new Schedule();
        foreach (var name in systems)
        {{
            schedule.Add(name switch
            {{
                ""input.move"" => new {pascal}InputSystem(),
                ""pawn.drift"" => new {pascal}DriftSystem(),
                _ => throw new GameQueryException(
                    $""unknown system '{{name}}'; known systems: input.move, pawn.drift"")
            }});
        }}
        return schedule;
    }}

    public void Populate(World world)
    {{
        Spawn(world, ""player"", 156f, 86f, 0f, 0f);
        Spawn(world, ""pawn.alpha"", 40f, 30f, 1f, 1f);
        Spawn(world, ""pawn.beta"", 240f, 120f, -1f, 1f);
    }}

    private static void Spawn(World world, string name, float x, float y, float vx, float vy)
    {{
        var entity = world.Create();
        world.Set(entity, new Name {{ Value = name }});
        world.Set(entity, new Position {{ X = x, Y = y }});
        world.Set(entity, new Size {{ W = 8f, H = 8f }});
        world.Set(entity, new Sprite {{ Color = 0xffffffffu, Layer = 2, Visible = true, Alpha = 1f }});
        world.Set(entity, new Velocity {{ X = vx, Y = vy }});
        world.Set(entity, new {pascal}Pawn());
        world.Set(entity, new {pascal}Energy {{ Value = 100 }});
    }}

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world) => new()
    {{
        [""score""] = world.GetResource<int>(""score""),
        [""pawns""] = world.Query<{pascal}Pawn>().Count()
    }};
}}
";
}
