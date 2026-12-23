using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// Play modes for the <c>Tween*</c> components. Stored as a byte field so the
/// generated codecs stay on primitive types.
/// </summary>
public static class TweenMode
{
    /// <summary>Run once, clamp at the target and set Finished.</summary>
    public const byte Once = 0;

    /// <summary>Restart from the beginning whenever the duration elapses.</summary>
    public const byte Loop = 1;

    /// <summary>Ping-pong: forward then backward, forever.</summary>
    public const byte Yoyo = 2;
}

/// <summary>
/// The easing whitelist. Every curve uses only the deterministic math surface
/// (integer ops, + - * /, Sqrt, Min/Max/Clamp/Floor/Abs); sine-based easings
/// (Elastic) are deliberately absent because platform transcendentals are
/// forbidden in simulation code (design §3.1, enforced by the math contract test).
/// <see cref="Apply"/> returns exactly 0 at t=0 and exactly 1 at t=1 for every
/// easing, so endpoints never drift.
/// </summary>
public static class TweenEase
{
    public const byte Linear = 0;
    public const byte Smoothstep = 1;
    public const byte QuadIn = 2;
    public const byte QuadOut = 3;
    public const byte QuadInOut = 4;
    public const byte CubicIn = 5;
    public const byte CubicOut = 6;
    public const byte CubicInOut = 7;

    /// <summary>Overshoots the target slightly before settling (polynomial).</summary>
    public const byte BackOut = 8;

    /// <summary>Bouncing settle (piecewise polynomial).</summary>
    public const byte BounceOut = 9;

    /// <summary>One past the last easing id.</summary>
    public const byte Count = 10;

    /// <summary>Applies an easing to normalized progress t in [0, 1].</summary>
    public static float Apply(byte easing, float t)
    {
        t = SimMath.Clamp(t, 0f, 1f);
        switch (easing)
        {
            case Linear:
                return t;
            case Smoothstep:
                return t * t * (3f - 2f * t);
            case QuadIn:
                return t * t;
            case QuadOut:
            {
                var u = 1f - t;
                return 1f - u * u;
            }
            case QuadInOut:
                return t < 0.5f
                    ? 2f * t * t
                    : 1f - 2f * (1f - t) * (1f - t);
            case CubicIn:
                return t * t * t;
            case CubicOut:
            {
                var u = 1f - t;
                return 1f - u * u * u;
            }
            case CubicInOut:
                return t < 0.5f
                    ? 4f * t * t * t
                    : 1f - 4f * (1f - t) * (1f - t) * (1f - t);
            case BackOut:
            {
                // 1 + c3*(t-1)^3 + c1*(t-1)^2 with the classic c1 = 1.70158.
                var u = t - 1f;
                const float c1 = 1.70158f;
                const float c3 = c1 + 1f;
                return 1f + c3 * u * u * u + c1 * u * u;
            }
            case BounceOut:
            {
                const float n1 = 7.5625f;
                const float d1 = 2.75f;
                if (t < 1f / d1) return n1 * t * t;
                if (t < 2f / d1)
                {
                    var u = t - 1.5f / d1;
                    return n1 * u * u + 0.75f;
                }
                if (t < 2.5f / d1)
                {
                    var u = t - 2.25f / d1;
                    return n1 * u * u + 0.9375f;
                }
                {
                    var u = t - 2.625f / d1;
                    return n1 * u * u + 0.984375f;
                }
            }
            default:
                throw new GameQueryException(
                    $"unknown tween easing {easing}; known easings: 0..{Count - 1} (see TweenEase)");
        }
    }
}

/// <summary>
/// Tween progression math shared by <see cref="TweenSystem"/>. Stateless and
/// deterministic: only integer arithmetic and + - * / on floats.
/// </summary>
internal static class TweenMath
{
    /// <summary>
    /// The value one channel should hold at the given elapsed tick count.
    /// Elapsed counts every tick since the tween was set; the first
    /// <see cref="TweenX.Delay"/> ticks hold the start value.
    /// Finished is set only for <see cref="TweenMode.Once"/> when the duration
    /// has fully elapsed (the value snaps to the target exactly).
    /// </summary>
    public static float StepValue(
        float from, float to, int elapsed, int delay, int duration, byte easing, byte mode,
        out bool finished)
    {
        var t = StepT(elapsed, delay, duration, mode, out finished);
        return finished ? to : from + (to - from) * TweenEase.Apply(easing, t);
    }

