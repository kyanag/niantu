namespace Niantu.Games;

/// <summary>
/// The game registration table hosts resolve games from. Explicitly
/// registered games (external games registered from the host entry point)
/// sit in front of the built-in section, so a single-game external project
/// runs its own game without --game. Registration semantics
/// (docs/migration-plan.md §6): duplicate ids fail fast within a section, an
/// explicitly registered game shadows its built-in twin (the migration
/// state where an external game runs with the same id while its built-in
/// copy still ships with the host entry), registration order is priority,
/// and the first resolve freezes the table -- runtime registration can
/// never drift a running host.
/// </summary>
public sealed class GameRegistry
{
    private readonly List<IGame> _explicit = new();
    private readonly List<IGame> _builtins = new();
    private bool _builtinsSeeded;
    private IGame[]? _resolved;

    /// <summary>
    /// Registers an external game ahead of the built-in games (first
    /// registered = default). Only allowed before the first resolve.
    /// </summary>
    public void Register(IGame game)
    {
        EnsureMutable();
        Add(_explicit, game);
    }

    /// <summary>
    /// Seeds the built-in section behind the explicitly registered games.
    /// Call once, early; only allowed before the first resolve.
    /// </summary>
    public void RegisterBuiltins(params IGame[] games)
    {
        EnsureMutable();
        if (_builtinsSeeded)
            throw new InvalidOperationException("built-in games are already registered");
        _builtinsSeeded = true;
        foreach (var game in games) Add(_builtins, game);
    }

    /// <summary>All registered games: explicit (registration order) then built-ins.</summary>
    public IReadOnlyList<IGame> All => Resolved();

    /// <summary>The first registered game -- what hosts run without --game.</summary>
    public IGame Default => Resolved() is { Length: > 0 } all
        ? all[0]
        : throw new InvalidOperationException("no games registered");

    public bool TryFind(string? id, out IGame game)
    {
        foreach (var candidate in Resolved())
        {
            if (string.Equals(candidate.Id, id, StringComparison.Ordinal))
            {
                game = candidate;
                return true;
            }
        }
        game = null!;
        return false;
    }

    public IGame Find(string id) =>
        TryFind(id, out var game)
            ? game
            : throw new KeyNotFoundException(
                $"unknown game '{id}'; known games: {string.Join(", ", Resolved().Select(g => g.Id))}");

    private IGame[] Resolved()
    {
        if (_resolved is not null) return _resolved;

        // Explicit games shadow their built-in twins: during a migration the
        // external version of a game being moved out of the repo runs with
        // the same id while the built-in copy still ships with the host
        // entry. The explicit version is the one hosts resolve (registration
        // order is priority), so the twin never reaches the table.
        var all = new List<IGame>(_explicit.Count + _builtins.Count);
        all.AddRange(_explicit);
        foreach (var game in _builtins)
        {
            var shadowed = false;
            foreach (var candidate in _explicit)
                if (string.Equals(candidate.Id, game.Id, StringComparison.Ordinal))
                    shadowed = true;
            if (!shadowed) all.Add(game);
        }
        return _resolved = all.ToArray();
    }

    private void EnsureMutable()
    {
        if (_resolved is not null)
            throw new InvalidOperationException(
                "game registry is frozen: games must be registered before the first lookup");
    }

    private void Add(List<IGame> section, IGame game)
    {
        if (game is null) throw new ArgumentNullException(nameof(game));
        if (string.IsNullOrEmpty(game.Id))
            throw new ArgumentException("game id must be non-empty", nameof(game));
        foreach (var candidate in section)
            if (string.Equals(candidate.Id, game.Id, StringComparison.Ordinal))
                throw new InvalidOperationException($"game '{game.Id}' is already registered");
        section.Add(game);
    }
}
