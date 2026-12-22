using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games;

/// <summary>
/// One built-in game: identity, initial state, system schedule and frame
/// extraction. Hosts select games through <see cref="GameCatalog"/> -- a
/// static table, never reflection, so everything stays NativeAOT-ready.
/// </summary>
public interface IGame
{
    string Id { get; }
    int ViewportWidth { get; }
    int ViewportHeight { get; }
    /// <summary>Actions the game reads from the input state.</summary>
    IReadOnlyList<string> Actions { get; }
    ComponentCatalog CreateCatalog();
    World CreateWorld();
    /// <summary>Builds a schedule; null selects the game's default system list.</summary>
    Schedule CreateSchedule(IReadOnlyList<string>? systems = null);
    void Populate(World world);
    DrawList ExtractFrame(World world);
    VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName);
    /// <summary>Game-specific summary fields merged into machine output.</summary>
    Dictionary<string, object?> Summary(World world);
}
