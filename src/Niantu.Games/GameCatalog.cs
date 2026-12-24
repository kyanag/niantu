namespace Niantu.Games;

/// <summary>
/// The built-in game registry. Registration order is fixed: the first entry
/// is the default game every host runs without an explicit selection.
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

    public static IGame Default => Games[0];

    public static IReadOnlyList<IGame> All => Games;

    public static bool TryFind(string? id, out IGame game)
    {
        foreach (var candidate in Games)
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

    public static IGame Find(string id) =>
        TryFind(id, out var game)
            ? game
            : throw new KeyNotFoundException(
                $"unknown game '{id}'; built-in games: {string.Join(", ", Games.Select(g => g.Id))}");
}
