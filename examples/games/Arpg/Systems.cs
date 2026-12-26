using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Arpg;

/// <summary>Where the player stands: 0 = town, 1 = dungeon.</summary>
public static class ArpgMaps
{
    public const int Town = 0;
    public const int Dungeon = 1;

    public static TilemapLayers Current(World world) =>
        world.GetResource<int>("map") == Town
            ? world.GetResource<TilemapLayers>("town")
            : world.GetResource<TilemapLayers>("dungeon");
}

/// <summary>
/// First simulated tick only (HeadlessSession.Step starts at tick 1): seed-
/// generated dungeon (rooms + corridors + first monsters and ground drops).
/// Generated state lives in resources and entities, so it is snapshotted and
/// replayed; SimRng is the only randomness.
/// </summary>
public sealed class DungeonGenSystem : ISystem
{
    public string Name => "dungeon.gen";

    public void Tick(World world, TickContext ctx)
    {
        if (ctx.Tick != 1)
            return;

        var dungeon = world.GetResource<TilemapLayers>("dungeon");
        var grid = world.GetResource<ArpgRoomGrid>("rooms");
        grid.Rooms.Clear();

        // Wall everywhere, then carve rooms and corridors.
        for (var y = 0; y < ArpgGame.DungeonHeight; y++)
            for (var x = 0; x < ArpgGame.DungeonWidth; x++)
                dungeon.SetTile(1, x, y, 1);

        var roomPositions = new List<(int Cx, int Cy)>();
        for (var row = 0; row < 3; row++)
        for (var col = 0; col < 3; col++)
        {
            var x = 8 + col * 30 + ctx.RngInt(-2, 3);
            var y = 8 + row * 30 + ctx.RngInt(-2, 3);
            var w = 10 + ctx.RngInt(0, 3);
            var h = 10 + ctx.RngInt(0, 3);
            CarveRoom(dungeon, x, y, w, h);
            grid.Rooms.Add(new ArpgRoom(x, y, w, h));
            roomPositions.Add((x + w / 2, y + h / 2));
        }

        // Connect rooms in a grid chain (horizontal then vertical).
        for (var row = 0; row < 3; row++)
        for (var col = 0; col < 3; col++)
        {
            var i = row * 3 + col;
            if (col < 3 - 1)
            {
                var a = roomPositions[i];
                var b = roomPositions[i + 1];
                CarveCorridor(dungeon, a.Cx, a.Cy, b.Cx, b.Cy);
            }
            if (row < 3 - 1)
            {
                var a = roomPositions[i];
                var b = roomPositions[i + 3];
                CarveCorridor(dungeon, a.Cx, a.Cy, b.Cx, b.Cy);
            }
        }

        var first = grid.Rooms[0];
        world.SetResource("dspawnx", (first.X + first.W / 2) * ArpgGame.TileSize - 4f);
        world.SetResource("dspawny", (first.Y + first.H / 2) * ArpgGame.TileSize - 4f);

        // Dungeon-side town portal in room 0, off the entrance spawn.
        var door = world.Create();
        world.Set(door, new Name { Value = "portal_town" });
        world.Set(door, new Position { X = first.X * ArpgGame.TileSize + 8f, Y = first.Y * ArpgGame.TileSize + 8f });
        world.Set(door, new Size { W = 16f, H = 16f });
        world.Set(door, new Sprite { Color = 0x42a5f5ffu, Layer = 3, Visible = true, Alpha = 1f });
        world.Set(door, new ArpgMapId { Id = ArpgMaps.Dungeon });
        world.Set(door, new ArpgDoor { Target = ArpgMaps.Town });

        // Seed the playable load: 24 monsters + 24 drops spread over the rooms.
        for (var i = 0; i < ArpgGame.PlayableMonsters; i++)
        {
            var room = grid.Rooms[i % grid.Rooms.Count];
            var px = (room.X + 2 + (i * 3) % (room.W - 4)) * ArpgGame.TileSize;
            var py = (room.Y + 2 + (i * 5 + 1) % (room.H - 4)) * ArpgGame.TileSize;
            SpawnMonster(world, $"m{i:00}", px, py, ArpgMaps.Dungeon, i % 9 == 0 ? 1 : 0, ctx, 3 + (i % 9 == 0 ? 4 : 0));
        }

        for (var i = 0; i < ArpgGame.PlayableLoot; i++)
        {
            var room = grid.Rooms[i % grid.Rooms.Count];
            var px = (room.X + 1 + (i * 7 + 2) % (room.W - 2)) * ArpgGame.TileSize;
            var py = (room.Y + 1 + (i * 11 + 3) % (room.H - 2)) * ArpgGame.TileSize;
            SpawnLoot(world, $"l{i:00}", px, py, ArpgMaps.Dungeon, ctx);
        }

        ctx.Emit("dungeon.generated", "dungeon", new Dictionary<string, string>
        {
            ["rooms"] = grid.Rooms.Count.ToString()
        });
    }

