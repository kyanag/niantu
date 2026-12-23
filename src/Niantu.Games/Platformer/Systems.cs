using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games.Platformer;

/// <summary>
/// Walk and variable-height jump: the deterministic feel layer. Jump height
/// scales with how long jump is held (up to MaxJumpHold ticks).
/// </summary>
public sealed class PlatformerInputSystem : ISystem
{
    public string Name => "input.move";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<PlatformerPlayer>(player, out var state)) return;
        if (state.Dead == 1) return;

        world.TryGet<Velocity>(player, out var velocity);
        velocity.X = (ctx.Input.IsDown("move.right") ? PlatformerGame.MoveSpeed : 0f)
            - (ctx.Input.IsDown("move.left") ? PlatformerGame.MoveSpeed : 0f);

        if (ctx.Input.IsDown("jump"))
        {
            if (state.OnGround == 1 && state.JumpHeld == 0)
            {
                velocity.Y = PlatformerGame.JumpImpulse;
                state.OnGround = 0;
                state.JumpHeld = 1;
                ctx.Emit("jumped", "player");
            }
            else if (state.JumpHeld > 0 && state.JumpHeld < PlatformerGame.MaxJumpHold)
            {
                state.JumpHeld++;
            }
        }
        else
        {
            state.JumpHeld = 0;
        }

        world.Set(player, velocity);
        world.Set(player, state);
    }
}

/// <summary>
/// Vertical movers and patrolling foes advance on fixed 1px/tick paths and
/// bounce at their ranges. Riders are carried by the collision resolution
/// (movers are dynamic solids), so no explicit carry state is needed.
/// </summary>
public sealed class PlatformerActorSystem : ISystem
{
    public string Name => "actors";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<PlatformerMover>())
        {
            if (!world.TryGet<PlatformerMover>(entity, out var mover)) continue;
            if (!world.TryGet<Position>(entity, out var position)) continue;

            position.Y += mover.Direction;
            if (position.Y >= mover.OriginY + mover.Range)
            {
                position.Y = mover.OriginY + mover.Range;
                mover.Direction = -1f;
            }
            else if (position.Y <= mover.OriginY - mover.Range)
            {
                position.Y = mover.OriginY - mover.Range;
                mover.Direction = 1f;
            }

            world.Set(entity, position);
            world.Set(entity, mover);
        }

        foreach (var entity in world.Query<PlatformerFoe>())
        {
            if (!world.TryGet<PlatformerFoe>(entity, out var foe)) continue;
            if (!world.TryGet<Position>(entity, out var position)) continue;

            position.X += foe.Direction;
            if (position.X >= foe.OriginX + foe.Range)
            {
                position.X = foe.OriginX + foe.Range;
                foe.Direction = -1f;
            }
            else if (position.X <= foe.OriginX - foe.Range)
            {
                position.X = foe.OriginX - foe.Range;
                foe.Direction = 1f;
            }

            world.Set(entity, position);
            world.Set(entity, foe);
        }
    }
}

/// <summary>
/// Gravity, tile collision (X then Y) with movers as dynamic solids, and the
/// fall death. All arithmetic is +-*/ and comparisons on floats (design 3.1).
/// </summary>
public sealed class PlatformerPhysicsSystem : ISystem
{
    public string Name => "physics";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<PlatformerPlayer>(player, out var state)) return;
        if (state.Dead == 1) return;

        world.TryGet<Position>(player, out var position);
        world.TryGet<Size>(player, out var size);
        world.TryGet<Velocity>(player, out var velocity);

        // Variable jump height: gravity is light while jump is held early
        // into a rising jump.
        var gravity = state.JumpHeld > 0 && state.JumpHeld < PlatformerGame.MaxJumpHold && velocity.Y < 0f
            ? PlatformerGame.JumpHoldGravity
            : PlatformerGame.Gravity;
        velocity.Y += gravity;
        if (velocity.Y > PlatformerGame.TerminalVelocity) velocity.Y = PlatformerGame.TerminalVelocity;

        var solids = new List<(float X, float Y, float W, float H)>();
        var movers = new List<(float X, float Y, float W, float H)>();
        foreach (var entity in world.Query<PlatformerSolid>())
        {
            if (world.TryGet<Position>(entity, out var p) && world.TryGet<Size>(entity, out var s))
                solids.Add((p.X, p.Y, s.W, s.H));
        }
        foreach (var entity in world.Query<PlatformerMover>())
        {
            if (world.TryGet<Position>(entity, out var p) && world.TryGet<Size>(entity, out var s))
                movers.Add((p.X, p.Y, s.W, s.H));
        }

        var wasOnGround = state.OnGround == 1;
        state.OnGround = 0;

        // X axis, then Y axis: axis-separated resolution, every overlap
        // pushed out through its nearest face. Movers are one-way platforms
        // (classic rules): never block horizontally, never block a rising
        // player -- only landings and rides touch them.
        position.X += velocity.X;
        foreach (var solid in solids)
        {
            if (!Overlap(position.X, position.Y, size.W, size.H, solid.X, solid.Y, solid.W, solid.H))
                continue;
            var exitLeft = position.X + size.W - solid.X;
            var exitRight = solid.X + solid.W - position.X;
            if (exitLeft < exitRight) position.X -= exitLeft;
            else position.X += exitRight;
            velocity.X = 0f;
        }

        position.Y += velocity.Y;
        foreach (var solid in solids)
        {
            if (!Overlap(position.X, position.Y, size.W, size.H, solid.X, solid.Y, solid.W, solid.H))
                continue;
            var exitUp = position.Y + size.H - solid.Y;
            var exitDown = solid.Y + solid.H - position.Y;
            if (exitUp <= exitDown)
            {
                // Separating upward: the player rests on this surface.
                position.Y -= exitUp;
                velocity.Y = 0f;
                state.OnGround = 1;
            }
            else
            {
                // Separating downward: bumped up into it, pushed back out.
                position.Y += exitDown;
                velocity.Y = 0f;
            }
        }

        if (velocity.Y >= 0f)
        {
            foreach (var mover in movers)
            {
                if (!Overlap(position.X, position.Y, size.W, size.H, mover.X, mover.Y, mover.W, mover.H))
                    continue;
                position.Y -= position.Y + size.H - mover.Y;
                velocity.Y = 0f;
                state.OnGround = 1;
            }
        }

        if (state.OnGround == 1 && !wasOnGround) ctx.Emit("landed", "player");

        if (position.Y > PlatformerGame.ViewportHeight + 32f)
        {
            state.Dead = 1;
            world.Set(player, position);
            world.Set(player, velocity);
            world.Set(player, state);
            var fell = ctx.Emit("fell", "player");
            var fallDamage = ctx.Emit("damage", "player", null, fell);
            ctx.Emit("died", "player", null, fallDamage);
            return;
        }

        world.Set(player, position);
        world.Set(player, velocity);
        world.Set(player, state);
    }

    internal static bool Overlap(
        float ax, float ay, float aw, float ah,
        float bx, float by, float bw, float bh) =>
        ax < bx + bw && ax + aw > bx && ay < by + bh && ay + ah > by;
}

