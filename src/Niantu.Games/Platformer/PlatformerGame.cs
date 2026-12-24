using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Games.Platformer;

/// <summary>
/// A mini platformer (scope.md target type): run, jump with variable height,
/// ride movers, dodge foes and spikes, collect gems, reach the flag. One
/// screen of 16px tiles; fixed-tick deterministic physics (design 3.1).
/// </summary>
public sealed class PlatformerGame : IGame
{
    public const string GameId = "niantu.games.platformer";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float TileSize = 16f;

    // Feel constants: the tuning surface for creative eval tasks. Full jump
    // rises ~3 tiles, a tap ~2; air time ~30 ticks covers ~3 tile gaps.
    public const float MoveSpeed = 2f;
    public const float JumpImpulse = -5.5f;
    public const float Gravity = 0.5f;
    public const float JumpHoldGravity = 0.25f;
    public const int MaxJumpHold = 10;
    public const float TerminalVelocity = 9f;

    /// <summary>
    /// Level: # wall, ^ spike, @ spawn, G gem, F flag, M vertical mover
    /// (+-2 tiles), P patrolling foe (+-2 tiles). Playfield is 20x11 tiles.
    /// Route: left elevator to the top-left gem, spike hop, pit hop (picks
    /// the mid-air gem), right elevator past the foe to the top-right gem,
    /// drop onto the flag platform. Movers sit beside platforms, never under
    /// them (a rising mover must not clip riders into walls).
    /// </summary>
    public static readonly string[] Level =
    {
        "####################",
        "#..................#",
        "#...G..........G...#",
        "#..####.......###..#",
        "#...............F..#",
        "#.####.........#####",
        "#M...........M.....#",
        "#......G.......P...#",
        "#.........##.......#",
        "#@..^..............#",
        "#######..###########"
    };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } =
        new[] { "move.left", "move.right", "jump" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new PlatformerPlayerCodec());
        catalog.Register(new PlatformerSolidCodec());
        catalog.Register(new PlatformerSpikeCodec());
        catalog.Register(new PlatformerGemCodec());
        catalog.Register(new PlatformerGoalCodec());
        catalog.Register(new PlatformerFoeCodec());
        catalog.Register(new PlatformerMoverCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new TextFontCodec());
        catalog.Register(new NineSliceCodec());
        catalog.Register(new UiElementCodec());
        catalog.Register(new UiFocusCodec());
        catalog.Register(new TextureRefCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource<int>("score", 0);
        world.DeclareResource<int>("solved", 0);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "input.move", "actors", "physics", "interact" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "input.move" => new PlatformerInputSystem(),
                "actors" => new PlatformerActorSystem(),
                "physics" => new PlatformerPhysicsSystem(),
                "interact" => new PlatformerInteractSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: input.move, actors, physics, interact")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        var movers = 0;
        var foes = 0;
        for (var row = 0; row < Level.Length; row++)
        {
            var line = Level[row];
            for (var col = 0; col < line.Length; col++)
            {
                var x = col * TileSize;
                var y = row * TileSize;
                switch (line[col])
                {
                    case '#':
                        Place(world, $"wall.{col}.{row}", x, y, TileSize, TileSize, 0x3a4a5affu, 1, solid: true);
                        break;
                    case '^':
                        Place(world, $"spike.{col}.{row}", x, y + 8f, TileSize, 8f, 0xc04040ffu, 2, spike: true);
                        break;
                    case '@':
                        Place(world, "player", x + 2f, y + 2f, 12f, 14f, 0xf0e040ffu, 3, player: true);
                        break;
                    case 'G':
                        Place(world, $"gem.{col}.{row}", x + 4f, y + 4f, 8f, 8f, 0x40c0f0ffu, 2, gem: true);
                        break;
                    case 'F':
                        Place(world, "flag", x + 2f, y, 12f, 16f, 0x40f080ffu, 2, goal: true);
                        break;
                    case 'M':
                        movers++;
                        Place(world, $"mover.{movers}", x, y + 8f, TileSize, 8f, 0x9060c0ffu, 2,
                            mover: true, moverOriginY: y + 8f);
                        break;
                    case 'P':
                        foes++;
                        Place(world, $"foe.{foes}", x + 2f, y + 4f, 12f, 12f, 0xe06030ffu, 3,
                            foe: true, foeOriginX: x + 2f);
                        break;
                }
            }
        }
    }

    private static void Place(
        World world,
        string name,
        float x,
        float y,
        float w,
        float h,
        uint color,
        int layer,
        bool solid = false,
        bool spike = false,
        bool player = false,
        bool gem = false,
        bool goal = false,
        bool foe = false,
        bool mover = false,
        float moverOriginY = 0f,
        float foeOriginX = 0f)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = true, Alpha = 1f });
        if (solid) world.Set(entity, new PlatformerSolid());
        if (spike) world.Set(entity, new PlatformerSpike());
        if (gem) world.Set(entity, new PlatformerGem());
        if (goal) world.Set(entity, new PlatformerGoal());
        if (player)
        {
            world.Set(entity, new PlatformerPlayer());
            world.Set(entity, new Velocity());
        }
        if (foe) world.Set(entity, new PlatformerFoe { OriginX = foeOriginX, Range = 32f, Direction = 1f });
        if (mover) world.Set(entity, new PlatformerMover { OriginY = moverOriginY, Range = 32f, Direction = -1f });
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world) => new()
    {
        ["score"] = world.GetResource<int>("score"),
        ["solved"] = world.GetResource<int>("solved")
    };
}
