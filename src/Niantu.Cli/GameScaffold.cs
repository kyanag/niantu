using System.Text;

namespace Niantu.Cli;

/// <summary>
/// Game scaffolding ("niantu new-game"): writes the three files every game
/// needs (Components / Systems / Game) and registers the new game. In-repo
/// mode (Generate) inserts the registration row in Builtins and the code
/// compiles into the hosts; external mode (GenerateExternal, migration-plan
/// §5) writes a standalone project that owns main() and registers explicitly
/// through the host entry -- no Builtins edit. The generated code compiles
/// and runs out of the box; the comments mark exactly where gameplay goes.
/// Struct names are prefixed with the game name because generated codecs
/// share one namespace.
/// </summary>
public static class GameScaffold
{
    public static Dictionary<string, object?> Generate(string id, string outDir, bool force = false)
    {
        var pascal = Validate(id);
        var ns = $"Niantu.Games.{pascal}";
        var gameDir = Path.Combine(outDir, pascal);
        var files = new Dictionary<string, string>
        {
            [$"{pascal}/Components.cs"] = ComponentsSource(pascal, ns),
            [$"{pascal}/Systems.cs"] = SystemsSource(pascal, ns),
            [$"{pascal}/{pascal}Game.cs"] = GameSource(id, pascal, ns)
        };

        var written = WriteFiles(outDir, files, force);
        var (registration, registrationLine) = RegisterInCatalog(Path.Combine(outDir, "Builtins.cs"), pascal, force);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["id"] = id,
            ["class"] = $"{pascal}Game",
            ["mode"] = "in-repo",
            ["files"] = written,
            ["registration"] = registration,
            ["registrationLine"] = registrationLine
        };
    }

    /// <summary>
    /// External game skeleton ("niantu new-game --external"): a standalone
    /// project outside the engine repo. The generated Program.cs is the
    /// slice-3 entry pattern -- the game owns main() and registers explicitly
    /// via CliHost.Run(args, game). By default the project restores the
    /// Niantu packages from the feed pinned in the generated nuget.config
    /// (docs/migration-plan.md §7); --project-ref swaps in engine-relative
    /// ProjectReferences for development inside the engine tree.
    /// </summary>
    public static Dictionary<string, object?> GenerateExternal(
        string id, string outDir, string? engineRoot = null, bool force = false,
        bool projectRef = false, string? feed = null)
    {
        var pascal = Validate(id);
        var ns = pascal;
        var gameDir = Path.Combine(outDir, pascal);

        string? engine = null;
        var files = new Dictionary<string, string>();
        if (projectRef)
        {
            engine = ResolveEngineRoot(engineRoot);
            var engineRef = Path.GetRelativePath(gameDir, engine).Replace('\\', '/');
            files[$"{pascal}/{pascal}.csproj"] = ProjectSource(engineRef);
        }
        else
        {
            // Package mode: the engine root only picks the default feed.
            var source = feed;
            if (source is null)
            {
                engine = ResolveEngineRoot(engineRoot);
                source = Path.Combine(engine, "artifacts", "packages");
            }
            files[$"{pascal}/{pascal}.csproj"] = PackageProjectSource();
            files[$"{pascal}/nuget.config"] = NugetConfigSource(source);
        }

        files[$"{pascal}/Components.cs"] = ComponentsSource(pascal, ns);
        files[$"{pascal}/Systems.cs"] = SystemsSource(pascal, ns);
        files[$"{pascal}/{pascal}Game.cs"] = GameSource(id, pascal, ns);
        files[$"{pascal}/Program.cs"] = ProgramSource(pascal);
        files[$"{pascal}/.gitignore"] = "bin/\nobj/\nout/\n";

        var written = WriteFiles(outDir, files, force);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["id"] = id,
            ["class"] = $"{pascal}Game",
            ["mode"] = "external",
            ["engine"] = engine,
            ["feed"] = feed ?? (engine is null ? null : Path.Combine(engine, "artifacts", "packages")),
            ["projectDir"] = Path.GetFullPath(gameDir),
            ["files"] = written,
            ["registration"] = "explicit",
            ["registrationLine"] = $"return CliHost.Run(args, new {pascal}Game());"
        };
    }

    private static string Validate(string id)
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
        return char.ToUpperInvariant(last[0]) + last[1..];
    }

    private static List<object?> WriteFiles(string outDir, Dictionary<string, string> files, bool force)
    {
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
        return written;
    }

    private static string ResolveEngineRoot(string? engineRoot)
    {
        if (!string.IsNullOrWhiteSpace(engineRoot))
        {
            var full = Path.GetFullPath(engineRoot);
            if (!IsEngineRoot(full))
                throw new CliUsageException(
                    $"'{full}' is not an engine root (expected Niantu.slnx and src/Niantu.GameApi under it)");
            return full;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (IsEngineRoot(dir.FullName))
                return dir.FullName;
        }

        throw new CliUsageException(
            "cannot locate the engine root; pass --engine <dir> (the directory with Niantu.slnx)");
    }

    private static bool IsEngineRoot(string dir) =>
        File.Exists(Path.Combine(dir, "Niantu.slnx")) &&
        Directory.Exists(Path.Combine(dir, "src", "Niantu.GameApi"));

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

    private static string ComponentsSource(string pascal, string ns) => $@"using Niantu.Core;