/// <summary>
/// Gems, the flag and the hurt box: foes and spikes kill on touch with the
/// standard contact/damage/died causal chain (demo semantics).
/// </summary>
public sealed class PlatformerInteractSystem : ISystem
{
    public string Name => "interact";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<PlatformerPlayer>(player, out var state)) return;
        if (state.Dead == 1) return;

        world.TryGet<Position>(player, out var position);
        world.TryGet<Size>(player, out var size);

        var taken = new List<Entity>();
        foreach (var gem in world.Query<PlatformerGem>())
        {
            if (!world.TryGet<Position>(gem, out var gp) || !world.TryGet<Size>(gem, out var gs)) continue;
            if (!PlatformerPhysicsSystem.Overlap(position.X, position.Y, size.W, size.H, gp.X, gp.Y, gs.W, gs.H))
                continue;
            ctx.Emit("gem.picked", world.TryGetNameById(gem.Id) ?? "gem");
            world.SetResource("score", world.GetResource<int>("score") + 1);
            taken.Add(gem);
        }
        foreach (var gem in taken) world.Destroy(gem);

        if (world.GetResource<int>("solved") == 0)
        {
            foreach (var goal in world.Query<PlatformerGoal>())
            {
                if (!world.TryGet<Position>(goal, out var gp) || !world.TryGet<Size>(goal, out var gs)) continue;
                if (!PlatformerPhysicsSystem.Overlap(position.X, position.Y, size.W, size.H, gp.X, gp.Y, gs.W, gs.H))
                    continue;
                world.SetResource("solved", 1);
                ctx.Emit("goal", "player");
                break;
            }
        }

        foreach (var foe in world.Query<PlatformerFoe>())
        {
            if (!world.TryGet<Position>(foe, out var fp) || !world.TryGet<Size>(foe, out var fs)) continue;
            if (!PlatformerPhysicsSystem.Overlap(position.X, position.Y, size.W, size.H, fp.X, fp.Y, fs.W, fs.H))
                continue;
            Kill(world, ctx, state, player, world.TryGetNameById(foe.Id) ?? "foe");
            return;
        }

        foreach (var spike in world.Query<PlatformerSpike>())
        {
            if (!world.TryGet<Position>(spike, out var sp) || !world.TryGet<Size>(spike, out var ss)) continue;
            if (!PlatformerPhysicsSystem.Overlap(position.X, position.Y, size.W, size.H, sp.X, sp.Y, ss.W, ss.H))
                continue;
            Kill(world, ctx, state, player, world.TryGetNameById(spike.Id) ?? "spike");
            return;
        }
    }

    private static void Kill(
        World world,
        TickContext ctx,
        PlatformerPlayer state,
        Entity player,
        string source)
    {
        state.Dead = 1;
        world.Set(player, state);
        var contact = ctx.Emit("contact", source, new Dictionary<string, string> { ["with"] = "player" });
        var damage = ctx.Emit("damage", source, null, contact);
        ctx.Emit("died", "player", null, damage);
    }
}
