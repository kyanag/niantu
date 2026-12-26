using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace Arpg;

/// <summary>
/// ⑥ 刷宝 ARPG 小样「烬火地牢」(v3-plan M14): seeded dungeon + crowd monsters +
/// affix loot + auto-equip + town/dungeon switching + HUD state-projected minimap.
/// Playable loads (24 monsters / 24 drops) plus the on-demand §3 upper-bound wave
/// (80 monsters / 200 drops via wheel.up) for the #2 scale cross-check.
/// Determinism: fixed tick order, SimRng only, id-ordered queries, no
/// transcendentals, generated dungeon/rooms/inventory all in the snapshot.
/// </summary>
public sealed class ArpgGame : IGame
{
    public const string GameId = "niantu.games.arpg";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    public const float TileSize = 16f;
    public const int TownWidth = 20;
    public const int TownHeight = 11;
    public const int DungeonWidth = 100;
    public const int DungeonHeight = 100;
    public const float PlayerSpeed = 4f;

    public const float TownSpawnX = 32f;
    public const float TownSpawnY = 84f;

    public const int PlayableMonsters = 24;
    public const int PlayableLoot = 24;
    public const int StressMonsters = 80;
    public const int StressLoot = 200;

    // #5 minimap projection geometry (screen-space, top-right corner).
    public const float MiniX = 244f;
    public const float MiniY = 4f;
    public const float MiniSize = 72f;
    public const float MiniScale = MiniSize / (DungeonWidth * TileSize);
    public const int MiniDotSlots = StressMonsters;
    public const int MaxRooms = 9;