namespace {ns};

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

    private static string SystemsSource(string pascal, string ns) => $@"using Niantu.Core;
using Niantu.Std2D;

namespace {ns};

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

    private static string GameSource(string id, string pascal, string ns) => $@"using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace {ns};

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

    private static string ProjectSource(string engineRef) => $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <!-- Generated by `niantu new-game` external mode in project-reference form
       (engine development): a standalone game project outside the engine
       repo (docs/migration-plan.md section 7). The ProjectReference paths
       point at the engine root; the default package form is generated
       without the project-ref flag. -->
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include=""{engineRef}/src/Niantu.GameApi/Niantu.GameApi.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.Core/Niantu.Core.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.Std2D/Niantu.Std2D.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.Cli/Niantu.Cli.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.Debug/Niantu.Debug.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.Play/Niantu.Play.csproj"" />
    <ProjectReference Include=""{engineRef}/src/Niantu.CodeGen/Niantu.CodeGen.csproj""
                      OutputItemType=""Analyzer""
                      ReferenceOutputAssembly=""false"" />
  </ItemGroup>
</Project>
";

    private static string PackageProjectSource() => $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <!-- Generated by `niantu new-game` external mode: a standalone game
       project outside the engine repo (docs/migration-plan.md section 7).
       The packages carry the engine; nuget.config pins the feed. -->
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include=""Niantu.GameApi"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.Core"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.Std2D"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.Cli"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.Debug"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.Play"" Version=""{PackageVersion}"" />
    <PackageReference Include=""Niantu.CodeGen"" Version=""{PackageVersion}"" OutputItemType=""Analyzer"" ReferenceOutputAssembly=""false"" />
  </ItemGroup>
</Project>
";

    private static string NugetConfigSource(string feed) => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <!-- Generated by `niantu new-game` external mode: the Niantu packages come
       from the pinned feed; nuget.org covers their dependencies. -->
  <packageSources>
    <clear />
    <add key=""niantu"" value=""{feed.Replace('\\', '/')}"" />
    <add key=""nuget.org"" value=""https://api.nuget.org/v3/index.json"" />
  </packageSources>
</configuration>
";

    /// <summary>The package version the engine ships: keep the generated
    /// PackageReference in lockstep with Directory.Build.props.</summary>
    private static string PackageVersion
    {
        get
        {
            var version = typeof(GameScaffold).Assembly.GetName().Version!;
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    private static string ProgramSource(string pascal) => $@"using Niantu.Cli;
using Niantu.Debug;
using Niantu.Play;
using {pascal};

// The game owns main(): the full `niantu` command surface first, the
// real-time window under `play` (SDL3; `play --headless` is the window-free
// smoke form), and the debug server (JSON-RPC on stdio, same 21-tool MCP
// surface) under `debug-server`, so debug/start binds this game by id.
if (args.Length > 0 && args[0] == ""play"")
    return PlayHost.Run(args[1..], new {pascal}Game());

if (args.Length > 0 && args[0] == ""debug-server"")
    return DebugHost.Run(args[1..], new {pascal}Game());

return CliHost.Run(args, new {pascal}Game());
";
}
