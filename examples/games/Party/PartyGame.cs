using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace Party;

/// <summary>
/// ④ 剧情向队伍 RPG 小样「星痕同行」(v3-plan M15): party follow formation +
/// quest-gated dialogue tree + quest state machine + semi-real-time combat +
/// typewriter / backlog. Second dialogue-heavy use case for the #3/#4 layer-2
/// promotion evaluation against ⑤ Vn. Determinism: fixed tick order, content
/// is environment, all dialogue/quest/formation state lives in components and
/// resources (snapshotted), no transcendental math.
/// </summary>
public sealed class PartyGame : IGame
{
    public const string GameId = "niantu.games.party";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;
    public const float TileSize = 16f;
    public const int MapWidth = 40;
    public const int MapHeight = 24;

    public const float StartX = 96f;
    public const float StartY = 120f;
    public const float LeaderSpeed = 4f;
    public const float FollowerSpeed = 3.5f;
    public const float FormationSpacing = 12f;

    private static readonly uint[] MapColors = { 0x3c5238ffu, 0x5d5144ffu };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } = new[]
    {
        "move.left", "move.right", "move.up", "move.down",
        "jump", "confirm", "cancel", "backlog"
    };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new TextCodec());
        catalog.Register(new PartyMemberCodec());
        catalog.Register(new PartyFoeCodec());
        catalog.Register(new PartyDialogCodec());
        catalog.Register(new PartyHistoryCodec());
        catalog.Register(new PartyViewCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("map", BuildMap(), TilemapLayers.Codec);
        world.DeclareResource("quest", new PartyQuestState { Stage = 0, Kills = 0, Goal = 3 }, PartyQuestState.Codec);
        world.DeclareResource("questStage", 0);
        world.DeclareResource("flags", new PartyFlags(), PartyFlags.Codec);
        world.DeclareResource("camx", 0f);
        world.DeclareResource("camy", 0f);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[]
        {
            "party.move", "dialog.input", "dialog.typewriter", "combat.semi", "dialog.present"
        };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "party.move" => new PartyMoveSystem(),
                "dialog.input" => new DialogInputSystem(),
                "dialog.typewriter" => new DialogTypewriterSystem(),
                "combat.semi" => new SemiRealTimeCombatSystem(),
                "dialog.present" => new DialogPresentSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: party.move, dialog.input, " +
                    "dialog.typewriter, combat.semi, dialog.present")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        SpawnMember(world, "player", StartX, StartY, 0, 24, 3, 0xffcc44ffu);
        SpawnMember(world, "ally_aria", StartX - 12f, StartY, 1, 16, 1, 0x64b5f6ffu);
        SpawnMember(world, "ally_boro", StartX - 24f, StartY, 2, 18, 1, 0x81c784ffu);

        SpawnNpc(world, "npc_elder", 112f, 96f, 0xba68c8ffu);
        SpawnNpc(world, "npc_scout", 368f, 112f, 0x4dd0e1ffu);

        SpawnFoe(world, "foe_slime_a", 432f, 120f, 0, 4);
        SpawnFoe(world, "foe_slime_b", 472f, 136f, 0, 4);
        SpawnFoe(world, "foe_guard", 520f, 112f, 1, 7);

        SpawnView(world, "dialog", 0);
        world.Set(world.FindByName("dialog"), new PartyDialog { Mode = DialogState.Closed });
        SpawnView(world, "history", 0);
        world.Set(world.FindByName("history"), new PartyHistory());

        SpawnPanel(world, "dialog_panel", 4f, 112f, 312f, 64f, 0x111b2cffu, 8, false);
        SpawnPanel(world, "backlog_panel", 4f, 8f, 312f, 128f, 0x0d1524ffu, 9, false);
        SpawnText(world, "dialog_speaker", 8f, 114f, "", 10);
        SpawnText(world, "dialog_body", 8f, 124f, "", 10);
        for (var i = 1; i <= 3; i++)
        {
            SpawnPanel(world, $"choice_{i}", 196f, 114f + (i - 1) * 18f, 116f, 16f, 0x5068a0ffu, 10, false);
            SpawnText(world, $"choice_{i}_label", 198f, 115f + (i - 1) * 18f, "", 11);
        }
        for (var i = 1; i <= 6; i++)
            SpawnText(world, $"backlog_{i}", 8f, 12f + (i - 1) * 20f, "", 10);
        SpawnText(world, "hud_hp", 4f, 4f, "HP 24/24", 10);
        SpawnText(world, "hud_quest", 4f, 12f, "QUEST: NONE", 10);
        SpawnText(world, "hud_party", 4f, 20f, "PARTY 16 18", 10);
    }

    private static void SpawnMember(
        World world, string name, float x, float y, int role, int maxHp, int atk, uint color)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 8f, H = 8f });
        world.Set(entity, new Sprite { Color = color, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(entity, new PartyMember
        {
            Hp = maxHp, MaxHp = maxHp, Atk = atk, Role = role, DirX = 1f, DirY = 0f, AttackIn = 0
        });
    }

    private static void SpawnNpc(World world, string name, float x, float y, uint color)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 16f, H = 16f });
        world.Set(entity, new Sprite { Color = color, Layer = 2, Visible = true, Alpha = 1f });
    }

    private static void SpawnFoe(World world, string name, float x, float y, int role, int hp)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 8f, H = 8f });
        world.Set(entity, new Sprite
        {
            Color = role == 1 ? 0xff7043ffu : 0xef5350ffu, Layer = 2, Visible = true, Alpha = 1f
        });
        world.Set(entity, new PartyFoe { Hp = hp, MaxHp = hp, Role = role, AttackIn = 45 });
    }

    private static void SpawnView(World world, string name, int role)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new PartyView { Role = role });
    }

    private static void SpawnPanel(
        World world, string name, float x, float y, float w, float h, uint color, int layer, bool visible)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = visible, Alpha = 1f });
        world.Set(entity, new PartyView { Role = 1 });
    }

    private static void SpawnText(World world, string name, float x, float y, string value, int layer)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Text { Value = value, Color = 0xffffffffu, Alpha = 1f, Scale = 1 });
        world.Set(entity, new Sprite { Color = 0xffffffffu, Layer = layer, Visible = true, Alpha = 1f });
        world.Set(entity, new PartyView { Role = 2 });
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null)
    {
        var tiles = world.GetResource<TilemapLayers>("map");
        var layers = new List<TilemapRenderLayer>(tiles.LayerCount);
        for (var i = 0; i < tiles.LayerCount; i++)
            layers.Add(new TilemapRenderLayer(tiles.Layer(i), tileset: null, orientations: null, color: MapColors[i]));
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
        var quest = world.GetResource<PartyQuestState>("quest");
        return new()
        {
            ["questStage"] = quest.Stage,
            ["questKills"] = quest.Kills,
            ["dialogMode"] = DialogState.Entity(world).IsNone
                ? -1
                : world.Get<PartyDialog>(DialogState.Entity(world)).Mode,
            ["flags"] = world.GetResource<PartyFlags>("flags").Items.Count
        };
    }

    private static TilemapLayers BuildMap()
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
        // Ruins pillars (layer 1 solid), away from the main corridor at y=7..9.
        foreach (var px in new[] { 20, 28, 36 })
        foreach (var py in new[] { 3, 15 })
        for (var dy = 0; dy < 2; dy++)
        for (var dx = 0; dx < 2; dx++)
            map.SetTile(1, px + dx, py + dy, 1);
        return map;
    }
}
