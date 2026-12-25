using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Demo;

// Game-specific components. The general 2D components (Position, Size,
// Sprite, Velocity, Camera, Animator) live in Niantu.Std2D and are re-exported
// here for the systems; everything below is demo gameplay state.

[Component("Health")]
public struct Health
{
    public int Hp;
    public int Max;
    public int Invuln;
}

[Component("Player")]
public struct PlayerTag
{
}

[Component("Slime")]
public struct SlimeTag
{
}

[Component("Gem")]
public struct GemTag
{
}