    private static void CarveRoom(TilemapLayers map, int x, int y, int w, int h)
    {
        for (var ty = y; ty < y + h; ty++)
        for (var tx = x; tx < x + w; tx++)
        {
            map.SetTile(0, tx, ty, 1);
            map.SetTile(1, tx, ty, 0);
        }
    }

    private static void CarveCorridor(TilemapLayers map, int x0, int y0, int x1, int y1)
    {
        var x = x0;
        var y = y0;
        while (x != x1)
        {
            CarveCorridorCell(map, x, y);
            x += x < x1 ? 1 : -1;
        }
        while (y != y1)
        {
            CarveCorridorCell(map, x, y);
            y += y < y1 ? 1 : -1;
        }
        CarveCorridorCell(map, x1, y1);
    }

    private static void CarveCorridorCell(TilemapLayers map, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            var tx = x + dx;
            var ty = y + dy;
            if (tx <= 0 || ty <= 0 || tx >= ArpgGame.DungeonWidth - 1 || ty >= ArpgGame.DungeonHeight - 1)
                continue;
            if (map.Layer(0).TileAt(tx, ty) == 0)
                map.SetTile(0, tx, ty, 2);
            map.SetTile(1, tx, ty, 0);
        }
    }

    /// <summary>Spawns one deterministic monster (affix/hp are pure arithmetic + ctx.RngInt).</summary>
    internal static void SpawnMonster(
        World world, string name, float x, float y, int mapId, int kind, TickContext ctx, int? hp = null)
    {
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 8f, H = 8f });
        world.Set(entity, new Sprite
        {
            Color = kind == 1 ? 0xff9800ffu : 0xef5350ffu,
            Layer = 2,
            Visible = true,
            Alpha = 1f
        });
        world.Set(entity, new ArpgMapId { Id = mapId });
        var maxHp = hp ?? (kind == 1 ? 7 : 3);
        world.Set(entity, new ArpgMonster
        {
            Hp = maxHp,
            MaxHp = maxHp,
            Kind = kind,
            DirX = 1f,
            DirY = 0f,
            Speed = kind == 1 ? 1.4f : 1f,
            FlipIn = 20 + ctx.RngInt(0, 40),
            PathIn = ctx.RngInt(0, 20)
        });
    }

    /// <summary>Spawns one ground drop with a rolled affix id (content reference only).</summary>
    internal static void SpawnLoot(
        World world, string name, float x, float y, int mapId, TickContext ctx, bool rare = false)
    {
        var index = ArpgContent.RollAffixIndex(ctx);
        var affix = ArpgContent.ByIndex(index);
        var entity = world.Create();
        world.Set(entity, new Name { Value = name });
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = 6f, H = 6f });
        world.Set(entity, new Sprite
        {
            Color = rare ? 0xffd54fffu : 0xce93d8ffu,
            Layer = 1,
            Visible = true,
            Alpha = 1f
        });
        world.Set(entity, new ArpgMapId { Id = mapId });
        world.Set(entity, new ArpgLoot
        {
            AffixId = index,
            Power = affix.Power + (rare ? 1 : 0),
            Rare = rare ? 2 : affix.Rare,
            Age = 0,
            Ttl = 900,
            Picked = 0
        });
    }
}

