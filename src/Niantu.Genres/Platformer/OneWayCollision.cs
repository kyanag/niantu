using Niantu.Abstractions;
using Niantu.Std2D;

namespace Niantu.Genres.Platformer;

/// <summary>
/// One-way platform collision semantics (platformer convention): pure
/// functions over shapes, same push contract as <see cref="Collision"/>
/// (the push moves the FIRST argument out of the second, up is negative),
/// with no hidden tolerances.
/// </summary>
public static class PlatformerCollision
{
    /// <summary>
    /// One-way platform landing: minimal upward push that rests the rider on
    /// the platform's top face. Classic rules -- a rising rider (velocityY &lt; 0)
    /// passes through entirely, and a rider whose nearest vertical exit is
    /// downward (deep overlap, e.g. approaching from below) also passes; only
    /// the falling/resting rider whose upward exit is the shorter one lands.
    /// Ties land on top (deterministic). Never blocks horizontally.
    /// </summary>
    public static bool OneWayLand(in RectF rider, in RectF platform, float riderVelocityY, out float pushY)
    {
        pushY = 0f;
        if (riderVelocityY < 0f) return false;
        var overlapX = MathF.Min(rider.Right, platform.Right) - MathF.Max(rider.X, platform.X);
        var overlapY = MathF.Min(rider.Bottom, platform.Bottom) - MathF.Max(rider.Y, platform.Y);
        if (overlapX <= 0f || overlapY <= 0f) return false;

        // Nearest-face guard: land only when the upward exit (feet to the
        // platform top) is no longer than the downward one. A rider mostly
        // below the platform top is inside it from underneath -- pass through.
        var exitUp = rider.Bottom - platform.Y;
        var exitDown = platform.Bottom - rider.Y;
        if (exitUp > exitDown) return false;

        pushY = -exitUp;
        return true;
    }
}
