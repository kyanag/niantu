using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Demo;
using Niantu.Std2D;

namespace Niantu.Games;

/// <summary>Adapts the original demo game (Niantu.Demo) to the game registry.</summary>
public sealed class DemoGameDescriptor : IGame
{
    public string Id => DemoGame.Id;
    public int ViewportWidth => DemoGame.ViewportWidth;
    public int ViewportHeight => DemoGame.ViewportHeight;
    public IReadOnlyList<string> Actions => DemoGame.Actions;
    public ComponentCatalog CreateCatalog() => DemoGame.CreateCatalog();
    public World CreateWorld() => DemoGame.CreateWorld();
    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null) =>
        systems is null ? DemoGame.CreateSchedule() : DemoGame.CreateSchedule(systems);
    public void Populate(World world) => DemoGame.Populate(world);
    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null) =>
        DemoGame.ExtractFrame(world, textures, fonts);
    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        DemoGame.DiagnoseVisibility(world, frame, entityName);
    public Dictionary<string, object?> Summary(World world) => DemoGame.Summary(world);
}