/// <summary>Four-way movement + camera follow. Axis-separated move/revert against
/// the current map's colliding tile layers (nearest-face push-out lesson).</summary>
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
        var tiles = ArpgMaps.Current(world);

        if (dx != 0)
        {
            var oldX = position.X;
            position.X += dx * ArpgGame.PlayerSpeed;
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
            position.Y += dy * ArpgGame.PlayerSpeed;
            world.Set(player, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.Y = oldY;
                world.Set(player, position);
            }
        }

        var tileW = tiles.Width * ArpgGame.TileSize;
        var tileH = tiles.Height * ArpgGame.TileSize;
        position.X = SimMath.Clamp(position.X, 0f, tileW - size.W);
        position.Y = SimMath.Clamp(position.Y, 0f, tileH - size.H);
        world.Set(player, position);

        // Camera follows in the dungeon; town fits the viewport at (0,0).
        if (world.GetResource<int>("map") == ArpgMaps.Dungeon)
        {
            var camX = SimMath.Clamp(
                position.X + size.W * 0.5f - ArpgGame.ViewportWidth * 0.5f, 0f, tileW - ArpgGame.ViewportWidth);
            var camY = SimMath.Clamp(
                position.Y + size.H * 0.5f - ArpgGame.ViewportHeight * 0.5f, 0f, tileH - ArpgGame.ViewportHeight);
            world.SetResource("camx", camX);
            world.SetResource("camy", camY);
        }
        else
        {
            world.SetResource("camx", 0f);
            world.SetResource("camy", 0f);
        }
    }
}

/// <summary>
/// Dungeon wave trigger (wheel.up, bound in the default action map): brings the
/// real game up to the §3 spec upper bound (80 monsters + 200 ground drops) in
/// one room for the #2 scale cross-check against examples/scale-stress.
/// </summary>
public sealed class WaveSpawnSystem : ISystem
{
    public string Name => "wave.spawn";

    public void Tick(World world, TickContext ctx)
    {
        if (world.GetResource<int>("map") != ArpgMaps.Dungeon ||
            world.GetResource<int>("wave") != 0 ||
            !ctx.Input.Pressed("wheel.up"))
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position))
            return;

        for (var i = 0; i < ArpgGame.StressMonsters; i++)
        {
            var x = SimMath.Clamp(position.X - 96f + (i % 10) * 20f, 16f, ArpgGame.DungeonWidth * ArpgGame.TileSize - 24f);
            var y = SimMath.Clamp(position.Y - 80f + (i / 10) * 18f, 16f, ArpgGame.DungeonHeight * ArpgGame.TileSize - 24f);
            DungeonGenSystem.SpawnMonster(world, $"w{i:00}", x, y, ArpgMaps.Dungeon, i % 10 == 0 ? 1 : 0, ctx);
        }

        for (var i = 0; i < ArpgGame.StressLoot; i++)
        {
            var x = SimMath.Clamp(position.X - 96f + (i % 20) * 10f, 16f, ArpgGame.DungeonWidth * ArpgGame.TileSize - 24f);
            var y = SimMath.Clamp(position.Y - 80f + (i / 20) * 16f, 16f, ArpgGame.DungeonHeight * ArpgGame.TileSize - 24f);
            DungeonGenSystem.SpawnLoot(world, $"wl{i:000}", x, y, ArpgMaps.Dungeon, ctx, rare: i % 10 == 0);
        }

        world.SetResource("wave", 1);
        ctx.Emit("wave.spawned", "player", new Dictionary<string, string>
        {
            ["monsters"] = ArpgGame.StressMonsters.ToString(),
            ["loot"] = ArpgGame.StressLoot.ToString()
        });
    }
}

