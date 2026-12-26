using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace LifeSim;

/// <summary>Player walks in the current map's map-local space (convention #1).</summary>
public sealed class PlayerMoveSystem : ISystem
{
    public string Name => "player.move";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;

        var dx = (ctx.Input.IsDown("move.right") ? 1 : 0) - (ctx.Input.IsDown("move.left") ? 1 : 0);
        var dy = (ctx.Input.IsDown("move.down") ? 1 : 0) - (ctx.Input.IsDown("move.up") ? 1 : 0);
        var tiles = LifeMaps.Current(world);

        if (dx != 0)
        {
            var oldX = position.X;
            position.X += dx * LifeSimGame.PlayerSpeed;
            world.Set(player, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.X = oldX;
                world.Set(player, position);
            }
        }
        if (dy != 0)
        {
            var oldY = position.Y;
            position.Y += dy * LifeSimGame.PlayerSpeed;
            world.Set(player, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.Y = oldY;
                world.Set(player, position);
            }
        }

        var tileW = tiles.Width * LifeSimGame.TileSize;
        var tileH = tiles.Height * LifeSimGame.TileSize;
        position.X = SimMath.Clamp(position.X, 0f, tileW - size.W);
        position.Y = SimMath.Clamp(position.Y, 0f, tileH - size.H);
        world.Set(player, position);
    }
}

/// <summary>Walk-on portal: saves the current map-local coordinate, flips map +
/// LifeMapId, restores the target map's stored coordinate (or its portal spawn),
/// and emits map.entered (map-switch conventions #1, #2, #4).</summary>
public sealed class PortalSwitchSystem : ISystem
{
    public string Name => "portal.switch";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;

        var map = world.GetResource<int>("map");
        var playerRect = new RectF(position.X, position.Y, size.W, size.H);
        var positions = world.GetResource<LifePositions>("positions");
        var onPortal = false;
        foreach (var portal in world.Query<LifePortal>())
        {
            if (world.Get<LifeMapId>(portal).Id != map ||
                !world.TryGet<Position>(portal, out var doorPos) ||
                !world.TryGet<Size>(portal, out var doorSize))
                continue;
            var overlap = Collision.AabbAabb(
                playerRect, new RectF(doorPos.X, doorPos.Y, doorSize.W, doorSize.H), out _, out _);
            if (overlap) { onPortal = true; break; }
        }
        // Only safe (portal-free) map-local coordinates are remembered, so a
        // return trip never re-triggers the destination door (anti-pingpong).
        if (!onPortal)
        {
            positions.X[map] = position.X;
            positions.Y[map] = position.Y;
            world.SetResource("positions", positions);
        }
        if (!onPortal) return;

        foreach (var portal in world.Query<LifePortal>())
        {
            if (world.Get<LifeMapId>(portal).Id != map ||
                !world.TryGet<Position>(portal, out var doorPos) ||
                !world.TryGet<Size>(portal, out var doorSize))
                continue;
            if (!Collision.AabbAabb(
                    playerRect, new RectF(doorPos.X, doorPos.Y, doorSize.W, doorSize.H), out _, out _))
                continue;

            var link = world.Get<LifePortal>(portal);
            world.SetResource("map", link.Target);
            var id = world.Get<LifeMapId>(player);
            id.Id = link.Target;
            world.Set(player, id);

            var hasStored = positions.X[link.Target] != 0f || positions.Y[link.Target] != 0f;
            position.X = hasStored ? positions.X[link.Target] : link.SpawnX;
            position.Y = hasStored ? positions.Y[link.Target] : link.SpawnY;
            world.Set(player, position);

            ctx.Emit("map.entered", "player", new Dictionary<string, string>
            {
                ["map"] = LifeMaps.Name(link.Target)
            });
            return;
        }
    }
}

/// <summary>Context-sensitive farm tool on Space/Z: till -> sow -> water ->
/// harvest. Sowing rolls crop quality through SimRng (state in snapshot).</summary>
public sealed class FarmToolSystem : ISystem
{
    public string Name => "farm.tool";