    /// <summary>
    /// The value one colour channel should hold: the four 0xRRGGBBAA bytes
    /// lerp independently through the same easing (rounded to whole bytes).
    /// </summary>
    public static uint StepColor(
        uint from, uint to, int elapsed, int delay, int duration, byte easing, byte mode,
        out bool finished)
    {
        var t = StepT(elapsed, delay, duration, mode, out finished);
        if (finished) return to;

        var eased = TweenEase.Apply(easing, t);
        var r = LerpByte((int)(from >> 24), (int)(to >> 24), eased);
        var g = LerpByte((int)((from >> 16) & 0xFF), (int)((to >> 16) & 0xFF), eased);
        var b = LerpByte((int)((from >> 8) & 0xFF), (int)((to >> 8) & 0xFF), eased);
        var a = LerpByte((int)(from & 0xFF), (int)(to & 0xFF), eased);
        return ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | (uint)a;
    }

    /// <summary>
    /// Normalized progress at the given elapsed tick count: 0 during the
    /// delay, 1 when a Once tween is done (or the duration is degenerate).
    /// </summary>
    public static float StepT(int elapsed, int delay, int duration, byte mode, out bool finished)
    {
        finished = false;

        var effective = elapsed - delay;
        if (effective <= 0) return 0f;

        // A degenerate duration completes immediately, whatever the mode.
        if (duration <= 0)
        {
            finished = true;
            return 1f;
        }

        switch (mode)
        {
            case TweenMode.Loop:
                return effective % duration / (float)duration;
            case TweenMode.Yoyo:
            {
                var span = 2 * duration;
                var phase = effective % span;
                return phase <= duration
                    ? phase / (float)duration
                    : (span - phase) / (float)duration;
            }
            case TweenMode.Once:
                if (effective >= duration)
                {
                    finished = true;
                    return 1f;
                }
                return effective / (float)duration;
            default:
                throw new GameQueryException(
                    $"unknown tween mode {mode}; known modes: 0 (once), 1 (loop), 2 (yoyo)");
        }
    }

    private static int LerpByte(int from, int to, float t) =>
        (int)MathF.Round(from + (to - from) * t);
}

/// <summary>
/// Convenience setters for the <c>Tween*</c> components (Cocos-style MoveTo /
/// FadeTo / SizeTo). Each channel reads its "from" value from the component it
/// animates, so retargeting mid-flight starts from the current value.
/// Parallel tweens are just several channels set at once: MoveTo + FadeTo on
/// the same entity both run in the same tick.
/// </summary>
public static class Tweens
{
    /// <summary>Tweens <see cref="Position.X"/> and <see cref="Position.Y"/> to the target.</summary>
    public static void MoveTo(
        World world, Entity entity, float x, float y, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        Validate(easing, mode);
        var position = Require<Position>(world, entity, nameof(Position));
        world.Set(entity, new TweenX
        {
            From = position.X, To = x, Duration = durationTicks, Delay = delayTicks, Easing = easing, Mode = mode
        });
        world.Set(entity, new TweenY
        {
            From = position.Y, To = y, Duration = durationTicks, Delay = delayTicks, Easing = easing, Mode = mode
        });
    }

    /// <summary>Tweens <see cref="Position"/> by a delta from its current value.</summary>
    public static void MoveBy(
        World world, Entity entity, float dx, float dy, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        var position = Require<Position>(world, entity, nameof(Position));
        MoveTo(world, entity, position.X + dx, position.Y + dy, durationTicks, easing, delayTicks, mode);
    }

    /// <summary>Tweens <see cref="Sprite.Alpha"/> to the target (the applied value is clamped to 0..1).</summary>
    public static void FadeTo(
        World world, Entity entity, float alpha, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        Validate(easing, mode);
        var sprite = Require<Sprite>(world, entity, nameof(Sprite));
        world.Set(entity, new TweenAlpha
        {
            From = sprite.Alpha, To = alpha, Duration = durationTicks, Delay = delayTicks, Easing = easing, Mode = mode
        });
    }