/// <summary>
/// Monster crowd AI + broad-phase separation on the current map. Elites use
/// GridPathfinder around walls; normal monsters chase in dominant-axis fashion
/// or wander via SimRng. Inactive-map monsters keep simulating (state
/// preservation), while only the current map's monsters can hurt the player.
/// </summary>
public sealed class MonsterAiSystem : ISystem
{
    public string Name => "monster.ai";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var playerPosition) ||
            !world.TryGet<Size>(player, out var playerSize))
            return;

        // Hero invulnerability ticks (one swarm contact per 60 ticks).
        var hero = world.Get<ArpgHero>(player);
        if (hero.HurtIn > 0)
        {
            hero.HurtIn -= 1;
            world.Set(player, hero);
        }

        var map = world.GetResource<int>("map");
        var townTiles = world.GetResource<TilemapLayers>("town");
        var dungeonTiles = world.GetResource<TilemapLayers>("dungeon");

        // Broad phase on the active map only: same load shape as scale-stress.
        var hash = new SpatialHash(64f);
        var byId = new Dictionary<int, Entity>();
        var playerRect = new RectF(playerPosition.X, playerPosition.Y, playerSize.W, playerSize.H);
        foreach (var monster in world.Query<ArpgMonster>())
        {
            if (world.Get<ArpgMonster>(monster).Hp <= 0 ||
                world.Get<ArpgMapId>(monster).Id != map ||
                !world.TryGet<Position>(monster, out var position) ||
                !world.TryGet<Size>(monster, out var size))
                continue;
            hash.Insert(monster.Id, new RectF(position.X, position.Y, size.W, size.H));
            byId[monster.Id] = monster;
        }

        var pcx = playerPosition.X + playerSize.W * 0.5f;
        var pcy = playerPosition.Y + playerSize.H * 0.5f;
        var path = new List<(int X, int Y)>();

        foreach (var monster in world.Query<ArpgMonster>())
        {
            if (!world.TryGet<Position>(monster, out var position) ||
                !world.TryGet<Size>(monster, out var size))
                continue;

            var ai = world.Get<ArpgMonster>(monster);
            if (ai.Hp <= 0)
                continue;

            var mapId = world.Get<ArpgMapId>(monster).Id;
            var tiles = mapId == ArpgMaps.Dungeon ? dungeonTiles : townTiles;
            var sameMap = mapId == map;
            var cx = position.X + size.W * 0.5f;
            var cy = position.Y + size.H * 0.5f;
            var dxc = pcx < cx ? cx - pcx : pcx - cx;
            var dyc = pcy < cy ? cy - pcy : pcy - cy;

            if (sameMap && (dxc > 128f || dyc > 128f))
            {
                ai.FlipIn -= 1;
                if (ai.FlipIn <= 0)
                {
                    ai.FlipIn = 20 + ctx.RngInt(0, 40);
                    ai.DirX = ctx.RngInt(-1, 2);
                    ai.DirY = ctx.RngInt(-1, 2);
                }
            }
            else if (sameMap)
            {
                if (ai.Kind == 1)
                {
                    ai.PathIn -= 1;
                    if (ai.PathIn <= 0)
                    {
                        ai.PathIn = 20;
                        var sx = (int)(cx / ArpgGame.TileSize);
                        var sy = (int)(cy / ArpgGame.TileSize);
                        var gx = (int)(pcx / ArpgGame.TileSize);
                        var gy = (int)(pcy / ArpgGame.TileSize);
                        if (GridPathfinder.FindPath(tiles, sx, sy, gx, gy, path, new GridPathOptions(false, 256))
                            && path.Count > 1)
                        {
                            var next = path[1];
                            ai.DirX = next.X > sx ? 1f : next.X < sx ? -1f : 0f;
                            ai.DirY = next.Y > sy ? 1f : next.Y < sy ? -1f : 0f;
                        }
                        else
                        {
                            ai.DirX = pcx < cx ? -1f : 1f;
                            ai.DirY = pcy < cy ? -1f : 1f;
                        }
                    }
                }
                else
                {
                    ai.DirX = pcx < cx ? -1f : 1f;
                    ai.DirY = pcy < cy ? -1f : 1f;
                }
            }
            else
            {
                // Inactive-map monsters patrol so their state keeps evolving.
                ai.FlipIn -= 1;
                if (ai.FlipIn <= 0)
                {
                    ai.FlipIn = 30 + ctx.RngInt(0, 40);
                    ai.DirX = ctx.RngInt(-1, 2);
                    ai.DirY = ctx.RngInt(-1, 2);
                }
            }

            var tileW = tiles.Width * ArpgGame.TileSize;
            var tileH = tiles.Height * ArpgGame.TileSize;
            if (ai.DirX != 0f)
            {
                var oldX = position.X;
                position.X = SimMath.Clamp(position.X + ai.DirX * ai.Speed, 0f, tileW - size.W);
                world.Set(monster, position);
                if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
                {
                    position.X = oldX;
                    world.Set(monster, position);
                }
            }

            if (ai.DirY != 0f)
            {
                var oldY = position.Y;
                position.Y = SimMath.Clamp(position.Y + ai.DirY * ai.Speed, 0f, tileH - size.H);
                world.Set(monster, position);
                if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
                {
                    position.Y = oldY;
                    world.Set(monster, position);
                }
            }

            if (sameMap)
            {
                var self = new RectF(position.X, position.Y, size.W, size.H);
                var near = hash.Query(new RectF(position.X - 16f, position.Y - 16f, size.W + 32f, size.H + 32f));
                foreach (var id in near)
                {
                    if (id >= monster.Id || !byId.TryGetValue(id, out var other) ||
                        !world.TryGet<Position>(other, out var otherPosition) ||
                        !world.TryGet<Size>(other, out var otherSize))
                        continue;
                    var otherRect = new RectF(otherPosition.X, otherPosition.Y, otherSize.W, otherSize.H);
                    if (!self.Intersects(otherRect))
                        continue;
                    position.X += self.X + self.Width * 0.5f < otherRect.X + otherRect.Width * 0.5f ? -1f : 1f;
                    position.Y += self.Y + self.Height * 0.5f < otherRect.Y + otherRect.Height * 0.5f ? -1f : 1f;
                    world.Set(monster, position);
                    break;
                }
            }

            world.Set(monster, position);
            world.Set(monster, ai);

            // Same-map contact damages the hero at most once per 60 ticks.
            hero = world.Get<ArpgHero>(player);
            if (sameMap && hero.HurtIn == 0 && ctx.Tick > 0 &&
                Collision.AabbAabb(
                    new RectF(position.X, position.Y, size.W, size.H), playerRect, out _, out _))
            {
                hero.HurtIn = 60;
                hero.Hp -= ai.Kind == 1 ? 2 : 1;
                if (hero.Hp <= 0)
                {
                    ctx.Emit("player.died", "player", null);
                    hero.Hp = hero.MaxHp;
                    world.SetResource("map", ArpgMaps.Town);
                    var id = world.Get<ArpgMapId>(player);
                    id.Id = ArpgMaps.Town;
                    world.Set(player, id);
                    position.X = ArpgGame.TownSpawnX;
                    position.Y = ArpgGame.TownSpawnY;
                    world.Set(player, position);
                    ctx.Emit("player.respawn", "player", null);
                }
                else
                {
                    ctx.Emit("player.hurt", "player", null);
                }
                world.Set(player, hero);
            }
        }
    }
}

