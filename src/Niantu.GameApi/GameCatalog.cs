namespace Niantu.Games;

/// <summary>
/// The game catalog hosts resolve games from: a thin facade over one shared
/// <see cref="GameRegistry"/>. Explicitly registered games (external games
/// registered from the host entry point) sit in front of the built-in
/// section, which the stock hosts seed themselves via
/// <see cref="RegisterBuiltins"/>. The first entry is the default game every
/// host runs without an explicit selection. This contract assembly knows no
/// built-in games (docs/migration-plan.md §7): an external game's exe only
/// ever carries its own game.
/// </summary>
public static class GameCatalog
{
    private static readonly GameRegistry Registry = new();

    /// <summary>
    /// Seeds the built-in games behind the explicitly registered ones. Only
    /// allowed before the first lookup (the registry freezes on resolve).
    /// </summary>
    public static void RegisterBuiltins(params IGame[] games) => Registry.RegisterBuiltins(games);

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