    /// <summary>Tweens <see cref="Size.W"/> and <see cref="Size.H"/> to the target.</summary>
    public static void SizeTo(
        World world, Entity entity, float w, float h, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        Validate(easing, mode);
        var size = Require<Size>(world, entity, nameof(Size));
        world.Set(entity, new TweenW
        {
            From = size.W, To = w, Duration = durationTicks, Delay = delayTicks, Easing = easing, Mode = mode
        });
        world.Set(entity, new TweenH
        {
            From = size.H, To = h, Duration = durationTicks, Delay = delayTicks, Easing = easing, Mode = mode
        });
    }

    /// <summary>
    /// Tweens <see cref="Rotation.Degrees"/> to the target. Plain value lerp:
    /// continuous spins pass <c>To = From + 360</c> (one turn) rather than
    /// relying on angle wrapping.
    /// </summary>
    public static void SpinTo(
        World world, Entity entity, float degrees, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        Validate(easing, mode);
        var rotation = Require<Rotation>(world, entity, nameof(Rotation));
        world.Set(entity, new TweenRotation
        {
            From = rotation.Degrees, To = degrees, Duration = durationTicks, Delay = delayTicks,
            Easing = easing, Mode = mode
        });
    }

    /// <summary>Tweens <see cref="Rotation.Degrees"/> by a delta from its current value (e.g. +360 spins one turn).</summary>
    public static void SpinBy(
        World world, Entity entity, float deltaDegrees, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        var rotation = Require<Rotation>(world, entity, nameof(Rotation));
        SpinTo(world, entity, rotation.Degrees + deltaDegrees, durationTicks, easing, delayTicks, mode);
    }

    /// <summary>Tweens <see cref="Sprite.Color"/> (0xRRGGBBAA) to the target; byte channels lerp independently.</summary>
    public static void ColorTo(
        World world, Entity entity, uint color, int durationTicks,
        byte easing = TweenEase.Linear, int delayTicks = 0, byte mode = TweenMode.Once)
    {
        Validate(easing, mode);
        var sprite = Require<Sprite>(world, entity, nameof(Sprite));
        world.Set(entity, new TweenColor
        {
            From = sprite.Color, To = color, Duration = durationTicks, Delay = delayTicks,
            Easing = easing, Mode = mode
        });
    }

    /// <summary>Removes every tween channel from the entity (mid-flight tweens stop).</summary>
    public static void Stop(World world, Entity entity)
    {
        // Safe on worlds that register only some channels: remove what exists.
        if (world.Catalog.FindByName(nameof(TweenX)) is not null) world.Remove<TweenX>(entity);
        if (world.Catalog.FindByName(nameof(TweenY)) is not null) world.Remove<TweenY>(entity);
        if (world.Catalog.FindByName(nameof(TweenW)) is not null) world.Remove<TweenW>(entity);
        if (world.Catalog.FindByName(nameof(TweenH)) is not null) world.Remove<TweenH>(entity);
        if (world.Catalog.FindByName(nameof(TweenAlpha)) is not null) world.Remove<TweenAlpha>(entity);
        if (world.Catalog.FindByName(nameof(TweenColor)) is not null) world.Remove<TweenColor>(entity);
        if (world.Catalog.FindByName(nameof(TweenRotation)) is not null) world.Remove<TweenRotation>(entity);
    }

    private static void Validate(byte easing, byte mode)
    {
        if (easing >= TweenEase.Count)
            throw new GameQueryException(
                $"unknown tween easing {easing}; known easings: 0..{TweenEase.Count - 1} (see TweenEase)");
        if (mode > TweenMode.Yoyo)
            throw new GameQueryException(
                $"unknown tween mode {mode}; known modes: 0 (once), 1 (loop), 2 (yoyo)");
    }

    private static T Require<T>(World world, Entity entity, string component) where T : struct
    {
        if (!world.TryGet<T>(entity, out var value))
            throw new GameQueryException(
                $"entity {entity} has no {component} component; the tween target needs one");
        return value;
    }
}