/// <summary>
/// Attack press (jump / Space / Z): hits up to 8 nearest monsters on the
/// current map within 24px. Killed monsters roll one affix drop (SimRng) and
/// emit monster.died + loot.dropped.
/// </summary>
public sealed class CombatAttackSystem : ISystem
{
    public string Name => "combat.attack";

    public void Tick(World world, TickContext ctx)
    {
        if (!ctx.Input.Pressed("jump"))
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var playerPosition) ||
            !world.TryGet<Size>(player, out var playerSize))
            return;

        var map = world.GetResource<int>("map");
        var hero = world.Get<ArpgHero>(player);
        var damage = 2 + hero.GearPower;
        var px = playerPosition.X + playerSize.W * 0.5f;
        var py = playerPosition.Y + playerSize.H * 0.5f;
        var taken = 0;

        // Query order = id order; deterministic tie-breaking by id.
        foreach (var monster in world.Query<ArpgMonster>())
        {
            if (taken >= 8 ||
                world.Get<ArpgMapId>(monster).Id != map ||
                !world.TryGet<Position>(monster, out var position))
                continue;
            var ai = world.Get<ArpgMonster>(monster);
            if (ai.Hp <= 0)
                continue;

            var dx = position.X < px ? px - position.X : position.X - px;
            var dy = position.Y < py ? py - position.Y : position.Y - py;
            if (dx > 24f || dy > 24f)
                continue;

            ai.Hp -= damage;
            var source = world.Get<Name>(monster).Value;
            if (ai.Hp <= 0)
            {
                if (world.TryGet<Sprite>(monster, out var sprite))
                {
                    sprite.Visible = false;
                    world.Set(monster, sprite);
                }
                world.Set(monster, ai);
                ctx.Emit("monster.died", source, null);
                world.SetResource("kills", world.GetResource<int>("kills") + 1);
                DungeonGenSystem.SpawnLoot(
                    world, $"drop_{source}", position.X, position.Y, map, ctx, rare: ai.Kind == 1);
                ctx.Emit("loot.dropped", source, null);
            }
            else
            {
                world.Set(monster, ai);
                ctx.Emit("monster.hit", source, null);
            }
            taken++;
        }

        if (taken > 0)
            ctx.Emit("player.attack", "player", new Dictionary<string, string> { ["targets"] = taken.ToString() });
    }
}

/// <summary>
/// Pickup / equip (confirm / Enter / X) and town vendor heal. Picking up a
/// stronger item auto-equips it (刷宝闭环: 刷怪 → 掉落 → 鉴定 → 比对 → 换装).
/// </summary>
public sealed class LootPickupSystem : ISystem
{
    public string Name => "loot.pickup";