    public void Tick(World world, TickContext ctx)
    {
        if (world.GetResource<int>("map") != LifeMaps.Farm || !ctx.Input.Pressed("jump"))
            return;
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var ppos) ||
            !world.TryGet<Size>(player, out var psize))
            return;

        var px = ppos.X + psize.W * 0.5f;
        var py = ppos.Y + psize.H * 0.5f;
        Entity best = default;
        var bestDist = LifeSimGame.ToolReach;
        foreach (var plot in world.Query<LifePlot>())
        {
            if (!world.TryGet<Position>(plot, out var qpos) || !world.TryGet<Size>(plot, out var qsize))
                continue;
            var dist = MathF.Abs(px - (qpos.X + qsize.W * 0.5f)) + MathF.Abs(py - (qpos.Y + qsize.H * 0.5f));
            if (dist <= bestDist)
            {
                bestDist = dist;
                best = plot;
            }
        }
        if (best.IsNone) return;

        var name = world.TryGetNameById(best.Id) ?? "plot";
        var plotState = world.Get<LifePlot>(best);
        var energy = world.GetResource<int>("energy");
        var cost = plotState.Stage switch
        {
            0 => 4, // till
            1 => 3, // sow
            2 => 2, // water
            3 => 2, // water
            4 => 1, // harvest
            _ => 0
        };
        if (energy < cost)
        {
            ctx.Emit("energy.short", name, null);
            return;
        }
        energy -= cost;
        world.SetResource("energy", energy);

        switch (plotState.Stage)
        {
            case 0:
                plotState.Stage = 1;
                ctx.Emit("plot.tilled", name, null);
                break;
            case 1:
                var seeds = world.GetResource<int>("seeds");
                if (seeds <= 0)
                {
                    world.SetResource("energy", energy + cost);
                    ctx.Emit("seed.empty", name, null);
                    return;
                }
                var rng = world.GetResource<SimRng>("rng");
                var roll = rng.NextInt(0, 100);
                plotState.Quality = roll < 20 ? 2 : roll < 55 ? 1 : 0;
                plotState.Stage = 2;
                plotState.Watered = 0;
                plotState.WaterTicks = 0;
                world.SetResource("seeds", seeds - 1);
                world.SetResource("rng", rng);
                ctx.Emit("plot.seeded", name, new Dictionary<string, string>
                {
                    ["quality"] = plotState.Quality.ToString()
                });
                break;
            case 2:
            case 3:
                if (plotState.Watered != 0) return;
                plotState.Watered = 1;
                ctx.Emit("plot.watered", name, null);
                break;
            case 4:
                var harvest = world.GetResource<int>("harvest");
                var bonus = world.GetResource<int>("qualityBonus");
                world.SetResource("harvest", harvest + 1);
                world.SetResource("qualityBonus", bonus + plotState.Quality * 4);
                plotState.Stage = 1;
                plotState.Watered = 0;
                plotState.WaterTicks = 0;
                plotState.Quality = 0;
                ctx.Emit("crop.harvested", name, null);
                break;
        }
        world.Set(best, plotState);
    }
}

/// <summary>Town shipping bin / seed shop and mine ore hits on Enter/X.</summary>
public sealed class InteractSystem : ISystem
{
    public string Name => "town.interact";

