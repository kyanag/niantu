using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace ExternalGame;

// One game component on top of the general 2D components. The [Component]
// attribute drives the codec generator (Niantu.CodeGen, referenced as an
// analyzer): DotCodec is generated into Niantu.Generated.

[Component("Dot")]
public struct Dot
{
}

/// <summary>Counts ticks into a resource; proves the schedule runs.</summary>
public sealed class CounterSystem : ISystem
{
    public string Name => "example.counter";

    public void Tick(World world, TickContext ctx) =>
        world.SetResource("ticks", world.GetResource<int>("ticks") + 1);
}

/// <summary>
/// Kills the player at tick 120 with a contact/damage/died causal chain, so
/// `debug/why-died` and the crash bundle have a real death to explain.
/// </summary>
public sealed class DeathSystem : ISystem
{
    public string Name => "example.death";

    public void Tick(World world, TickContext ctx)
    {
        if (ctx.Tick != 120) return;
        var contact = ctx.Emit("contact", "player", new Dictionary<string, string> { ["with"] = "the void" });
        var damage = ctx.Emit("damage", "player", null, contact);
        ctx.Emit("died", "player", null, damage);
    }
}

/// <summary>
/// Minimal external game (docs/migration-plan.md slice 5): one component, two
/// systems, one entity that dies on a fixed tick. Implemented against the
/// contract layer only (Niantu.GameApi); authoring it needs no reference to
/// the built-in game catalog.
/// </summary>
public sealed class MinimalGame : IGame
{
    public const string GameId = "example.minimal";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } = Array.Empty<string>();

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new DotCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource<int>("ticks", 0);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "example.counter", "example.death" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "example.counter" => new CounterSystem(),
                "example.death" => new DeathSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: example.counter, example.death")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        var player = world.Create();
        world.Set(player, new Name { Value = "player" });
        world.Set(player, new Position { X = 156f, Y = 86f });
        world.Set(player, new Size { W = 8f, H = 8f });
        world.Set(player, new Sprite { Color = 0xffcc44ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(player, new Dot());
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world) => new()
    {
        ["ticks"] = world.GetResource<int>("ticks"),
        ["dots"] = world.Query<Dot>().Count()
    };
}
