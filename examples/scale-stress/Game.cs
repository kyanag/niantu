using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace ScaleStress;

// Benchmark components (docs/requirements-breakdown.md gap #2). The
// [Component] attribute drives the codec generator (Niantu.CodeGen,
// referenced as an analyzer): the codecs land in Niantu.Generated.

/// <summary>
/// One wandering/chasing monster. FlipIn counts down to the next wander
/// direction change (SimRng), Speed is per-tick px.
/// </summary>
[Component("Monster")]
public struct Monster
{
    public int Hp;
    public float DirX;
    public float DirY;
    public float Speed;
    public int FlipIn;
}

/// <summary>One ground drop; Age ages to Ttl, then the drop churns (expire event + reposition).</summary>
[Component("Loot")]
public struct Loot
{
    public int Age;
    public int Ttl;
}

/// <summary>Four-way movement, speed-limited, against the tile stack.</summary>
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
        if (dx == 0 && dy == 0)
            return;

        var tiles = world.GetResource<TilemapLayers>("tiles");

        if (dx != 0)
        {
            var oldX = position.X;
            position.X += dx * ScaleStressGame.PlayerSpeed;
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
            position.Y += dy * ScaleStressGame.PlayerSpeed;
            world.Set(player, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.Y = oldY;
                world.Set(player, position);
            }
        }

        position.X = SimMath.Clamp(
            position.X, ScaleStressGame.ArenaX, ScaleStressGame.ArenaX + ScaleStressGame.ViewportWidth - size.W);
        position.Y = SimMath.Clamp(
            position.Y, ScaleStressGame.ArenaY, ScaleStressGame.ArenaY + ScaleStressGame.ViewportHeight - size.H);
        world.Set(player, position);
    }
}

/// <summary>
/// The ARPG crowd system: rebuilds the broad phase every tick (281 bodies in
/// one space), then per monster: chase the player inside 128px (dominant-axis,
/// no transcendentals) or wander with a SimRng flip countdown, move with
/// tile-collision resolve, and repel from lower-id neighbours through the
/// broad phase. Query results are id-sorted, so the repel picks the same
/// neighbour every time on every platform.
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

        var tiles = world.GetResource<TilemapLayers>("tiles");

        // Broad phase rebuilt per tick — the load shape this benchmark exists
        // to measure. Local by design: it is a cache, never snapshot state.
        var hash = new SpatialHash(64f);
        var byId = new Dictionary<int, Entity>();
        foreach (var monster in world.Query<Monster>())
        {
            if (!world.TryGet<Position>(monster, out var position) || !world.TryGet<Size>(monster, out var size))
                continue;
            hash.Insert(monster.Id, new RectF(position.X, position.Y, size.W, size.H));
            byId[monster.Id] = monster;
        }

        var pcx = playerPosition.X + playerSize.W * 0.5f;
        var pcy = playerPosition.Y + playerSize.H * 0.5f;

        foreach (var monster in world.Query<Monster>())
        {
            if (!world.TryGet<Position>(monster, out var position) || !world.TryGet<Size>(monster, out var size))
                continue;

            var ai = world.Get<Monster>(monster);
            var cx = position.X + size.W * 0.5f;
            var cy = position.Y + size.H * 0.5f;
            var dxc = pcx - cx;
            if (dxc < 0f) dxc = -dxc;
            var dyc = pcy - cy;
            if (dyc < 0f) dyc = -dyc;

            if (dxc > 128f && dyc > 128f)
            {
                // Wander: flip on a SimRng countdown (deterministic stream).
                ai.FlipIn -= 1;
                if (ai.FlipIn <= 0)
                {
                    ai.FlipIn = ctx.RngInt(20, 60);
                    ai.DirX = ctx.RngInt(-1, 2);
                    ai.DirY = ctx.RngInt(-1, 2);
                }
            }
            else
            {
                ai.DirX = pcx < cx ? -1f : 1f;
                ai.DirY = pcy < cy ? -1f : 1f;
            }

            if (ai.DirX != 0f)
            {
                var oldX = position.X;
                position.X += ai.DirX * ai.Speed;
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
                position.Y += ai.DirY * ai.Speed;
                world.Set(monster, position);
                if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
                {
                    position.Y = oldY;
                    world.Set(monster, position);
                }
            }

            // Separation: repel 1px from the first overlapping lower-id
            // neighbour (id-sorted query = deterministic pick).
            var near = hash.Query(new RectF(
                position.X - 16f, position.Y - 16f, size.W + 32f, size.H + 32f));
            var self = new RectF(position.X, position.Y, size.W, size.H);
            foreach (var id in near)
            {
                if (id >= monster.Id || !byId.TryGetValue(id, out var other) ||
                    !world.TryGet<Position>(other, out var otherPosition) ||
                    !world.TryGet<Size>(other, out var otherSize))
                    continue;

                var otherRect = new RectF(otherPosition.X, otherPosition.Y, otherSize.W, otherSize.H);
                if (!self.Intersects(otherRect))
                    continue;

                var pushX = self.X + self.Width * 0.5f < otherRect.X + otherRect.Width * 0.5f ? -1f : 1f;
                var pushY = self.Y + self.Height * 0.5f < otherRect.Y + otherRect.Height * 0.5f ? -1f : 1f;
                position.X += pushX;
                position.Y += pushY;
                world.Set(monster, position);
                break;
            }

            position.X = SimMath.Clamp(
                position.X, ScaleStressGame.ArenaX, ScaleStressGame.ArenaX + ScaleStressGame.ViewportWidth - size.W);
            position.Y = SimMath.Clamp(
                position.Y, ScaleStressGame.ArenaY, ScaleStressGame.ArenaY + ScaleStressGame.ViewportHeight - size.H);
            world.Set(monster, position);
            world.Set(monster, ai);
        }
    }
}