    public void Tick(World world, TickContext ctx)
    {
        if (!ctx.Input.Pressed("confirm")) return;
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var ppos) ||
            !world.TryGet<Size>(player, out var psize))
            return;
        var px = ppos.X + psize.W * 0.5f;
        var py = ppos.Y + psize.H * 0.5f;
        var map = world.GetResource<int>("map");

        if (map == LifeMaps.Town)
        {
            Entity best = default;
            var bestDist = 32f;
            foreach (var shop in world.Query<LifeShop>())
            {
                if (!world.TryGet<Position>(shop, out var spos) || !world.TryGet<Size>(shop, out var ssize))
                    continue;
                var dist = MathF.Abs(px - (spos.X + ssize.W * 0.5f)) + MathF.Abs(py - (spos.Y + ssize.H * 0.5f));
                if (dist <= bestDist) { bestDist = dist; best = shop; }
            }
            if (best.IsNone) return;
            var name = world.TryGetNameById(best.Id) ?? "shop";
            if (world.Get<LifeShop>(best).Kind == 0)
            {
                var harvest = world.GetResource<int>("harvest");
                var bonus = world.GetResource<int>("qualityBonus");
                var ore = world.GetResource<int>("ore");
                if (harvest + ore <= 0) return;
                var gold = world.GetResource<int>("gold");
                world.SetResource("gold", gold + harvest * LifeSimGame.CropBasePrice + bonus + ore * LifeSimGame.OrePrice);
                world.SetResource("harvest", 0);
                world.SetResource("qualityBonus", 0);
                world.SetResource("ore", 0);
                ctx.Emit("crop.sold", name, new Dictionary<string, string>
                {
                    ["crops"] = harvest.ToString(), ["ore"] = ore.ToString()
                });
            }
            else
            {
                var gold = world.GetResource<int>("gold");
                if (gold < LifeSimGame.SeedPrice) return;
                world.SetResource("gold", gold - LifeSimGame.SeedPrice);
                world.SetResource("seeds", world.GetResource<int>("seeds") + 1);
                ctx.Emit("seed.bought", name, null);
            }
            return;
        }

        if (map == LifeMaps.Mine)
        {
            Entity best = default;
            var bestDist = 28f;
            foreach (var ore in world.Query<LifeOre>())
            {
                var state = world.Get<LifeOre>(ore);
                if (state.Hp <= 0 || !world.TryGet<Position>(ore, out var opos) ||
                    !world.TryGet<Size>(ore, out var osize))
                    continue;
                var dist = MathF.Abs(px - (opos.X + osize.W * 0.5f)) + MathF.Abs(py - (opos.Y + osize.H * 0.5f));
                if (dist <= bestDist) { bestDist = dist; best = ore; }
            }
            if (best.IsNone) return;
            var name = world.TryGetNameById(best.Id) ?? "ore";
            var oreState = world.Get<LifeOre>(best);
            oreState.Hp -= 1;
            world.Set(best, oreState);
            if (oreState.Hp <= 0)
            {
                world.SetResource("ore", world.GetResource<int>("ore") + 1);
                ctx.Emit("ore.mined", name, null);
            }
            else
            {
                ctx.Emit("ore.hit", name, null);
            }
        }
    }
}

/// <summary>Day cycle: fixed tick clock + Esc early sleep; dawn resets stamina,
/// plot watering and mine ore on all maps (inactive-map state keeps ticking).</summary>
public sealed class DayCycleSystem : ISystem
{
    public string Name => "day.cycle";

    public void Tick(World world, TickContext ctx)
    {
        var dayTick = world.GetResource<int>("dayTick") + 1;
        var sleep = ctx.Input.Pressed("cancel");
        if (dayTick < LifeSimGame.DayLength && !sleep)
        {
            world.SetResource("dayTick", dayTick);
            return;
        }

        world.SetResource("day", world.GetResource<int>("day") + 1);
        world.SetResource("dayTick", 0);
        world.SetResource("energy", 100);
        foreach (var plot in world.Query<LifePlot>())
        {
            var state = world.Get<LifePlot>(plot);
            if (state.Watered == 0) continue;
            state.Watered = 0;
            world.Set(plot, state);
        }
        foreach (var ore in world.Query<LifeOre>())
        {
            var state = world.Get<LifeOre>(ore);
            if (state.Hp == state.MaxHp) continue;
            state.Hp = state.MaxHp;
            world.Set(ore, state);
        }
        ctx.Emit("day.changed", "world", null);
        if (sleep) ctx.Emit("sleep", "player", null);
    }
}

