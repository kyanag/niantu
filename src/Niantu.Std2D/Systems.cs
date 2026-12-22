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
