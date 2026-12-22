using Niantu.Core;

namespace Niantu.Games.Sokoban;

// Sokoban runs on an integer grid: Cell is the source of truth, Position is
// kept in sync for rendering and diagnostics. No float movement at all.

[Component("Cell")]
public struct Cell
{
    public int C;
    public int R;
}

[Component("Wall")]
public struct WallTag
{
}

[Component("Box")]
public struct BoxTag
{
}

[Component("Target")]
public struct TargetTag
{
}

[Component("SokobanPlayer")]
public struct SokobanPlayerTag
{
}
