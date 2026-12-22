using Niantu.Core;

namespace Niantu.Games.Breakout;

// Breakout gameplay state on top of the general 2D components
// (Position/Size/Sprite/Velocity live in Niantu.Std2D).

[Component("Paddle")]
public struct PaddleTag
{
}

[Component("Ball")]
public struct BallTag
{
}

[Component("Brick")]
public struct BrickTag
{
    public int Hp;
}
