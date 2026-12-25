using Niantu.Abstractions;

namespace Niantu.Std2D;

/// <summary>Circle in logical pixels (same coordinate space as RectF).</summary>
public readonly record struct CircleF(float X, float Y, float Radius);

/// <summary>
/// Deterministic 2D collision primitives: pure functions over shapes, no
/// hidden tolerances. Push vectors are the minimal translation that moves the
/// FIRST argument out of the second; ties break on the X axis so the same
/// inputs always produce the same output on every platform.
/// </summary>
public static class Collision
{
    /// <summary>Overlap test (no resolution).</summary>
    public static bool Overlaps(in RectF a, in RectF b) => a.Intersects(b);

    /// <summary>Minimal push that moves <paramref name="a"/> out of <paramref name="b"/>.</summary>
    public static bool AabbAabb(in RectF a, in RectF b, out float pushX, out float pushY)
    {
        var overlapX = MathF.Min(a.Right, b.Right) - MathF.Max(a.X, b.X);
        var overlapY = MathF.Min(a.Bottom, b.Bottom) - MathF.Max(a.Y, b.Y);
        if (overlapX <= 0f || overlapY <= 0f)
        {
            pushX = 0f;
            pushY = 0f;
            return false;
        }

        // Equal overlaps resolve on X first (deterministic tie-break).
        if (overlapX <= overlapY)
        {
            pushX = a.X < b.X ? -overlapX : overlapX;
            pushY = 0f;
        }
        else
        {
            pushX = 0f;
            pushY = a.Y < b.Y ? -overlapY : overlapY;
        }
        return true;
    }

    /// <summary>Minimal push that moves the rect out of the circle.</summary>
    public static bool AabbCircle(in RectF rect, in CircleF circle, out float pushX, out float pushY)
    {
        var closestX = Math.Clamp(circle.X, rect.X, rect.Right);
        var closestY = Math.Clamp(circle.Y, rect.Y, rect.Bottom);
        var dx = closestX - circle.X;
        var dy = closestY - circle.Y;
        var distanceSquared = dx * dx + dy * dy;

        if (distanceSquared >= circle.Radius * circle.Radius)
        {
            pushX = 0f;
            pushY = 0f;
            return false;
        }

        if (distanceSquared <= 1e-12f)
        {
            // Centre on or inside the rect (closest point is the centre):
            // escape over the nearest edge, then the radius.
            EscapeInside(rect, circle, out pushX, out pushY);
            return true;
        }

        var distance = MathF.Sqrt(distanceSquared);
        var penetration = circle.Radius - distance;
        pushX = dx / distance * penetration;
        pushY = dy / distance * penetration;
        return true;
    }

    /// <summary>Minimal push that moves <paramref name="a"/> out of <paramref name="b"/>.</summary>
    public static bool CircleCircle(in CircleF a, in CircleF b, out float pushX, out float pushY)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var radii = a.Radius + b.Radius;
        var distanceSquared = dx * dx + dy * dy;
        if (distanceSquared >= radii * radii)
        {
            pushX = 0f;
            pushY = 0f;
            return false;
        }

        if (distanceSquared < 1e-12f)
        {
            // Concentric circles: deterministic fallback direction.
            pushX = -radii;
            pushY = 0f;
            return true;
        }

        var distance = MathF.Sqrt(distanceSquared);
        var scale = (radii - distance) / distance;
        pushX = -dx * scale;
        pushY = -dy * scale;
        return true;
    }

    /// <summary>
    /// Minimal single-axis push that moves the rect out of the overlapping
    /// solid tiles (non-zero tiles). Resolves the common cases exactly; for
    /// L-shaped multi-tile corners run it per axis inside movement code.
    /// </summary>
    public static bool AabbTilemap(in RectF rect, TilemapData tiles, out float pushX, out float pushY)
    {
        var escapeLeft = 0f;
        var escapeRight = 0f;
        var escapeUp = 0f;
        var escapeDown = 0f;
        var hit = false;

        foreach (var (tileX, tileY) in tiles.OverlappingTiles(rect))
        {
            if (!tiles.SolidAt(tileX, tileY)) continue;
            hit = true;
            var tile = tiles.TileRect(tileX, tileY);
            escapeLeft = MathF.Max(escapeLeft, tile.Right - rect.X);
            escapeRight = MathF.Max(escapeRight, rect.Right - tile.X);
            escapeUp = MathF.Max(escapeUp, tile.Bottom - rect.Y);
            escapeDown = MathF.Max(escapeDown, rect.Bottom - tile.Y);
        }

        if (!hit)
        {
            pushX = 0f;
            pushY = 0f;
            return false;
        }

        ResolveEscapes(escapeLeft, escapeRight, escapeUp, escapeDown, out pushX, out pushY);
        return true;
    }

    /// <summary>
    /// Minimal single-axis push that moves the rect out of the overlapping
    /// solid tiles of a multi-layer stack. Only layers with collision on count
    /// as solid; the push is computed over their union, so one layer with
    /// collision on behaves exactly like the single-layer overload.
    /// </summary>
    public static bool AabbTilemap(in RectF rect, TilemapLayers tiles, out float pushX, out float pushY)
    {
        var escapeLeft = 0f;
        var escapeRight = 0f;
        var escapeUp = 0f;
        var escapeDown = 0f;
        var hit = false;

        foreach (var (tileX, tileY) in tiles.OverlappingTiles(rect))
        {
            if (!tiles.SolidAt(tileX, tileY)) continue;
            hit = true;
            var tile = tiles.TileRect(tileX, tileY);
            escapeLeft = MathF.Max(escapeLeft, tile.Right - rect.X);
            escapeRight = MathF.Max(escapeRight, rect.Right - tile.X);
            escapeUp = MathF.Max(escapeUp, tile.Bottom - rect.Y);
            escapeDown = MathF.Max(escapeDown, rect.Bottom - tile.Y);
        }

        if (!hit)
        {
            pushX = 0f;
            pushY = 0f;
            return false;
        }

        ResolveEscapes(escapeLeft, escapeRight, escapeUp, escapeDown, out pushX, out pushY);
        return true;
    }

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

    /// <summary>Choose the smallest escape; ties break on X (deterministic).</summary>
    private static void ResolveEscapes(
        float escapeLeft, float escapeRight, float escapeUp, float escapeDown,
        out float pushX, out float pushY)
    {
        var best = escapeLeft;
        pushX = -escapeLeft;
        pushY = 0f;
        if (escapeRight < best)
        {
            best = escapeRight;
            pushX = escapeRight;
            pushY = 0f;
        }
        if (escapeUp < best)
        {
            best = escapeUp;
            pushX = 0f;
            pushY = -escapeUp;
        }
        if (escapeDown < best)
        {
            pushX = 0f;
            pushY = escapeDown;
        }
    }

    private static void EscapeInside(in RectF rect, in CircleF circle, out float pushX, out float pushY)
    {
        // Distances from the circle centre to each edge; escape over the
        // nearest one, plus the radius. Ties break +X, -X, +Y, -Y.
        var right = circle.X - rect.X + circle.Radius;
        var left = rect.Right - circle.X + circle.Radius;
        var down = circle.Y - rect.Y + circle.Radius;
        var up = rect.Bottom - circle.Y + circle.Radius;

        var best = right;
        pushX = right;
        pushY = 0f;
        if (left < best)
        {
            best = left;
            pushX = -left;
            pushY = 0f;
        }
        if (down < best)
        {
            best = down;
            pushX = 0f;
            pushY = down;
        }
        if (up < best)
        {
            pushX = 0f;
            pushY = -up;
        }
    }
}
