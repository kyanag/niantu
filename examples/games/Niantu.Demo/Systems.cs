using System.Globalization;
using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Demo;

public sealed class InputMoveSystem : ISystem
{
    public string Name => "input.move";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Health>(player, out var health) || health.Hp <= 0) return;

        var dx = (ctx.Input.IsDown("move.right") ? 1 : 0) - (ctx.Input.IsDown("move.left") ? 1 : 0);
        var dy = (ctx.Input.IsDown("move.down") ? 1 : 0) - (ctx.Input.IsDown("move.up") ? 1 : 0);
        if (dx == 0 && dy == 0) return;
        if (!world.TryGet<Position>(player, out var position) || !world.TryGet<Size>(player, out var size)) return;

        position.X = SimMath.Clamp(
            position.X + dx * DemoGame.PlayerSpeed,
            0f,
            DemoGame.ViewportWidth - size.W);
        position.Y = SimMath.Clamp(
            position.Y + dy * DemoGame.PlayerSpeed,
            0f,
            DemoGame.ViewportHeight - size.H);
        world.Set(player, position);
    }
}

public sealed class GemSpawnSystem : ISystem
{
    public string Name => "gem.spawn";

    public void Tick(World world, TickContext ctx)
    {
        if ((ctx.Tick - 1) % DemoGame.GemSpawnInterval != 0) return;

        var count = 0;
        foreach (var _ in world.Query<GemTag>()) count++;
        if (count >= DemoGame.MaxGems) return;

        var x = ctx.RngInt(12, DemoGame.ViewportWidth - 12);
        var y = ctx.RngInt(12, DemoGame.ViewportHeight - 12);
        var entity = world.Create();
        var entityName = $"gem#{entity.Id}";

        world.Set(entity, new Name { Value = entityName });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 5f, H = 5f });
        world.Set(entity, new Sprite { Color = 0xFFD24AFF, Layer = 1, Visible = true, Alpha = 1f });
        world.Set(entity, new GemTag());

        ctx.Emit("gem.spawned", entityName, new Dictionary<string, string>
        {
            ["x"] = x.ToString(CultureInfo.InvariantCulture),
            ["y"] = y.ToString(CultureInfo.InvariantCulture)
        });
    }
}

public sealed class SlimeChaseSystem : ISystem
{
    public string Name => "slime.chase";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Health>(player, out var health) || health.Hp <= 0) return;
        if (!world.TryGet<Position>(player, out var target)) return;

        foreach (var slime in world.Query<SlimeTag>())
        {
            if (!world.TryGet<Position>(slime, out var position)) continue;

            var dx = target.X - position.X;
            var dy = target.Y - position.Y;
            var adx = SimMath.Abs(dx);
            var ady = SimMath.Abs(dy);

            if (adx >= ady)
            {
                if (adx > 0.01f) position.X += SimMath.Sign(dx) * DemoGame.SlimeSpeed;
            }
            else if (ady > 0.01f)
            {
                position.Y += SimMath.Sign(dy) * DemoGame.SlimeSpeed;
            }

            world.Set(slime, position);
        }
    }
}

public sealed class PickupSystem : ISystem
{
    public string Name => "gem.pickup";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Health>(player, out var health) || health.Hp <= 0) return;
        if (!world.TryGet<Position>(player, out var playerPosition) ||
            !world.TryGet<Size>(player, out var playerSize)) return;

        var collected = new List<Entity>();
        foreach (var gem in world.Query<GemTag>())
        {
            if (!world.TryGet<Position>(gem, out var gemPosition) ||
                !world.TryGet<Size>(gem, out var gemSize)) continue;

            if (DemoGame.Overlaps(playerPosition, playerSize, gemPosition, gemSize))
            {
                collected.Add(gem);
            }
        }

        foreach (var gem in collected)
        {
            if (!world.TryGet<Name>(gem, out var name) ||
                !world.TryGet<Position>(gem, out var gemPosition)) continue;

            var contactId = ctx.Emit("gem.contact", name.Value, new Dictionary<string, string>
            {
                ["with"] = "player",
                ["x"] = Inv(gemPosition.X),
                ["y"] = Inv(gemPosition.Y)
            });

            var score = world.GetResource<int>("score") + 1;
            world.SetResource("score", score);
            world.Destroy(gem);

            ctx.PlayCue("gem.collected");
            ctx.Emit("gem.collected", name.Value, new Dictionary<string, string>
            {
                ["score"] = score.ToString(CultureInfo.InvariantCulture)
            }, contactId);
        }
    }

    private static string Inv(float value) => value.ToString(CultureInfo.InvariantCulture);
}

public sealed class DamageSystem : ISystem
{
    public string Name => "damage";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Health>(player, out var health) || health.Hp <= 0) return;

        if (health.Invuln > 0)
        {
            health.Invuln--;
            world.Set(player, health);
            if (health.Invuln > 0) return;
        }

        if (!world.TryGet<Position>(player, out var playerPosition) ||
            !world.TryGet<Size>(player, out var playerSize)) return;

        foreach (var slime in world.Query<SlimeTag>())
        {
            if (!world.TryGet<Position>(slime, out var slimePosition) ||
                !world.TryGet<Size>(slime, out var slimeSize)) continue;

            if (!DemoGame.Overlaps(playerPosition, playerSize, slimePosition, slimeSize)) continue;

            var slimeName = world.TryGet<Name>(slime, out var name) ? name.Value : slime.ToString();

            var contactId = ctx.Emit("contact", slimeName, new Dictionary<string, string>
            {
                ["with"] = "player"
            });

            health.Hp -= 1;
            health.Invuln = DemoGame.InvulnTicks;
            world.Set(player, health);

            ctx.PlayCue(health.Hp <= 0 ? "die" : "hit");

            var damageId = ctx.Emit("damage", slimeName, new Dictionary<string, string>
            {
                ["target"] = "player",
                ["amount"] = "1",
                ["hp"] = health.Hp.ToString(CultureInfo.InvariantCulture)
            }, contactId);

            if (health.Hp <= 0)
            {
                ctx.Emit("died", "player", new Dictionary<string, string>
                {
                    ["killer"] = slimeName
                }, damageId);
            }

            // At most one damaging hit per tick.
            break;
        }
    }
}
