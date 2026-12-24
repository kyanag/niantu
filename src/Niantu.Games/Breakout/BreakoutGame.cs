using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Games.Breakout;

/// <summary>
/// A small action game: steer the paddle, bounce the ball, clear the brick
/// wall. Fixed-step, no RNG -- every run with the same inputs is the same run.
/// </summary>
public sealed class BreakoutGame : IGame
{
    public const string GameId = "niantu.games.breakout";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float PaddleSpeed = 3f;
    public const float BallSpeed = 2f;
    public const float BallStartX = 157f;
    public const float BallStartY = 120f;
    public const int BrickColumns = 8;
    public const int BrickRows = 4;
    public const float BrickWidth = 36f;
    public const float BrickHeight = 10f;
    public const float BrickGap = 2f;
    public const float BrickOriginX = 14f;
    public const float BrickOriginY = 24f;

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } = new[] { "move.left", "move.right" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new VelocityCodec());
        catalog.Register(new PaddleTagCodec());
        catalog.Register(new BallTagCodec());
        catalog.Register(new BrickTagCodec());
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
        world.DeclareResource<int>("lives", 3);
        world.DeclareResource<int>("cleared", 0);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "paddle.move", "ball.move", "ball.bounce" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "paddle.move" => new PaddleMoveSystem(),
                "ball.move" => new BallMoveSystem(),
                "ball.bounce" => new BallBounceSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: paddle.move, ball.move, ball.bounce")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        var paddle = world.Create();
        world.Set(paddle, new Name { Value = "paddle" });
        world.Set(paddle, new Position { X = 140f, Y = 164f });
        world.Set(paddle, new Size { W = 40f, H = 6f });
        world.Set(paddle, new Sprite { Color = 0x4FC3F7FF, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(paddle, new PaddleTag());

        var ball = world.Create();
        world.Set(ball, new Name { Value = "ball" });
        world.Set(ball, new Position { X = BallStartX, Y = BallStartY });
        world.Set(ball, new Size { W = 6f, H = 6f });
        world.Set(ball, new Sprite { Color = 0xFFD24AFF, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(ball, new Velocity { X = BallSpeed, Y = -BallSpeed });
        world.Set(ball, new BallTag());

        var rowColors = new uint[] { 0xE57373FF, 0xFFB74DFF, 0xFFF176FF, 0x81C784FF };
        for (var row = 0; row < BrickRows; row++)
        {
            for (var column = 0; column < BrickColumns; column++)
            {
                var brick = world.Create();
                world.Set(brick, new Name { Value = $"brick.{row}.{column}" });
                world.Set(brick, new Position
                {
                    X = BrickOriginX + column * (BrickWidth + BrickGap),
                    Y = BrickOriginY + row * (BrickHeight + BrickGap)
                });
                world.Set(brick, new Size { W = BrickWidth, H = BrickHeight });
                world.Set(brick, new Sprite { Color = rowColors[row], Layer = 1, Visible = true, Alpha = 1f });
                world.Set(brick, new BrickTag { Hp = row == 0 ? 2 : 1 });
            }
        }
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world)
    {
        var bricksLeft = 0;
        foreach (var brick in world.Query<BrickTag>())
        {
            if (world.TryGet<BrickTag>(brick, out var tag) && tag.Hp > 0) bricksLeft++;
        }
        return new Dictionary<string, object?>
        {
            ["score"] = world.GetResource<int>("score"),
            ["lives"] = world.GetResource<int>("lives"),
            ["bricksLeft"] = bricksLeft
        };
    }

    internal static bool Overlaps(in Position aPosition, in Size aSize, in Position bPosition, in Size bSize) =>
        Collision.Overlaps(
            new RectF(aPosition.X, aPosition.Y, aSize.W, aSize.H),
            new RectF(bPosition.X, bPosition.Y, bSize.W, bSize.H));
}
