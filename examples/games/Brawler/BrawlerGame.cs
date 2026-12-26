using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace Brawler;

/// <summary>
/// ② 横版清版动作小样「铁巷拳影」(v3-plan M17): lane pseudo-depth with YSort
/// occlusion, 3-hit melee combo with hitstop, dash/guard, force-scrolling street
/// camera and 3 waves of SimRng-spawned enemies. Fixed tick order, all generated
/// state in components/resources (snapshotted), no transcendental math.
/// </summary>
public sealed class BrawlerGame : IGame
{
    public const string GameId = "niantu.games.brawler";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float TileSize = 16f;
    public const int MapWidth = 40;
    public const int MapHeight = 12;
    public const int PlayerMaxHp = 100;

    private static readonly uint[] StreetColors = { 0x383a4affu, 0x5c4a3cffu };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } = new[]
    {
        "move.left", "move.right", "move.up", "move.down",
        "jump", "confirm", "cancel"
    };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new YSortCodec());
        catalog.Register(new BrawlerFighterCodec());
        catalog.Register(new BrawlerPropCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("street", BuildStreet(), TilemapLayers.Codec);
        world.DeclareResource("rng", new SimRng(0xb2a71eUL), new BrawlerRngCodec());
        world.DeclareResource("wave", 0);
        world.DeclareResource("waveDelay", 0);
        world.DeclareResource("stage", 0); // 0 = fighting, 1 = clear, 2 = defeat
        world.DeclareResource("hitstop", 0);
        world.DeclareResource("dash", 0);
        world.DeclareResource("dashCooldown", 0);
        world.DeclareResource("swingId", 0);
        world.DeclareResource("combo", 0);
        world.DeclareResource("comboHits", 0);
        world.DeclareResource("score", 0);
        world.DeclareResource("kills", 0);
        world.DeclareResource("playerHp", PlayerMaxHp);
        world.DeclareResource("enemiesAlive", 0);
        world.DeclareResource("camx", 0f);
        world.DeclareResource("camy", 0f);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[]
        {
            "hitstop.tick", "player.control", "enemy.ai",
            "combat.resolve", "wave.spawn", "camera.follow", "hud.sync"
        };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "hitstop.tick" => new HitstopSystem(),
                "player.control" => new PlayerControlSystem(),
                "enemy.ai" => new EnemyAiSystem(),
                "combat.resolve" => new CombatResolveSystem(),
                "wave.spawn" => new WaveSpawnSystem(),
                "camera.follow" => new CameraFollowSystem(),
                "hud.sync" => new HudSyncSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: hitstop.tick, player.control, " +
                    "enemy.ai, combat.resolve, wave.spawn, camera.follow, hud.sync")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        SpawnPlayer(world);
        // Scenery on the fighters' Layer 3 with YSort so walking behind/in front
        // of a lamp post changes the draw order by feet Y (pseudo-depth proof).
        AddProp(world, "prop.post_0", 250f, 98f, 8f, 30f, 0, 0xffcc80ffu);
        AddProp(world, "prop.post_1", 470f, 98f, 8f, 30f, 0, 0xffcc80ffu);
        AddProp(world, "prop.crate_0", 330f, 136f, 14f, 14f, 1, 0x8d6e63ffu);
        AddProp(world, "prop.crate_1", 540f, 136f, 14f, 14f, 1, 0x8d6e63ffu);

        SpawnHud(world, "hud_hp", 4f, 4f);
        SpawnHud(world, "hud_combo", 4f, 12f);
        SpawnHud(world, "hud_hint", 4f, 20f);
    }

    private static void SpawnPlayer(World world)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = "player" });
        world.Set(entity, new Position { X = 48f, Y = BrawlerRules.LaneFeet1 - 14f });
        world.Set(entity, new Size { W = 10f, H = 14f });
        world.Set(entity, new Sprite { Color = 0x4fc3f7ffu, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(entity, new YSort { Mode = 0 });
        world.Set(entity, new BrawlerFighter
        {
            Hp = PlayerMaxHp,
            MaxHp = PlayerMaxHp,
            Team = 0,
            Kind = 0,
            Facing = 1,
            Speed = BrawlerRules.PlayerSpeedX,
            Damage = 0
        });
    }

    private static void AddProp(
        World world, string name, float x, float y, float w, float h, int kind, uint color)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        world.Set(entity, new Sprite { Color = color, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(entity, new YSort { Mode = 0 });
        world.Set(entity, new BrawlerProp { Kind = kind });
    }

    private static void SpawnHud(World world, string name, float x, float y)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Text { Value = "", Color = 0xffffffffu, Alpha = 1f, Scale = 1 });
        world.Set(entity, new Sprite { Color = 0xffffffffu, Layer = 10, Visible = true, Alpha = 1f });
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null)
    {
        var tiles = world.GetResource<TilemapLayers>("street");
        var layers = new List<TilemapRenderLayer>(tiles.LayerCount);
        for (var i = 0; i < tiles.LayerCount; i++)
            layers.Add(new TilemapRenderLayer(tiles.Layer(i), tileset: null, orientations: null, color: StreetColors[i]));
        var camera = new Camera
        {
            X = world.GetResource<float>("camx"),
            Y = world.GetResource<float>("camy")
        };
        return FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, camera, layers, textures, fonts);
    }

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world) => new()
    {
        ["wave"] = world.GetResource<int>("wave"),
        ["stage"] = world.GetResource<int>("stage"),
        ["hitstop"] = world.GetResource<int>("hitstop"),
        ["combo"] = world.GetResource<int>("combo"),
        ["comboHits"] = world.GetResource<int>("comboHits"),
        ["score"] = world.GetResource<int>("score"),
        ["kills"] = world.GetResource<int>("kills"),
        ["playerHp"] = world.GetResource<int>("playerHp"),
        ["enemiesAlive"] = world.GetResource<int>("enemiesAlive")
    };

    /// <summary>640x180 street: sidewalk band (lane 0..2) + curb/wall rows, no blocking obstacles in the lane band.</summary>
    private static TilemapLayers BuildStreet()
    {
        var map = new TilemapLayers(MapWidth, MapHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, false);
        for (var y = 0; y < MapHeight; y++)
        for (var x = 0; x < MapWidth; x++)
        {
            map.SetTile(0, x, y, 1);
            if (y <= 4 || y == 11 || x == 0 || x == MapWidth - 1)
                map.SetTile(1, x, y, 1); // wall + curb decoration (non-colliding)
        }
        return map;
    }
}
