using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Demo;

/// <summary>
/// A small fixed-scenario game used to prove the skeleton: move with actions,
/// collect RNG-placed gems, get chased/damaged by slimes, die with a causal chain.
/// General 2D behaviour comes from Niantu.Std2D; this class wires the scenario.
/// </summary>
public static class DemoGame
{
    public const string Id = "niantu.demo.slimes";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float PlayerSpeed = 2f;
    public const float SlimeSpeed = 1f;
    public const int InvulnTicks = 20;
    public const int GemSpawnInterval = 30;
    public const int MaxGems = 5;

    public static readonly IReadOnlyList<string> Actions =
        new[] { "move.left", "move.right", "move.up", "move.down" };

    public static ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        // Codecs are generated from the [Component] structs (Niantu.CodeGen).
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new HealthCodec());
        catalog.Register(new PlayerTagCodec());
        catalog.Register(new SlimeTagCodec());
        catalog.Register(new GemTagCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new TextFontCodec());
        catalog.Register(new NineSliceCodec());
        catalog.Register(new UiElementCodec());
        catalog.Register(new UiFocusCodec());
        catalog.Register(new TextureRefCodec());
        return catalog;
    }

    public static World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource<int>("score", 0);
        return world;
    }

    public static Schedule CreateSchedule() => CreateSchedule(new[]
    {
        "input.move", "gem.spawn", "slime.chase", "gem.pickup", "damage"
    });

    /// <summary>Builds a schedule from system names (scenarios select systems declaratively).</summary>
    public static Schedule CreateSchedule(IReadOnlyList<string> systems)
    {
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "input.move" => new InputMoveSystem(),
                "gem.spawn" => new GemSpawnSystem(),
                "slime.chase" => new SlimeChaseSystem(),
                "gem.pickup" => new PickupSystem(),
                "damage" => new DamageSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: input.move, gem.spawn, slime.chase, gem.pickup, damage")
            });
        }
        return schedule;
    }

    public static void Populate(World world)
    {
        var player = Spawn(world, "player", 40f, 90f, 8f, 8f, 0x4FC3F7FF, layer: 2);
        world.Set(player, new Health { Hp = 10, Max = 10, Invuln = 0 });
        world.Set(player, new PlayerTag());

        var slimeAlpha = Spawn(world, "slime.alpha", 260f, 60f, 8f, 8f, 0xE57373FF, layer: 2);
        world.Set(slimeAlpha, new SlimeTag());

        var slimeBeta = Spawn(world, "slime.beta", 260f, 120f, 8f, 8f, 0xE57373FF, layer: 2);
        world.Set(slimeBeta, new SlimeTag());

        // Deliberate demo entities for `why-not-visible`.
        Spawn(world, "ghost", 150f, 40f, 8f, 8f, 0xCCCCCCFF, layer: 2, visible: false);
        Spawn(world, "offscreen.sign", 350f, 20f, 8f, 8f, 0x81C784FF, layer: 2);
    }

    /// <summary>
    /// Reads the world and produces one immutable draw list (camera at origin).
    /// Every named entity either yields a draw command or a reason it was skipped.
    /// </summary>
    public static DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public static VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    /// <summary>Causal chain (root cause first) for the latest player death, if any.</summary>
    public static IReadOnlyList<SimEvent>? WhyDied(EventTrace trace, string target = "player") =>
        CausalChain.WhyDied(trace, target);

    /// <summary>Player hit points (0 when the player is gone).</summary>
    public static int PlayerHp(World world)
    {
        var player = world.FindByName("player");
        return !player.IsNone && world.TryGet<Health>(player, out var health) ? health.Hp : 0;
    }

    /// <summary>Game-specific summary fields merged into machine output.</summary>
    public static Dictionary<string, object?> Summary(World world) => new()
    {
        ["playerHp"] = PlayerHp(world),
        ["score"] = world.GetResource<int>("score")
    };

    /// <summary>Thin wrapper kept for the demo systems; the geometry lives in Niantu.Std2D.</summary>
    public static bool Overlaps(in Position aPosition, in Size aSize, in Position bPosition, in Size bSize) =>
        Collision.Overlaps(
            new RectF(aPosition.X, aPosition.Y, aSize.W, aSize.H),
            new RectF(bPosition.X, bPosition.Y, bSize.W, bSize.H));

    private static Entity Spawn(
        World world,
        string name,
        float x,
        float y,
        float width,
        float height,
        uint color,
        int layer,
        bool visible = true,
        float alpha = 1f)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = width, H = height });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = visible, Alpha = alpha });
        return entity;
    }
}
