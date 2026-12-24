namespace Niantu.Games;

/// <summary>
/// The built-in games the stock hosts (niantu / niantu-play / niantu-debug)
/// seed into <see cref="GameCatalog"/> at startup. Registration order is
/// fixed: the first entry is the default game every host runs without an
/// explicit selection. In-repo scaffold mode (niantu new-game) inserts its
/// registration row into this array; external projects never touch it
/// (docs/migration-plan.md §7).
/// </summary>
public static class Builtins
{
    public static readonly IGame[] Games =
    {
        new DemoGameDescriptor(),
        new Breakout.BreakoutGame(),
        new Sokoban.SokobanGame(),
        new Platformer.PlatformerGame(),
        new VisualNovel.VnGame(),
    };
}