    public void Tick(World world, TickContext ctx)
    {
        if (!ctx.Input.Pressed("confirm"))
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var playerSize))
            return;

        var map = world.GetResource<int>("map");
        var px = position.X + playerSize.W * 0.5f;
        var py = position.Y + playerSize.H * 0.5f;

        if (map == ArpgMaps.Town)
        {
            var vendor = world.FindByName("vendor");
            if (vendor.IsNone || !world.TryGet<Position>(vendor, out var vp))
                return;
            var dx = vp.X + 8f < px ? px - (vp.X + 8f) : vp.X + 8f - px;
            var dy = vp.Y + 8f < py ? py - (vp.Y + 8f) : vp.Y + 8f - py;
            if (dx > 24f || dy > 24f)
                return;
            var hero = world.Get<ArpgHero>(player);
            hero.Hp = hero.MaxHp;
            world.Set(player, hero);
            ctx.Emit("vendor.healed", "vendor", null);
            return;
        }

        var best = default(Entity);
        var bestDistance = 0f;
        foreach (var drop in world.Query<ArpgLoot>())
        {
            var loot = world.Get<ArpgLoot>(drop);
            if (loot.Picked != 0 || world.Get<ArpgMapId>(drop).Id != map ||
                !world.TryGet<Position>(drop, out var lp))
                continue;
            var dx = lp.X + 3f < px ? px - (lp.X + 3f) : lp.X + 3f - px;
            var dy = lp.Y + 3f < py ? py - (lp.Y + 3f) : lp.Y + 3f - py;
            var distance = dx > dy ? dx : dy;
            if (distance > 16f)
                continue;
            if (best.IsNone || distance < bestDistance)
            {
                best = drop;
                bestDistance = distance;
            }
        }

        if (best.IsNone)
            return;

        var item = world.Get<ArpgLoot>(best);
        item.Picked = 1;
        world.Set(best, item);
        if (world.TryGet<Sprite>(best, out var sprite))
        {
            sprite.Visible = false;
            world.Set(best, sprite);
        }

        var picked = new ArpgItem(item.AffixId, item.Power, item.Rare);
        var inventory = world.GetResource<ArpgInventory>("inventory");
        inventory.Items.Add(picked);
        world.SetResource("inventory", inventory);
        ctx.Emit("loot.picked", world.Get<Name>(best).Value, new Dictionary<string, string>
        {
            ["affix"] = ArpgContent.ByIndex(item.AffixId).Id,
            ["power"] = item.Power.ToString()
        });

        var equipped = world.GetResource<ArpgEquipped>("equipped");
        if (picked.Power > equipped.Item.Power)
        {
            equipped.Item = picked;
            world.SetResource("equipped", equipped);
            var hero = world.Get<ArpgHero>(player);
            hero.GearPower = picked.Power;
            hero.AffixId = picked.AffixId;
            world.Set(player, hero);
            ctx.Emit("item.equipped", "player", new Dictionary<string, string>
            {
                ["affix"] = ArpgContent.ByIndex(picked.AffixId).Id,
                ["power"] = picked.Power.ToString()
            });
        }
    }
}

/// <summary>Town portal (cancel / Escape on the dungeon): return to town to sell/heal
/// without walking back through the dungeon. Map switch #1 convenience path.</summary>
public sealed class TownPortalSystem : ISystem
{
    public string Name => "town.portal";

    public void Tick(World world, TickContext ctx)
    {
        if (world.GetResource<int>("map") != ArpgMaps.Dungeon || !ctx.Input.Pressed("cancel"))
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position))
            return;

        world.SetResource("map", ArpgMaps.Town);
        var id = world.Get<ArpgMapId>(player);
        id.Id = ArpgMaps.Town;
        world.Set(player, id);
        position.X = ArpgGame.TownSpawnX;
        position.Y = ArpgGame.TownSpawnY;
        world.Set(player, position);
        world.SetResource("camx", 0f);
        world.SetResource("camy", 0f);
        ctx.Emit("portal.used", "player", new Dictionary<string, string> { ["map"] = "town" });
    }
}

/// <summary>Door switch: current-map door overlap teleports the player to the
/// target map's entry, flips map + MapId and emits map.entered (map-switch #1).</summary>
public sealed class DoorSwitchSystem : ISystem
{
    public string Name => "door.switch";