/// <summary>
/// Ages every drop; at Ttl the drop churns (deterministic reposition + one
/// loot.expired event). Ttl 600 over a 1200-tick run = exactly two expirations
/// per drop, so the event count is derivable (400) and still stresses the
/// event pipeline at scale.
/// </summary>
public sealed class LootSystem : ISystem
{
    public string Name => "loot.tick";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var drop in world.Query<Loot>())
        {
            if (!world.TryGet<Position>(drop, out var position))
                continue;

            var loot = world.Get<Loot>(drop);
            loot.Age += 1;
            if (loot.Age >= loot.Ttl)
            {
                loot.Age = 0;
                position.X = ScaleStressGame.ArenaX + 8f + (drop.Id * 13 + ctx.Tick) % (ScaleStressGame.ViewportWidth - 16);
                position.Y = ScaleStressGame.ArenaY + 8f + (drop.Id * 7 + ctx.Tick) % (ScaleStressGame.ViewportHeight - 16);
                world.Set(drop, position);
                ctx.Emit("loot.expired", world.Get<Name>(drop).Value, null);
            }

            world.Set(drop, loot);
        }
    }
}

/// <summary>
/// One area attack every 30 ticks: broad-phase query over the 192px box
/// around the player, up to 8 monsters (id order) take one hit; at 0 hp the
/// monster recycles at full hp (steady load) and emits died.
/// </summary>
public sealed class CombatSystem : ISystem
{
    public string Name => "combat.tick";

    public void Tick(World world, TickContext ctx)
    {
        if (ctx.Tick == 0 || ctx.Tick % 30 != 0)
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var playerPosition) ||
            !world.TryGet<Size>(player, out var playerSize))
            return;

        var hash = new SpatialHash(64f);
        var byId = new Dictionary<int, Entity>();
        foreach (var monster in world.Query<Monster>())
        {
            if (!world.TryGet<Position>(monster, out var position) || !world.TryGet<Size>(monster, out var size))
                continue;
            hash.Insert(monster.Id, new RectF(position.X, position.Y, size.W, size.H));
            byId[monster.Id] = monster;
        }

        var hits = hash.Query(new RectF(
            playerPosition.X - 96f, playerPosition.Y - 96f,
            playerSize.W + 192f, playerSize.H + 192f));

        var taken = 0;
        foreach (var id in hits)
        {
            if (taken >= 8 || !byId.TryGetValue(id, out var monster))
                continue;

            var hp = world.Get<Monster>(monster);
            hp.Hp -= 1;
            if (hp.Hp <= 0)
            {
                hp.Hp = 3;
                world.Set(monster, hp);
                ctx.Emit("died", world.Get<Name>(monster).Value, null);
            }
            else
            {
                world.Set(monster, hp);
                ctx.Emit("hit", world.Get<Name>(monster).Value, null);
            }

            taken += 1;
        }
    }
}

/// <summary>
/// ARPG-scale synthetic load (docs/requirements-breakdown.md gap #2). The
/// spec sheet (§3) says 同屏怪 30–80、地面掉落物 50–200、地牢 100×100 格以上、
/// 60fps = 每 tick 16.6ms；this world takes every upper bound: 80 monsters +
/// 200 drops all on screen in one 320×180 arena, over a 128×128 tile dungeon.
/// The task set is the repeatable benchmark: behaviour locks (hash / replay /
/// event counts) plus the perf budget (throughput, duration, draw calls,
/// submit time). Everything is procedural and deterministic — no RNG beyond
/// the SimRng contract, no content loading.
/// </summary>
public sealed class ScaleStressGame : IGame
{
    public const string GameId = "example.scalestress";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    public const int MapWidth = 128;
    public const int MapHeight = 128;
    public const float TileSize = 16f;

    public const int MonsterCount = 80;
    public const int LootCount = 200;

