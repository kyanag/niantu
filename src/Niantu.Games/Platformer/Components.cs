using Niantu.Core;

namespace Niantu.Games.Platformer;

// Platformer gameplay state on top of the general 2D components
// (Position/Size/Sprite/Velocity live in Niantu.Std2D). Struct names are
// prefixed with the game name: generated codecs (Niantu.Generated) share one
// namespace across games.

[Component("PlatformerPlayer")]
public struct PlatformerPlayer
{
    public int OnGround;   // 1 while standing on a tile or a mover
    public int JumpHeld;   // ticks jump has been held since takeoff
    public int Dead;       // 1 after death: physics and input stop
}

[Component("PlatformerSolid")]
public struct PlatformerSolid
{
}

[Component("PlatformerSpike")]
public struct PlatformerSpike
{
}

[Component("PlatformerGem")]
public struct PlatformerGem
{
}

[Component("PlatformerGoal")]
public struct PlatformerGoal
{
}

[Component("PlatformerFoe")]
public struct PlatformerFoe
{
    public float OriginX;
    public float Range;
    public float Direction;
}

[Component("PlatformerMover")]
public struct PlatformerMover
{
    public float OriginY;
    public float Range;
    public float Direction;
}