    public void Tick(World world, TickContext ctx)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;

        var map = world.GetResource<int>("map");
        var playerRect = new RectF(position.X, position.Y, size.W, size.H);
        foreach (var door in world.Query<ArpgDoor>())
        {
            if (world.Get<ArpgMapId>(door).Id != map ||
                !world.TryGet<Position>(door, out var doorPosition) ||
                !world.TryGet<Size>(door, out var doorSize))
                continue;
            if (!Collision.AabbAabb(
                    playerRect, new RectF(doorPosition.X, doorPosition.Y, doorSize.W, doorSize.H), out _, out _))
                continue;

            var target = world.Get<ArpgDoor>(door).Target;
            world.SetResource("map", target);
            position.X = target == ArpgMaps.Dungeon
                ? world.GetResource<float>("dspawnx")
                : ArpgGame.TownSpawnX;
            position.Y = target == ArpgMaps.Dungeon
                ? world.GetResource<float>("dspawny")
                : ArpgGame.TownSpawnY;
            world.Set(player, position);
            var id = world.Get<ArpgMapId>(player);
            id.Id = target;
            world.Set(player, id);

            if (target == ArpgMaps.Dungeon)
            {
                var tiles = world.GetResource<TilemapLayers>("dungeon");
                var tileW = tiles.Width * ArpgGame.TileSize;
                var tileH = tiles.Height * ArpgGame.TileSize;
                world.SetResource("camx", SimMath.Clamp(
                    position.X + size.W * 0.5f - ArpgGame.ViewportWidth * 0.5f, 0f, tileW - ArpgGame.ViewportWidth));
                world.SetResource("camy", SimMath.Clamp(
                    position.Y + size.H * 0.5f - ArpgGame.ViewportHeight * 0.5f, 0f, tileH - ArpgGame.ViewportHeight));
            }
            else
            {
                world.SetResource("camx", 0f);
                world.SetResource("camy", 0f);
            }

            ctx.Emit("map.entered", "player", new Dictionary<string, string>
            {
                ["map"] = target == ArpgMaps.Dungeon ? "dungeon" : "town"
            });
            return;
        }
    }
}

/// <summary>Ground drops age on both maps (churn like scale-stress, preserving
/// inactive-map state across switches).</summary>
public sealed class LootTickSystem : ISystem
{
    public string Name => "loot.tick";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var drop in world.Query<ArpgLoot>())
        {
            var loot = world.Get<ArpgLoot>(drop);
            if (loot.Picked != 0)
                continue;
            loot.Age += 1;
            if (loot.Age >= loot.Ttl)
            {
                loot.Age = 0;
                if (world.TryGet<Position>(drop, out var position))
                {
                    var tiles = world.Get<ArpgMapId>(drop).Id == ArpgMaps.Dungeon
                        ? world.GetResource<TilemapLayers>("dungeon")
                        : world.GetResource<TilemapLayers>("town");
                    position.X = 16f + (drop.Id * 13 + ctx.Tick) % (int)(tiles.Width * ArpgGame.TileSize - 32f);
                    position.Y = 16f + (drop.Id * 7 + ctx.Tick) % (int)(tiles.Height * ArpgGame.TileSize - 32f);
                    world.Set(drop, position);
                }
                ctx.Emit("loot.expired", world.Get<Name>(drop).Value, null);
            }
            world.Set(drop, loot);
        }
    }
}

/// <summary>Last visibility sync before HUD projection: Sprite.Visible =
/// (MapId == current map), for every map-bound entity (map-switch #1).</summary>
public sealed class MapVisibilitySystem : ISystem
{
    public string Name => "map.visibility";

    public void Tick(World world, TickContext ctx)
    {
        var map = world.GetResource<int>("map");
        foreach (var entity in world.Query<ArpgMapId>())
        {
            if (!world.TryGet<Sprite>(entity, out var sprite))
                continue;
            var visible = world.Get<ArpgMapId>(entity).Id == map;
            // Dead monsters stay hidden even on their own map.
            if (world.Has<ArpgMonster>(entity) && world.Get<ArpgMonster>(entity).Hp <= 0)
                visible = false;
            if (world.Has<ArpgLoot>(entity) && world.Get<ArpgLoot>(entity).Picked != 0)
                visible = false;
            if (sprite.Visible != visible)
            {
                sprite.Visible = visible;
                world.Set(entity, sprite);
            }
        }
    }
}
