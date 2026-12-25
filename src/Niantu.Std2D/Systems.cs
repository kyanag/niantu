using System.Globalization;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// Applies <see cref="Velocity"/> to <see cref="Position"/> every tick.
/// Games that need collision response can run Collision/AabbTilemap resolution
/// right after this system; the library keeps movement and resolution separate.
/// </summary>
public sealed class MovementSystem : ISystem
{
    public string Name => "movement";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<Velocity>())
        {
            if (!world.TryGet<Position>(entity, out var position)) continue;

            var velocity = world.Get<Velocity>(entity);
            position.X += velocity.X;
            position.Y += velocity.Y;
            world.Set(entity, position);
        }
    }
}

/// <summary>
/// Advances <see cref="Animator"/> frames at a fixed number of ticks per frame.
/// Emits `animation.frame` whenever the frame changes and `animation.finished`
/// (source = entity name) when a non-looping animation reaches its last frame.
/// </summary>
public sealed class AnimationSystem : ISystem
{
    public string Name => "animation";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<Animator>())
        {
            var animator = world.Get<Animator>(entity);
            if (animator.Finished || animator.FrameCount <= 0 || animator.TicksPerFrame <= 0) continue;

            animator.Elapsed++;
            if (animator.Elapsed < animator.TicksPerFrame)
            {
                world.Set(entity, animator);
                continue;
            }

            animator.Elapsed = 0;
            animator.Frame++;
            var name = world.TryGet<Name>(entity, out var entityName) ? entityName.Value : entity.ToString();

            if (animator.Frame >= animator.FrameCount)
            {
                if (animator.Loop)
                {
                    animator.Frame = 0;
                }
                else
                {
                    animator.Frame = animator.FrameCount - 1;
                    animator.Finished = true;
                    ctx.Emit("animation.finished", name, new Dictionary<string, string>
                    {
                        ["frames"] = animator.FrameCount.ToString(CultureInfo.InvariantCulture)
                    });
                }
            }

            if (!animator.Finished)
            {
                ctx.Emit("animation.frame", name, new Dictionary<string, string>
                {
                    ["frame"] = animator.Frame.ToString(CultureInfo.InvariantCulture)
                });
            }

            world.Set(entity, animator);
        }
    }
}

/// <summary>
/// Moves particles by their <see cref="Velocity"/>, ticks their lifetime and
/// destroys them when it runs out. Deterministic: entities are visited in id
/// order and expiry is resolved after the pass.
/// </summary>
public sealed class ParticleSystem : ISystem
{
    public string Name => "particles";

    public void Tick(World world, TickContext ctx)
    {
        var expired = new List<Entity>();
        foreach (var entity in world.Query<Particle>())
        {
            var particle = world.Get<Particle>(entity);

            if (world.TryGet<Position>(entity, out var position) &&
                world.TryGet<Velocity>(entity, out var velocity))
            {
                position.X += velocity.X;
                position.Y += velocity.Y;
                world.Set(entity, position);
            }

            particle.Life--;
            if (particle.Life <= 0) expired.Add(entity);
            else world.Set(entity, particle);
        }

        foreach (var entity in expired) world.Destroy(entity);
    }
}

/// <summary>
/// Advances the <c>Tween*</c> channel components and writes the animated
/// components (<see cref="Position"/>, <see cref="Size"/>, <see cref="Sprite"/>.Alpha,
/// <see cref="Rotation"/>.Degrees).
/// Deterministic: entities are visited in id order and the progression uses
/// only the deterministic math surface. A finished Once tween emits
/// `tween.finished` (source = entity name) like AnimationSystem does.
/// One tween per channel per entity; parallel tweens are several channels.
/// Do not combine TweenX/TweenY with <see cref="Velocity"/> on the same entity:
/// both write Position and the tween overwrites the velocity result.
/// </summary>
public sealed class TweenSystem : ISystem
{
    public string Name => "tween";

