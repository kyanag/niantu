using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games.Sokoban;

/// <summary>
/// One grid step per press (edge-triggered), with a slow auto-repeat while a
/// move action stays held (see <see cref="SokobanGame.StepRepeatTicks"/>):
/// tap = exactly one cell, hold = a deliberate walk. The player walks into
/// free cells and pushes exactly one box when the cell beyond it is free.
/// Walls and boxes block. Every step and push emits a causal event.
/// </summary>
public sealed class PlayerStepSystem : ISystem
{
    public string Name => "player.step";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Cell>(player, out var cell)) return;

        var dx = (ctx.Input.IsDown("move.right") ? 1 : 0) - (ctx.Input.IsDown("move.left") ? 1 : 0);
        var dy = (ctx.Input.IsDown("move.down") ? 1 : 0) - (ctx.Input.IsDown("move.up") ? 1 : 0);
        if (dx == 0 && dy == 0) return;
        if (dx != 0 && dy != 0) return; // no diagonals

        // A press walks immediately; holding only walks when the repeat
        // cooldown has run out (a tap can never double-step).
        var action = dx == 1 ? "move.right" : dx == -1 ? "move.left" : dy == 1 ? "move.down" : "move.up";
        if (!ctx.Input.Pressed(action))
        {
            var cooldown = world.GetResource<int>("stepCooldown");
            if (cooldown > 1)
            {
                world.SetResource("stepCooldown", cooldown - 1);
                return;
            }
        }

        var target = new Cell { C = cell.C + dx, R = cell.R + dy };
        if (IsWall(world, target)) return;

        var box = FindBox(world, target);
        if (!box.IsNone)
        {
            var beyond = new Cell { C = target.C + dx, R = target.R + dy };
            if (IsWall(world, beyond) || !FindBox(world, beyond).IsNone) return;

            world.Set(box, beyond);
            Place(world, box, beyond);
            ctx.Emit("box.pushed", world.TryGetNameById(box.Id) ?? "box", new Dictionary<string, string>
            {
                ["c"] = beyond.C.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["r"] = beyond.R.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
        }

        world.Set(player, target);
        Place(world, player, target);
        world.SetResource("moves", world.GetResource<int>("moves") + 1);
        world.SetResource("stepCooldown", SokobanGame.StepRepeatTicks);
        ctx.Emit("step", "player", new Dictionary<string, string>
        {
            ["c"] = target.C.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["r"] = target.R.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    internal static bool IsWall(World world, Cell cell)
    {
        foreach (var wall in world.Query<WallTag>())
        {
            if (world.TryGet<Cell>(wall, out var wallCell) &&
                wallCell.C == cell.C && wallCell.R == cell.R)
                return true;
        }
        return false;
    }

    internal static Entity FindBox(World world, Cell cell)
    {
        foreach (var box in world.Query<BoxTag>())
        {
            if (world.TryGet<Cell>(box, out var boxCell) &&
                boxCell.C == cell.C && boxCell.R == cell.R)
                return box;
        }
        return default;
    }

    internal static void Place(World world, Entity entity, Cell cell) =>
        world.Set(entity, new Position
        {
            X = SokobanGame.OriginX + cell.C * SokobanGame.CellSize,
            Y = SokobanGame.OriginY + cell.R * SokobanGame.CellSize
        });
}

/// <summary>Reports the solved state once every box rests on a target.</summary>
public sealed class WinCheckSystem : ISystem
{
    public string Name => "win.check";

    public void Tick(World world, TickContext ctx)
    {
        if (world.GetResource<int>("solved") != 0) return;

        foreach (var box in world.Query<BoxTag>())
        {
            if (!world.TryGet<Cell>(box, out var boxCell)) continue;
            var onTarget = false;
            foreach (var target in world.Query<TargetTag>())
            {
                if (world.TryGet<Cell>(target, out var targetCell) &&
                    targetCell.C == boxCell.C && targetCell.R == boxCell.R)
                {
                    onTarget = true;
                    break;
                }
            }
            if (!onTarget) return;
        }

        world.SetResource("solved", 1);
        ctx.Emit("solved", "player", new Dictionary<string, string>
        {
            ["moves"] = world.GetResource<int>("moves").ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
    }
}
