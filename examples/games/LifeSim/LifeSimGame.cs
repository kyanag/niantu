using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace LifeSim;

/// <summary>
/// ① 生活模拟小样「晴坪农场」(v3-plan M16): farming loop (till -> sow -> water ->
/// harvest -> sell) + day cycle + three-map world (farm / town / mine) with
/// per-map state retention. Third user of the map-switch convention (#1);
/// crop quality rolls through SimRng, all generated state lives in components
/// and resources (snapshotted), fixed tick order, no transcendental math.
/// </summary>
public sealed class LifeSimGame : IGame
{
    public const string GameId = "niantu.games.lifesim";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float TileSize = 16f;
    public const int MapWidth = 40;
    public const int MapHeight = 24;
    public const int DayLength = 120;
    public const float PlayerSpeed = 4f;
    public const float ToolReach = 24f;
    public const int SproutTicks = 8;
    public const int MatureTicks = 20;
    public const int SeedPrice = 5;
    public const int CropBasePrice = 10;
    public const int OrePrice = 8;
    public const int PlotCount = 12;
    public const int OreCount = 6;

    private static readonly uint[][] MapColors =
    {
        new[] { 0x3c5238ffu, 0x6d4c32ffu }, // farm: meadow + barn
        new[] { 0x5d5144ffu, 0x8d6e63ffu }, // town: square + houses
        new[] { 0x2c2d3affu, 0x546e7affu }  // mine: stone + pillars
    };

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
        catalog.Register(new LifeMapIdCodec());
        catalog.Register(new LifePlotCodec());
        catalog.Register(new LifeOreCodec());
        catalog.Register(new LifePortalCodec());
        catalog.Register(new LifeShopCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("farm", BuildFarm(), TilemapLayers.Codec);
        world.DeclareResource("town", BuildTown(), TilemapLayers.Codec);
        world.DeclareResource("mine", BuildMine(), TilemapLayers.Codec);
        world.DeclareResource("map", LifeMaps.Farm);
        world.DeclareResource("day", 1);
        world.DeclareResource("dayTick", 0);
        world.DeclareResource("energy", 100);
        world.DeclareResource("gold", 20);
        world.DeclareResource("seeds", 2);
        world.DeclareResource("harvest", 0);
        world.DeclareResource("qualityBonus", 0);
        world.DeclareResource("ore", 0);
        world.DeclareResource("rng", new SimRng(0x51a7eUL), new LifeRngCodec());
        world.DeclareResource("positions", new LifePositions(), LifePositions.Codec);
        world.DeclareResource("camx", 0f);
        world.DeclareResource("camy", 0f);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[]
        {
            "player.move", "portal.switch", "farm.tool", "town.interact",
            "day.cycle", "crop.grow", "camera.follow", "map.visibility", "hud.sync"
        };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "player.move" => new PlayerMoveSystem(),
                "portal.switch" => new PortalSwitchSystem(),
                "farm.tool" => new FarmToolSystem(),
                "town.interact" => new InteractSystem(),
                "day.cycle" => new DayCycleSystem(),
                "crop.grow" => new CropGrowSystem(),
                "camera.follow" => new CameraFollowSystem(),
                "map.visibility" => new MapVisibilitySystem(),
                "hud.sync" => new HudSyncSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: player.move, portal.switch, " +
                    "farm.tool, town.interact, day.cycle, crop.grow, camera.follow, " +
                    "map.visibility, hud.sync")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        const float farmSpawnX = 80f;
        const float farmSpawnY = 96f;
        SpawnPlayer(world, farmSpawnX, farmSpawnY);
        var positions = world.GetResource<LifePositions>("positions");
        positions.X[LifeMaps.Farm] = farmSpawnX;
        positions.Y[LifeMaps.Farm] = farmSpawnY;
        positions.X[LifeMaps.Town] = 40f;
        positions.Y[LifeMaps.Town] = 96f;
        positions.X[LifeMaps.Mine] = 40f;
        positions.Y[LifeMaps.Mine] = 96f;
        world.SetResource("positions", positions);

        // 3x4 farm plots at tiles (4..7, 8..11).
        for (var row = 0; row < 4; row++)
        for (var col = 0; col < 3; col++)
        {
            var index = row * 3 + col;
            var entity = world.Create();
            world.Set(entity, new Name { Value = "plot_" + index });
            world.Set(entity, new Position { X = (4 + col) * TileSize + 4f, Y = (8 + row) * TileSize + 4f });
            world.Set(entity, new Size { W = 8f, H = 8f });
            world.Set(entity, new Sprite { Color = 0x66bb6affu, Layer = 1, Visible = true, Alpha = 1f });
            world.Set(entity, new LifeMapId { Id = LifeMaps.Farm });
            world.Set(entity, new LifePlot { Stage = 0 });
        }

        // Portals: farm <-> town <-> mine, each with a target map-local spawn
        // offset away from the destination door (anti-pingpong).
        AddPortal(world, "portal_farm_to_town", LifeMaps.Farm, 36f, 10f,
            LifeMaps.Town, 40f, 96f, 0x4dd0e1ffu);
        AddPortal(world, "portal_town_to_farm", LifeMaps.Town, 1f, 10f,
            LifeMaps.Farm, 548f, 96f, 0x4dd0e1ffu);
        AddPortal(world, "portal_town_to_mine", LifeMaps.Town, 36f, 10f,
            LifeMaps.Mine, 40f, 96f, 0xba68c8ffu);
        AddPortal(world, "portal_mine_to_town", LifeMaps.Mine, 1f, 10f,
            LifeMaps.Town, 548f, 96f, 0xba68c8ffu);