    public void Tick(World world, TickContext ctx)
    {
        // Channels are opt-in: only worlds that register a Tween* component
        // take that path, so a game that only fades needs just TweenAlpha.
        if (world.Catalog.FindByName(nameof(TweenX)) is not null) TickX(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenY)) is not null) TickY(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenW)) is not null) TickW(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenH)) is not null) TickH(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenAlpha)) is not null) TickAlpha(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenColor)) is not null) TickColor(world, ctx);
        if (world.Catalog.FindByName(nameof(TweenRotation)) is not null) TickRotation(world, ctx);
    }

    private static void TickX(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenX>())
        {
            var tween = world.Get<TweenX>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Position>(entity, out var position))
            {
                position.X = value;
                world.Set(entity, position);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "x", tween.To);
        }
    }

    private static void TickY(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenY>())
        {
            var tween = world.Get<TweenY>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Position>(entity, out var position))
            {
                position.Y = value;
                world.Set(entity, position);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "y", tween.To);
        }
    }

    private static void TickW(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenW>())
        {
            var tween = world.Get<TweenW>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Size>(entity, out var size))
            {
                size.W = value;
                world.Set(entity, size);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "w", tween.To);
        }
    }

    private static void TickH(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenH>())
        {
            var tween = world.Get<TweenH>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Size>(entity, out var size))
            {
                size.H = value;
                world.Set(entity, size);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "h", tween.To);
        }
    }

    private static void TickAlpha(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenAlpha>())
        {
            var tween = world.Get<TweenAlpha>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Sprite>(entity, out var sprite))
            {
                sprite.Alpha = SimMath.Clamp(value, 0f, 1f);
                world.Set(entity, sprite);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "alpha", tween.To);
        }
    }

    private static void TickRotation(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenRotation>())
        {
            var tween = world.Get<TweenRotation>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepValue(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Rotation>(entity, out var rotation))
            {
                rotation.Degrees = value;
                world.Set(entity, rotation);
            }
            world.Set(entity, tween);
            if (tween.Finished) EmitFinished(world, ctx, entity, "rotation", tween.To);
        }
    }

    private static void TickColor(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<TweenColor>())
        {
            var tween = world.Get<TweenColor>(entity);
            if (tween.Finished) continue;
            tween.Elapsed++;
            var value = TweenMath.StepColor(
                tween.From, tween.To, tween.Elapsed, tween.Delay, tween.Duration,
                tween.Easing, tween.Mode, out tween.Finished);
            if (world.TryGet<Sprite>(entity, out var sprite))
            {
                sprite.Color = value;
                world.Set(entity, sprite);
            }
            world.Set(entity, tween);
            if (tween.Finished)
                EmitFinished(world, ctx, entity, "color",
                    "0x" + tween.To.ToString("X8", CultureInfo.InvariantCulture));
        }
    }

    private static void EmitFinished(World world, TickContext ctx, Entity entity, string channel, float to) =>
        EmitFinished(world, ctx, entity, channel, to.ToString(CultureInfo.InvariantCulture));

    private static void EmitFinished(World world, TickContext ctx, Entity entity, string channel, string to)
    {
        var name = world.TryGet<Name>(entity, out var entityName) ? entityName.Value : entity.ToString();
        ctx.Emit("tween.finished", name, new Dictionary<string, string>
        {
            ["channel"] = channel,
            ["to"] = to
        });
    }
}

/// <summary>
/// Advances <see cref="AutoMover"/> entities along their axis at Speed per
/// tick, bouncing between Origin - Range and Origin + Range (the endpoint is
/// clamped first, then Direction flips -- never overshoots). Deterministic:
/// entities are visited in id order and the step uses only the simulation
/// math surface. Schedule this system BEFORE the ride/collision resolution so
/// riders land on the post-move platform position (vertical movers carry
/// riders implicitly that way; horizontal movers do not carry riders).
/// </summary>
public sealed class MoverSystem : ISystem
{
    public string Name => "movers";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<AutoMover>())
        {
            if (!world.TryGet<AutoMover>(entity, out var mover)) continue;
            if (!world.TryGet<Position>(entity, out var position)) continue;

            var delta = mover.Speed * mover.Direction;
            if (mover.Axis == 0)
            {
                position.X = Advance(position.X, delta, mover.Origin, mover.Range, ref mover.Direction);
            }
            else
            {
                position.Y = Advance(position.Y, delta, mover.Origin, mover.Range, ref mover.Direction);
            }

            world.Set(entity, position);
            world.Set(entity, mover);
        }
    }

    private static float Advance(float value, float delta, float origin, float range, ref float direction)
    {
        var value2 = value + delta;
        if (value2 >= origin + range)
        {
            value2 = origin + range;
            direction = -1f;
        }
        else if (value2 <= origin - range)
        {
            value2 = origin - range;
            direction = 1f;
        }
        return value2;
    }
}
