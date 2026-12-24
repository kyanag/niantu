namespace Niantu.Games;

/// <summary>
/// The built-in game registry: a thin facade over one shared
/// <see cref="GameRegistry"/> seeded with the built-in games. Registration
/// order is fixed: the first entry is the default game every host runs
/// without an explicit selection. Explicitly registered games (external
/// games -- docs/migration-plan.md) take priority over these; hosts keep
/// resolving through this facade unchanged.
/// </summary>
public static class GameCatalog
{
    private static readonly IGame[] Games =
    {
        new DemoGameDescriptor(),
        new Breakout.BreakoutGame(),
        new Sokoban.SokobanGame(),
        new Platformer.PlatformerGame(),
        new VisualNovel.VnGame(),
    };

    private static readonly GameRegistry Registry = CreateRegistry();

    private static GameRegistry CreateRegistry()
    {
        var registry = new GameRegistry();
        registry.RegisterBuiltins(Games);
        return registry;
    }

    /// <summary>
    /// Registers an external game ahead of the built-ins. Only allowed
    /// before the first lookup (the registry freezes on resolve).
    /// </summary>
    public static void Register(IGame game) => Registry.Register(game);

    public static IGame Default => Registry.Default;

    public static IReadOnlyList<IGame> All => Registry.All;

    public static bool TryFind(string? id, out IGame game) => Registry.TryFind(id, out game);

    public static IGame Find(string id) => Registry.Find(id);
}