        AddShop(world, "shop_bin", LifeMaps.Town, 10f, 10f, 0, 0xffb74dffu);
        AddShop(world, "shop_seed", LifeMaps.Town, 14f, 10f, 1, 0x81c784ffu);

        var oreTiles = new[] { (8, 8), (10, 8), (12, 8), (8, 12), (10, 12), (12, 12) };
        for (var i = 0; i < oreTiles.Length; i++)
        {
            var entity = world.Create();
            world.Set(entity, new Name { Value = "ore_" + i });
            world.Set(entity, new Position { X = oreTiles[i].Item1 * TileSize + 4f, Y = oreTiles[i].Item2 * TileSize + 4f });
            world.Set(entity, new Size { W = 8f, H = 8f });
            world.Set(entity, new Sprite { Color = 0x90a4aeffu, Layer = 1, Visible = true, Alpha = 1f });
            world.Set(entity, new LifeMapId { Id = LifeMaps.Mine });
            world.Set(entity, new LifeOre { Hp = 2, MaxHp = 2 });
        }

        SpawnHud(world, "hud_day", 4f, 4f);
        SpawnHud(world, "hud_status", 4f, 12f);
        SpawnHud(world, "hud_hint", 4f, 20f);
    }

    private static void SpawnPlayer(World world, float x, float y)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = "player" });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 8f, H = 8f });
        world.Set(entity, new Sprite { Color = 0xffcc44ffu, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(entity, new LifeMapId { Id = LifeMaps.Farm });
    }

    private static void AddPortal(
        World world, string name, int sourceMap, float tileX, float tileY,
        int target, float spawnX, float spawnY, uint color)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = tileX * TileSize, Y = tileY * TileSize });
        world.Set(entity, new Size { W = TileSize, H = TileSize });
        world.Set(entity, new Sprite { Color = color, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(entity, new LifeMapId { Id = sourceMap });
        world.Set(entity, new LifePortal { Target = target, SpawnX = spawnX, SpawnY = spawnY });
    }

    private static void AddShop(
        World world, string name, int map, float tileX, float tileY, int kind, uint color)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = tileX * TileSize, Y = tileY * TileSize });
        world.Set(entity, new Size { W = TileSize, H = TileSize });
        world.Set(entity, new Sprite { Color = color, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(entity, new LifeMapId { Id = map });
        world.Set(entity, new LifeShop { Kind = kind });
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
        var tiles = LifeMaps.Current(world);
        var colors = MapColors[world.GetResource<int>("map")];
        var layers = new List<TilemapRenderLayer>(tiles.LayerCount);
        for (var i = 0; i < tiles.LayerCount; i++)
            layers.Add(new TilemapRenderLayer(tiles.Layer(i), tileset: null, orientations: null, color: colors[i]));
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
        ["map"] = world.GetResource<int>("map"),
        ["day"] = world.GetResource<int>("day"),
        ["dayTick"] = world.GetResource<int>("dayTick"),
        ["energy"] = world.GetResource<int>("energy"),
        ["gold"] = world.GetResource<int>("gold"),
        ["seeds"] = world.GetResource<int>("seeds"),
        ["harvest"] = world.GetResource<int>("harvest"),
        ["qualityBonus"] = world.GetResource<int>("qualityBonus"),
        ["ore"] = world.GetResource<int>("ore")
    };

    private static TilemapLayers BuildFarm() => BuildBase(barn: true, buildings: false, pillars: false);

    private static TilemapLayers BuildTown() => BuildBase(barn: false, buildings: true, pillars: false);

    private static TilemapLayers BuildMine() => BuildBase(barn: false, buildings: false, pillars: true);

    private static TilemapLayers BuildBase(bool barn, bool buildings, bool pillars)
    {
        var map = new TilemapLayers(MapWidth, MapHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, true);
        for (var y = 0; y < MapHeight; y++)
        for (var x = 0; x < MapWidth; x++)
        {
            map.SetTile(0, x, y, 1);
            if (x == 0 || y == 0 || x == MapWidth - 1 || y == MapHeight - 1)
                map.SetTile(1, x, y, 1);
        }
        if (barn)
            for (var y = 4; y <= 5; y++)
            for (var x = 13; x <= 16; x++)
                map.SetTile(1, x, y, 1);
        if (buildings)
            for (var y = 6; y <= 8; y++)
            {
                for (var x = 8; x <= 11; x++) map.SetTile(1, x, y, 1);
                for (var x = 13; x <= 16; x++) map.SetTile(1, x, y, 1);
            }
        if (pillars)
            foreach (var (px, py) in new[] { (16, 6), (21, 13), (27, 7) })
            for (var dy = 0; dy < 2; dy++)
            for (var dx = 0; dx < 2; dx++)
                map.SetTile(1, px + dx, py + dy, 1);
        return map;
    }
}