/// <summary>Crop growth on ALL maps (map-switch convention #5): a watered crop
/// grows to sprout at 8 ticks and matures at 20 ticks, whether or not the
/// player is standing on the farm. Plot sprite color mirrors its stage.</summary>
public sealed class CropGrowSystem : ISystem
{
    public string Name => "crop.grow";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var plot in world.Query<LifePlot>())
        {
            var state = world.Get<LifePlot>(plot);
            if (state.Watered != 0 && (state.Stage == 2 || state.Stage == 3))
            {
                state.WaterTicks += 1;
                if (state.Stage == 2 && state.WaterTicks >= LifeSimGame.SproutTicks)
                {
                    state.Stage = 3;
                    ctx.Emit("crop.sprout", world.TryGetNameById(plot.Id) ?? "plot", null);
                }
                if (state.Stage == 3 && state.WaterTicks >= LifeSimGame.MatureTicks)
                {
                    state.Stage = 4;
                    ctx.Emit("crop.mature", world.TryGetNameById(plot.Id) ?? "plot", null);
                }
            }
            world.Set(plot, state);

            if (!world.TryGet<Sprite>(plot, out var sprite)) continue;
            var color = state.Stage switch
            {
                0 => 0x66bb6affu,
                1 => 0x8d6e63ffu,
                2 => state.Watered != 0 ? 0x4e342effu : 0x6d4c41ffu,
                3 => 0x9ccc65ffu,
                _ => 0xffd54fffu
            };
            if (sprite.Color != color)
            {
                sprite.Color = color;
                world.Set(plot, sprite);
            }
        }
    }
}

/// <summary>Camera follows the player within the current map's bounds.</summary>
public sealed class CameraFollowSystem : ISystem
{
    public string Name => "camera.follow";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;
        var tiles = LifeMaps.Current(world);
        var tileW = tiles.Width * LifeSimGame.TileSize;
        var tileH = tiles.Height * LifeSimGame.TileSize;
        world.SetResource("camx", SimMath.Clamp(
            position.X + size.W * 0.5f - LifeSimGame.ViewportWidth * 0.5f, 0f, tileW - LifeSimGame.ViewportWidth));
        world.SetResource("camy", SimMath.Clamp(
            position.Y + size.H * 0.5f - LifeSimGame.ViewportHeight * 0.5f, 0f, tileH - LifeSimGame.ViewportHeight));
    }
}

/// <summary>Map visibility sync (map-switch convention #3, last for map-bound
/// entities): Sprite.Visible = (LifeMapId == current map).</summary>
public sealed class MapVisibilitySystem : ISystem
{
    public string Name => "map.visibility";

    public void Tick(World world, TickContext ctx)
    {
        var map = world.GetResource<int>("map");
        foreach (var entity in world.Query<LifeMapId>())
        {
            if (!world.TryGet<Sprite>(entity, out var sprite)) continue;
            var visible = world.Get<LifeMapId>(entity).Id == map;
            if (sprite.Visible != visible)
            {
                sprite.Visible = visible;
                world.Set(entity, sprite);
            }
        }
    }
}

/// <summary>HUD text with camera compensation so it stays screen-fixed.</summary>
public sealed class HudSyncSystem : ISystem
{
    public string Name => "hud.sync";

    public void Tick(World world, TickContext ctx)
    {
        var camx = world.GetResource<float>("camx");
        var camy = world.GetResource<float>("camy");
        SetHud(world, "hud_day", 4f, 4f,
            $"DAY {world.GetResource<int>("day")} T{world.GetResource<int>("dayTick"),3} {LifeMaps.Name(world.GetResource<int>("map"))}",
            camx, camy);
        SetHud(world, "hud_status", 4f, 12f,
            $"E{world.GetResource<int>("energy"),3} G{world.GetResource<int>("gold"),3} " +
            $"S{world.GetResource<int>("seeds"),2} H{world.GetResource<int>("harvest"),2} " +
            $"O{world.GetResource<int>("ore"),2}",
            camx, camy);
        SetHud(world, "hud_hint", 4f, 20f, "Z:TOOL X:USE ESC:SLEEP", camx, camy);
    }

    private static void SetHud(World world, string name, float sx, float sy, string text, float camx, float camy)
    {
        var entity = world.FindByName(name);
        if (entity.IsNone) return;
        if (world.TryGet<Position>(entity, out var position))
        {
            position.X = sx + camx;
            position.Y = sy + camy;
            world.Set(entity, position);
        }
        if (world.TryGet<Text>(entity, out var label))
        {
            label.Value = text;
            world.Set(entity, label);
        }
    }
}
