using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Std2D;

namespace Niantu.Games.VisualNovel;

/// <summary>
/// "星夜灯塔", a mini visual novel (scope.md target type): typewriter dialog
/// with a speaker label and portrait, two choice points, four endings, the
/// 回看 backlog and save points. One 320x180 screen composed from the engine
/// primitives -- nine-patch dialog panel, atlas text, UiLayout choice column
/// and UiInteraction focus -- with every rule in game-side systems.
/// </summary>
public sealed class VnGame : IGame
{
    public const string GameId = "niantu.games.vn";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    /// <summary>Atlas font behind every VN string (fonts/cjk-sample).</summary>
    public const string Font = "cjk-sample";

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    /// <summary>
    /// Menu vocabulary: confirm advances/accepts, cancel backs out, backlog
    /// opens the history overlay, move.up/down steer choices. Every action is
    /// bound by ActionMap.Default (the playability contract).
    /// </summary>
    public IReadOnlyList<string> Actions { get; } =
        new[] { "confirm", "cancel", "backlog", "move.up", "move.down" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new VnStateCodec());
        catalog.Register(new VnHistoryCodec());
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
        world.DeclareResource<int>("savepoints", 0);
        world.DeclareResource<string>("ending", "");
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "vn.input", "vn.typewriter", "vn.present" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "vn.input" => new VnInputSystem(),
                "vn.typewriter" => new VnTypewriterSystem(),
                "vn.present" => new VnPresentSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: vn.input, vn.typewriter, vn.present")
            });
        }
        return schedule;
    }

    public void Populate(World world)
    {
        // VN state and the backlog ring live on data-only entities.
        var state = world.Create();
        world.Set(state, new Name { Value = "state" });
        world.Set(state, new VnState { Node = VnScript.Intro, EnteredNode = -1 });

        var history = world.Create();
        world.Set(history, new Name { Value = "history" });
        world.Set(history, new VnHistory { L1 = "", L2 = "", L3 = "", L4 = "", L5 = "", L6 = "" });

        // Stage: background texture, 小月's portrait, nine-patch dialog box.
        PlaceSprite(world, "background", 0f, 0f, ViewportWidth, ViewportHeight, 0x101028ffu, 0,
            texture: "vn-bg", sourceW: ViewportWidth, sourceH: ViewportHeight);
        PlaceSprite(world, "portrait.moon", 16f, 28f, 104f, 152f, 0xffffffffu, 2,
            texture: "vn-moon", sourceW: 104f, sourceH: 152f, visible: false);
        PlaceSprite(world, "dialog.panel", 8f, 112f, 304f, 62f, 0xffffffffu, 5,
            texture: "ui-panel", sourceW: 32f, sourceH: 32f,
            nine: new NineSlice { Left = 4f, Top = 4f, Right = 4f, Bottom = 4f });

        // Dialog text: speaker name plus the typewriter body (atlas text).
        PlaceText(world, "dialog.speaker", 20f, 118f, 0xf0d080ffu, wrap: 0);
        PlaceText(world, "dialog.body", 20f, 136f, 0xffffffffu, wrap: 280, lineSpacing: 2);
        PlaceText(world, "ending.tag", 112f, 24f, 0xf0d080ffu, wrap: 0, visible: false);

        // Choice buttons: positions come from UiLayout at choice time.
        for (var i = 1; i <= 3; i++)
        {
            PlaceSprite(world, $"choice.{i}", 176f, 36f, 120f, 18f, 0x5068a0ffu, 7, visible: false, ui: true);
            PlaceText(world, $"choice.{i}.label", 176f, 38f, 0xffffffffu, wrap: 120, align: 1, visible: false);
        }

        // Backlog overlay: nine-patch panel and the six history slots.
        PlaceSprite(world, "backlog.panel", 16f, 16f, 288f, 148f, 0xffffffffu, 10,
            texture: "ui-panel", sourceW: 32f, sourceH: 32f,
            nine: new NineSlice { Left = 4f, Top = 4f, Right = 4f, Bottom = 4f }, visible: false);
        for (var i = 1; i <= 6; i++)
            PlaceText(world, $"backlog.{i}", 30f, 26f + (i - 1) * 22f, 0xe0e0f0ffu, wrap: 260, visible: false);
    }

    private static void PlaceSprite(
        World world,
        string name,
        float x,
        float y,
        float w,
        float h,
        uint color,
        int layer,
        string? texture = null,
        float sourceW = 0f,
        float sourceH = 0f,
        NineSlice? nine = null,
        bool visible = true,
        bool ui = false)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        world.Set(entity, new Sprite { Color = color, Layer = layer, Visible = visible, Alpha = 1f });
        if (texture is not null)
            world.Set(entity, new TextureRef
            {
                Name = texture,
                SourceX = 0f,
                SourceY = 0f,
                SourceW = sourceW,
                SourceH = sourceH
            });
        if (nine is not null) world.Set(entity, nine.Value);
        if (ui) world.Set(entity, new UiElement { Interactive = 0, Disabled = 0, FocusOrder = 0 });
    }

    private static void PlaceText(
        World world,
        string name,
        float x,
        float y,
        uint color,
        int wrap,
        byte align = 0,
        int lineSpacing = 0,
        bool visible = true)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });

        // The Sprite only carries visibility (the extractor's text path gates
        // on Sprite.Visible); the colour lives on Text.
        world.Set(entity, new Sprite { Color = color, Layer = 8, Visible = visible, Alpha = 1f });
        world.Set(entity, new Text { Value = "", Color = color, Alpha = 1f, Scale = 1 });
        world.Set(entity, new TextFont { Font = Font, WrapWidth = wrap, Align = align, LineSpacing = lineSpacing });
    }

    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, textures: textures, fonts: fonts);

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world)
    {
        var node = 0;
        var mode = 0;
        if (world.FindByName("state") is var stateEntity && !stateEntity.IsNone &&
            world.TryGet<VnState>(stateEntity, out var state))
        {
            node = state.Node;
            mode = state.Mode;
        }

        return new()
        {
            ["node"] = node,
            ["mode"] = mode,
            ["ending"] = world.GetResource<string>("ending"),
            ["savepoints"] = world.GetResource<int>("savepoints")
        };
    }
}
