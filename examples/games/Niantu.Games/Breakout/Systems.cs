using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games.Breakout;

/// <summary>Paddle follows the held move actions, clamped to the playfield.</summary>
public sealed class PaddleMoveSystem : ISystem
{
    public string Name => "paddle.move";

    public void Tick(World world, TickContext ctx)
    {
        var paddle = world.FindByName("paddle");
        if (paddle.IsNone || !world.TryGet<Position>(paddle, out var position) ||
            !world.TryGet<Size>(paddle, out var size))
            return;

        var dx = (ctx.Input.IsDown("move.right") ? 1 : 0) - (ctx.Input.IsDown("move.left") ? 1 : 0);
        if (dx == 0) return;

        position.X = SimMath.Clamp(
            position.X + dx * BreakoutGame.PaddleSpeed,
            0f,
            BreakoutGame.ViewportWidth - size.W);
        world.Set(paddle, position);
    }
}

/// <summary>The ball advances by its velocity every tick.</summary>
public sealed class BallMoveSystem : ISystem
{
    public string Name => "ball.move";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var ball in world.Query<BallTag>())
        {
            if (!world.TryGet<Position>(ball, out var position) ||
                !world.TryGet<Velocity>(ball, out var velocity))
                continue;
            position.X += velocity.X;
            position.Y += velocity.Y;
            world.Set(ball, position);
        }
    }
}

/// <summary>
/// Deterministic bounce resolution: walls first, then paddle, then the first
/// overlapping brick in spawn order. Brick rows reflect the ball, deplete its
/// hit points and score. A ball leaving through the floor costs a life and
/// resets; losing the last life ends the game. Every outcome emits a causal
/// event.
/// </summary>
public sealed class BallBounceSystem : ISystem
{
    public string Name => "ball.bounce";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var ball in world.Query<BallTag>())
        {
            if (!world.TryGet<Position>(ball, out var position) ||
                !world.TryGet<Velocity>(ball, out var velocity) ||
                !world.TryGet<Size>(ball, out var size))
                continue;

            var bounced = false;

            // Walls.
            if (position.X <= 0f && velocity.X < 0f)
            {
                position.X = 0f;
                velocity.X = SimMath.Abs(velocity.X);
                bounced = true;
            }
            else if (position.X + size.W >= BreakoutGame.ViewportWidth && velocity.X > 0f)
            {
                position.X = BreakoutGame.ViewportWidth - size.W;
                velocity.X = -SimMath.Abs(velocity.X);
                bounced = true;
            }
            if (position.Y <= 0f && velocity.Y < 0f)
            {
                position.Y = 0f;
                velocity.Y = SimMath.Abs(velocity.Y);
                bounced = true;
            }

            // Floor: lose a life, reset the ball.
            if (position.Y >= BreakoutGame.ViewportHeight)
            {
                var lives = world.GetResource<int>("lives") - 1;
                world.SetResource("lives", lives);
                ctx.Emit("ball.lost", "ball", new Dictionary<string, string>
                {
                    ["livesLeft"] = lives.ToString(System.Globalization.CultureInfo.InvariantCulture)
                });

                if (lives <= 0)
                {
                    // Game over: freeze the ball inside the field, so the
                    // floor branch cannot fire again (exactly one gameover).
                    position.X = BreakoutGame.BallStartX;
                    position.Y = BreakoutGame.BallStartY;
                    velocity.X = 0f;
                    velocity.Y = 0f;
                    ctx.Emit("gameover", "ball");
                }
                else
                {
                    position.X = BreakoutGame.BallStartX;
                    position.Y = BreakoutGame.BallStartY;
                    velocity.X = BreakoutGame.BallSpeed;
                    velocity.Y = -BreakoutGame.BallSpeed;
                }
                world.Set(ball, position);
                world.Set(ball, velocity);
                return;
            }

            // Paddle.
            var paddle = world.FindByName("paddle");
            if (velocity.Y > 0f && !paddle.IsNone &&
                world.TryGet<Position>(paddle, out var paddlePosition) &&
                world.TryGet<Size>(paddle, out var paddleSize) &&
                BreakoutGame.Overlaps(position, size, paddlePosition, paddleSize))
            {
                position.Y = paddlePosition.Y - size.H;
                velocity.Y = -SimMath.Abs(velocity.Y);
                bounced = true;
            }

            // First overlapping brick in spawn order.
            if (!bounced)
            {
                foreach (var brick in world.Query<BrickTag>())
                {
                    if (!world.TryGet<BrickTag>(brick, out var tag) || tag.Hp <= 0) continue;
                    if (!world.TryGet<Position>(brick, out var brickPosition) ||
                        !world.TryGet<Size>(brick, out var brickSize))
                        continue;
                    if (!BreakoutGame.Overlaps(position, size, brickPosition, brickSize)) continue;

                    velocity.Y = -velocity.Y;
                    tag.Hp -= 1;
                    world.Set(brick, tag);
                    if (tag.Hp <= 0)
                    {
                        if (world.TryGet<Sprite>(brick, out var sprite))
                        {
                            sprite.Visible = false;
                            world.Set(brick, sprite);
                        }
                        world.SetResource("score", world.GetResource<int>("score") + 1);
                        ctx.Emit("brick.cleared", world.TryGetNameById(brick.Id) ?? "brick");

                        var remaining = 0;
                        foreach (var other in world.Query<BrickTag>())
                        {
                            if (world.TryGet<BrickTag>(other, out var otherTag) && otherTag.Hp > 0) remaining++;
                        }
                        if (remaining == 0 && world.GetResource<int>("cleared") == 0)
                        {
                            world.SetResource("cleared", 1);
                            ctx.Emit("cleared", "ball");
                        }
                    }
                    else
                    {
                        ctx.Emit("brick.hit", world.TryGetNameById(brick.Id) ?? "brick");
                    }
                    break;
                }
            }

            world.Set(ball, position);
            world.Set(ball, velocity);
        }
    }
}