    private static readonly uint[] TownColors = { 0x3e5f45ffu, 0x6d4c41ffu };
    private static readonly uint[] DungeonColors = { 0x37474fffu, 0x455a64ffu };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } = new[]
    {
        "move.left", "move.right", "move.up", "move.down",
        "jump", "confirm", "cancel", "wheel.up"
    };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new ArpgMapIdCodec());
        catalog.Register(new ArpgDoorCodec());
        catalog.Register(new ArpgHeroCodec());
        catalog.Register(new ArpgMonsterCodec());
        catalog.Register(new ArpgLootCodec());
        catalog.Register(new ArpgHudCodec());
        catalog.Register(new ArpgRoomBarCodec());
        catalog.Register(new ArpgEnemyDotCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("map", ArpgMaps.Town);
        world.DeclareResource("town", BuildTown(), TilemapLayers.Codec);
        world.DeclareResource("dungeon", BuildDungeon(), TilemapLayers.Codec);
        world.DeclareResource("rooms", new ArpgRoomGrid(), ArpgRoomGrid.Codec);
        world.DeclareResource("inventory", new ArpgInventory(), ArpgInventory.Codec);
        world.DeclareResource("equipped", new ArpgEquipped(), ArpgEquipped.Codec);
        world.DeclareResource("camx", 0f);
        world.DeclareResource("camy", 0f);
        world.DeclareResource("dspawnx", 8f * TileSize);
        world.DeclareResource("dspawny", 8f * TileSize);
        world.DeclareResource("kills", 0);
        world.DeclareResource("wave", 0);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[]
        {
            "dungeon.gen", "player.move", "wave.spawn", "monster.ai", "combat.attack",
            "loot.pickup", "town.portal", "door.switch", "loot.tick", "map.visibility", "hud.project"
        };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "dungeon.gen" => new DungeonGenSystem(),
                "player.move" => new PlayerMoveSystem(),
                "wave.spawn" => new WaveSpawnSystem(),
                "monster.ai" => new MonsterAiSystem(),
                "combat.attack" => new CombatAttackSystem(),
                "loot.pickup" => new LootPickupSystem(),
                "town.portal" => new TownPortalSystem(),
                "door.switch" => new DoorSwitchSystem(),
                "loot.tick" => new LootTickSystem(),
                "map.visibility" => new MapVisibilitySystem(),
                "hud.project" => new HudProjectionSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: dungeon.gen, player.move, wave.spawn, " +
                    "monster.ai, combat.attack, loot.pickup, town.portal, door.switch, loot.tick, " +
                    "map.visibility, hud.project")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        // Spawn order is snapshot/query order; keep it stable.
        var player = world.Create();
        world.Set(player, new Name { Value = "player" });
        world.Set(player, new Position { X = TownSpawnX, Y = TownSpawnY });
        world.Set(player, new Size { W = 8f, H = 8f });
        world.Set(player, new Sprite { Color = 0xffcc44ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(player, new ArpgMapId { Id = ArpgMaps.Town });
        world.Set(player, new ArpgHero { Hp = 30, MaxHp = 30, Power = 1, GearPower = 0, AffixId = -1 });

        var vendor = world.Create();
        world.Set(vendor, new Name { Value = "vendor" });
        world.Set(vendor, new Position { X = 96f, Y = 80f });
        world.Set(vendor, new Size { W = 16f, H = 16f });
        world.Set(vendor, new Sprite { Color = 0x4fc3f7ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(vendor, new ArpgMapId { Id = ArpgMaps.Town });

        var portal = world.Create();
        world.Set(portal, new Name { Value = "portal_dungeon" });
        world.Set(portal, new Position { X = 272f, Y = 80f });
        world.Set(portal, new Size { W = 16f, H = 16f });
        world.Set(portal, new Sprite { Color = 0x7c4dffffu, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(portal, new ArpgMapId { Id = ArpgMaps.Town });
        world.Set(portal, new ArpgDoor { Target = ArpgMaps.Dungeon });

        // HUD (screen-space; hud.project sets positions relative to the camera).
        SpawnQuad(world, "hud_hpbg", 1, 4f, 4f, 48f, 6f, 0x212121ffu, 8);
        SpawnQuad(world, "hud_hp", 2, 4f, 4f, 48f, 6f, 0xe53935ffu, 9);
        SpawnText(world, "hud_label", 3, 4f, 12f, "HP 30/30");
        SpawnText(world, "hud_gear", 4, 4f, 20f, "GEAR +0 A-1");
        SpawnText(world, "hud_map", 5, 4f, 28f, "TOWN");
        SpawnText(world, "hud_kills", 6, 4f, 36f, "KILL 0");
        SpawnQuad(world, "mm_panel", 7, MiniX, MiniY, MiniSize, MiniSize, 0x111820ffu, 8);
        SpawnQuad(world, "mm_player", 8, MiniX, MiniY, 3f, 3f, 0xffee58ffu, 11);

        var sides = new[] { "top", "right", "bottom", "left" };
        for (var room = 0; room < MaxRooms; room++)
            for (var side = 0; side < 4; side++)
                SpawnQuad(world, $"mm_room_{room}_{sides[side]}", 9, MiniX, MiniY, 1f, 1f, 0x90caf9ffu, 10,
                    bar: new ArpgRoomBar { Room = room, Side = side });

        for (var slot = 0; slot < MiniDotSlots; slot++)
            SpawnQuad(world, $"mm_enemy_{slot:00}", 10, MiniX, MiniY, 2f, 2f, 0xef5350ffu, 10,
                    dot: new ArpgEnemyDot { Slot = slot });
    }

    private static void SpawnQuad(
        World world, string name, int role, float x, float y, float w, float h, uint color, int layer,
        ArpgRoomBar? bar = null, ArpgEnemyDot? dot = null)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = true, Alpha = 1f });
        world.Set(entity, new ArpgHud { Role = role });
        if (bar.HasValue) world.Set(entity, bar.Value);
        if (dot.HasValue) world.Set(entity, dot.Value);
    }

    private static void SpawnText(World world, string name, int role, float x, float y, string value)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Text { Value = value, Color = 0xffffffffu, Alpha = 1f, Scale = 1 });
        world.Set(entity, new ArpgHud { Role = role });
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null)
    {
        var dungeon = world.GetResource<int>("map") == ArpgMaps.Dungeon;
        var tiles = dungeon
            ? world.GetResource<TilemapLayers>("dungeon")
            : world.GetResource<TilemapLayers>("town");
        var colors = dungeon ? DungeonColors : TownColors;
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

    public Dictionary<string, object?> Summary(World world)
    {
        var monsters = 0;
        foreach (var _ in world.Query<ArpgMonster>())
            monsters++;
        var loot = 0;
        foreach (var _ in world.Query<ArpgLoot>())
            loot++;
        return new()
        {
            ["map"] = world.GetResource<int>("map"),
            ["monsters"] = monsters,
            ["loot"] = loot,
            ["kills"] = world.GetResource<int>("kills"),
            ["wave"] = world.GetResource<int>("wave"),
            ["inventory"] = world.GetResource<ArpgInventory>("inventory").Items.Count,
            ["equipped"] = world.GetResource<ArpgEquipped>("equipped").Item.Power
        };
    }

    private static TilemapLayers BuildTown()
    {
        // Layer 0 floor, layer 1 border wall. Fits the 320x180 viewport at camera (0,0).
        var map = new TilemapLayers(TownWidth, TownHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, true);
        for (var y = 0; y < TownHeight; y++)
        for (var x = 0; x < TownWidth; x++)
        {
            map.SetTile(0, x, y, 1);
            if (x == 0 || y == 0 || x == TownWidth - 1 || y == TownHeight - 1)
                map.SetTile(1, x, y, 1);
        }
        return map;
    }

    private static TilemapLayers BuildDungeon()
    {
        // Layer 0 floor (1 room, 2 corridor), layer 1 wall (1 solid, carved to 0 at tick 0).
        var map = new TilemapLayers(DungeonWidth, DungeonHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, true);
        return map;
    }
}
