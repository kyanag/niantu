using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Games.Sokoban;

/// <summary>
/// A small puzzle game: push every box onto a target. Integer grid, no RNG,
/// no float movement -- the shortest solution is reproducible tick for tick.
/// </summary>
public sealed class SokobanGame : IGame
{
    public const string GameId = "niantu.games.sokoban";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float CellSize = 16f;
    public const float OriginX = 72f;
    public const float OriginY = 24f;

    /// <summary>Hold-to-walk cadence: one grid step per press, then one step
    /// per this many ticks while the action stays held (15 = 0.25s at 60tps).</summary>
    public const int StepRepeatTicks = 15;

    /// <summary>Built-in level: # wall, . target, $ box, @ player, space floor.</summary>
    public static readonly string[] Level =
    {
        "###########",
        "#         #",
        "#  .   .  #",
        "#         #",
        "#  $   $  #",
        "#    @    #",
        "#         #",
        "###########"
    };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } =
        new[] { "move.left", "move.right", "move.up", "move.down" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new CellCodec());
        catalog.Register(new WallTagCodec());
        catalog.Register(new BoxTagCodec());
        catalog.Register(new TargetTagCodec());
        catalog.Register(new SokobanPlayerTagCodec());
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
        world.DeclareResource<int>("moves", 0);
        world.DeclareResource<int>("solved", 0);
        world.DeclareResource<int>("stepCooldown", 0);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "player.step", "win.check" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "player.step" => new PlayerStepSystem(),
                "win.check" => new WinCheckSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: player.step, win.check")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        for (var row = 0; row < Level.Length; row++)
        {
            var line = Level[row];
            for (var column = 0; column < line.Length; column++)
            {
                switch (line[column])
                {
                    case '#':
                        Spawn(world, $"wall.{column}.{row}", column, row, 0x9E9E9EFF, layer: 1, wall: true);
                        break;
                    case '.':
                        Spawn(world, $"target.{column}.{row}", column, row, 0x81C784FF, layer: 0, target: true);
                        break;
                    case '$':
                        Spawn(world, $"box.{column}.{row}", column, row, 0xA1887FFF, layer: 2, box: true);
                        break;
                    case '@':
                        Spawn(world, "player", column, row, 0x4FC3F7FF, layer: 3, player: true);
                        break;
                }
            }
        }
    }

    private static void Spawn(
        World world,
        string name,
        int column,
        int row,
        uint color,
        int layer,
        bool wall = false,
        bool box = false,
        bool target = false,
        bool player = false)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Cell { C = column, R = row });
        world.Set(entity, new Position
        {
            X = OriginX + column * CellSize,
            Y = OriginY + row * CellSize
        });
        world.Set(entity, new Size { W = CellSize, H = CellSize });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = true, Alpha = 1f });
        if (wall) world.Set(entity, new WallTag());
        if (box) world.Set(entity, new BoxTag());
        if (target) world.Set(entity, new TargetTag());
        if (player) world.Set(entity, new SokobanPlayerTag());
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world) => new()
    {
        ["moves"] = world.GetResource<int>("moves"),
        ["solved"] = world.GetResource<int>("solved"),
        ["boxesOnTargets"] = CountBoxesOnTargets(world)
    };

    internal static int CountBoxesOnTargets(World world)
    {
        var count = 0;
        foreach (var box in world.Query<BoxTag>())
        {
            if (!world.TryGet<Cell>(box, out var boxCell)) continue;
            foreach (var target in world.Query<TargetTag>())
            {
                if (world.TryGet<Cell>(target, out var targetCell) &&
                    targetCell.C == boxCell.C && targetCell.R == boxCell.R)
                {
                    count++;
                    break;
                }
            }
        }
        return count;
    }
}