    /// <summary>The viewport-sized arena at the map centre: everything stays on screen.</summary>
    public const float ArenaX = 864f;
    public const float ArenaY = 928f;

    public const float PlayerSpeed = 4f;

    private static readonly uint[] LayerColors = { 0x263238ffu, 0x546e7affu };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } =
        new[] { "move.left", "move.right", "move.up", "move.down" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new MonsterCodec());
        catalog.Register(new LootCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("tiles", BuildDungeon(), TilemapLayers.Codec);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[] { "player.move", "monster.ai", "loot.tick", "combat.tick" };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "player.move" => new PlayerMoveSystem(),
                "monster.ai" => new MonsterAiSystem(),
                "loot.tick" => new LootSystem(),
                "combat.tick" => new CombatSystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: player.move, monster.ai, loot.tick, combat.tick")
            });
        }

        return schedule;
    }

    public void Populate(World world)
    {
        // Spawn order is the snapshot/query order; keep it stable.
        var player = world.Create();
        world.Set(player, new Name { Value = "player" });
        world.Set(player, new Position { X = 1020f, Y = 1014f });
        world.Set(player, new Size { W = 8f, H = 8f });
        world.Set(player, new Sprite { Color = 0xffcc44ffu, Layer = 2, Visible = true, Alpha = 1f });

        for (var i = 0; i < MonsterCount; i++)
        {
            var monster = world.Create();
            world.Set(monster, new Name { Value = $"m{i:00}" });
            world.Set(monster, new Position
            {
                X = ArenaX + 16f + i % 10 * 29f,
                Y = ArenaY + 20f + i / 10 * 18f
            });
            world.Set(monster, new Size { W = 8f, H = 8f });
            world.Set(monster, new Sprite { Color = 0xef5350ffu, Layer = 2, Visible = true, Alpha = 1f });
            world.Set(monster, new Monster
            {
                Hp = 3,
                DirX = i % 2 == 0 ? 1f : -1f,
                DirY = i % 3 == 0 ? -1f : 1f,
                Speed = 1f + i % 3,
                FlipIn = 20 + i % 40
            });
        }

        for (var i = 0; i < LootCount; i++)
        {
            var drop = world.Create();
            world.Set(drop, new Name { Value = $"d{i:000}" });
            world.Set(drop, new Position
            {
                X = ArenaX + 8f + i % 20 * 15f,
                Y = ArenaY + 8f + i / 20 * 16f
            });
            world.Set(drop, new Size { W = 8f, H = 8f });
            world.Set(drop, new Sprite { Color = 0xfdd835ffu, Layer = 1, Visible = true, Alpha = 1f });
            world.Set(drop, new Loot { Age = 0, Ttl = 600 });
        }
    }

    /// <summary>
    /// Both dungeon layers go to the extractor and the camera sits on the
    /// arena: the 128×128 map is culled to the viewport window (the real
    /// ARPG shape — big map, screen-sized window) and all 281 entities are
    /// drawn every frame (the spec's 同屏 worst case).
    /// </summary>
    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null)
    {
        var tiles = world.GetResource<TilemapLayers>("tiles");
        var layers = new List<TilemapRenderLayer>(tiles.LayerCount);
        for (var i = 0; i < tiles.LayerCount; i++)
            layers.Add(new TilemapRenderLayer(tiles.Layer(i), tileset: null, orientations: null, color: LayerColors[i]));

        var camera = new Camera { X = ArenaX, Y = ArenaY };
        return FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, camera, layers, textures, fonts);
    }

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world)
    {
        var monsters = 0;
        foreach (var _ in world.Query<Monster>())
            monsters++;

        var loot = 0;
        foreach (var _ in world.Query<Loot>())
            loot++;

        return new()
        {
            ["monsters"] = monsters,
            ["loot"] = loot
        };
    }

    private static TilemapLayers BuildDungeon()
    {
        // Layer 0 floor (visual only), layer 1 wall (solid) = border pillars
        // every 24 tiles plus one interior pillar inside the arena at tile
        // (60,60), so movers actually resolve tile collisions.
        var map = new TilemapLayers(MapWidth, MapHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, true);

        for (var x = 0; x < MapWidth; x++)
            for (var y = 0; y < MapHeight; y++)
                map.SetTile(0, x, y, 1);

        for (var x = 0; x < MapWidth; x++)
        {
            map.SetTile(1, x, 0, 1);
            map.SetTile(1, x, MapHeight - 1, 1);
        }

        for (var y = 0; y < MapHeight; y++)
        {
            map.SetTile(1, 0, y, 1);
            map.SetTile(1, MapWidth - 1, y, 1);
        }

        for (var x = 12; x < MapWidth; x += 24)
            for (var y = 12; y < MapHeight; y += 24)
                map.SetTile(1, x, y, 1);

        return map;
    }
}
