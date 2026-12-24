using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games;

/// <summary>
/// One game: identity, initial state, system schedule and frame extraction.
/// Hosts select games through <see cref="GameRegistry"/> -- an explicit
/// registration table, never reflection, so everything stays NativeAOT-ready.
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
    /// <summary>
    /// Builds the draw list. Hosts pass their asset stores (textures from
    /// `textures/`, atlas fonts from `fonts/`) so TextureRef and TextFont
    /// entities validate and render; null keeps the flat-colour fallback.
    /// </summary>
    DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null);
    VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName);
    /// <summary>Game-specific summary fields merged into machine output.</summary>
    Dictionary<string, object?> Summary(World world);
}
