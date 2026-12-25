using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Generated;
using Niantu.Games;
using Niantu.Std2D;

namespace MapSwitch;

// Spike components (docs/requirements-breakdown.md gap #1). The [Component]
// attribute drives the codec generator (Niantu.CodeGen, referenced as an
// analyzer): the codecs land in Niantu.Generated.

/// <summary>
/// Which map an entity lives on (0 = farm, 1 = mine). Maps share one
/// coordinate space (map-local: every grid is anchored at the world origin,
/// see FrameExtractor.ExtractTiles), so MapId is what keeps them apart: every
/// system that touches entities filters on it, and map.visibility flips
/// Sprite.Visible so the inactive map cannot leak into the frame.
/// </summary>
[Component("MapId")]
public struct MapId
{
    public int Id;
}

/// <summary>
/// Crop age in ticks. Grows every tick no matter which map the player is on —
/// cross-map state preservation is one of the spike's regression checks.
/// </summary>
[Component("Growth")]
public struct Growth
{
    public int Ticks;
}

/// <summary>Breakable mine rock; the act key chips one hit point.</summary>
[Component("Rock")]
public struct Rock
{
    public int Hp;
}

/// <summary>
/// Bounces between MinX and MaxX at Speed px/tick (mine monster). The patrol
/// keeps running while the player is on the other map.
/// </summary>
[Component("Patrol")]
public struct Patrol
{
    public float MinX;
    public float MaxX;
    public float Speed;
    public float Dir;
}

/// <summary>Map switch trigger: entering it teleports the player to Map (0 = farm, 1 = mine).</summary>
[Component("Door")]
public struct Door
{
    public int Map;
}

/// <summary>Which map the player is on: 0 = farm, 1 = mine. Scalar resource ("map").</summary>
public static class Maps
{
    public const int Farm = 0;
    public const int Mine = 1;

    /// <summary>The tile stack of the map the player is currently on.</summary>
    public static TilemapLayers Current(World world) =>
        world.GetResource<int>("map") == Farm
            ? world.GetResource<TilemapLayers>("farm")
            : world.GetResource<TilemapLayers>("mine");
}

/// <summary>
/// Four-way movement, speed-limited, against the current map's colliding tile
/// layers. Axis-separated move + revert on overlap = the nearest-face push-out
/// lesson from scope.md (a velocity-directed push squeezes through walls).
/// </summary>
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

        var tiles = Maps.Current(world);

        if (dx != 0)
        {
            var oldX = position.X;
            position.X += dx * MapSwitchGame.PlayerSpeed;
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
            position.Y += dy * MapSwitchGame.PlayerSpeed;
            world.Set(player, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.Y = oldY;
                world.Set(player, position);
            }
        }
    }
}

/// <summary>
/// Crops age every tick, on either map. Deliberately unfiltered: inactive-map
/// state must keep evolving (that is the state-preservation contract).
/// </summary>
public sealed class CropGrowSystem : ISystem
{
    public string Name => "crop.grow";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var crop in world.Query<Growth>())
        {
            var growth = world.Get<Growth>(crop);
            growth.Ticks += 1;
            world.Set(crop, growth);
        }
    }
}

/// <summary>
/// Mine monster patrols its lane, on either map. Unfiltered like crop.grow:
/// the other map keeps simulating while the player is away.
/// </summary>
public sealed class MonsterPatrolSystem : ISystem
{
    public string Name => "monster.patrol";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var monster in world.Query<Patrol>())
        {
            if (!world.TryGet<Position>(monster, out var position))
                continue;

            var patrol = world.Get<Patrol>(monster);
            position.X += patrol.Speed * patrol.Dir;
            if (position.X <= patrol.MinX)
            {
                position.X = patrol.MinX;
                patrol.Dir = 1f;
            }
            else if (position.X >= patrol.MaxX)
            {
                position.X = patrol.MaxX;
                patrol.Dir = -1f;
            }

            world.Set(monster, position);
            world.Set(monster, patrol);
        }
    }
}

/// <summary>
/// One act press does one thing per map: on the farm it tills the soil tile
/// under the player (a tile mutation that must survive map switches and
/// replays); in the mine it chips the nearest alive rock within 24px. Both
/// branches filter on MapId — the maps share coordinates, so an unfiltered
/// query could reach the invisible other map (the leak this spike exists to
/// prevent).
/// </summary>
public sealed class PlayerActSystem : ISystem
{
    public string Name => "player.act";

    public void Tick(World world, TickContext ctx)
    {
        if (!ctx.Input.Pressed("act"))
            return;

        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;

        if (world.GetResource<int>("map") == Maps.Farm)
        {
            var farm = world.GetResource<TilemapLayers>("farm");
            var tx = (int)((position.X + size.W * 0.5f) / MapSwitchGame.TileSize);
            var ty = (int)((position.Y + size.H * 0.5f) / MapSwitchGame.TileSize);
            if (farm.Layer(1).TileAt(tx, ty) == 0 && farm.Layer(2).TileAt(tx, ty) == 0)
            {
                farm.SetTile(2, tx, ty, 1);
                ctx.Emit("soil.tilled", "player", new Dictionary<string, string> { ["tile"] = $"{tx},{ty}" });
            }

            return;
        }

        // Nearest alive rock on the mine map by Chebyshev distance (no sqrt:
        // the simulation math contract bans transcendentals). Query order =
        // spawn order, so ties resolve deterministically.
        var px = position.X + size.W * 0.5f;
        var py = position.Y + size.H * 0.5f;
        var best = default(Entity);
        var bestDistance = 0f;
        foreach (var rock in world.Query<Rock>())
        {
            if (world.Get<Rock>(rock).Hp <= 0 ||
                world.Get<MapId>(rock).Id != Maps.Mine ||
                !world.TryGet<Position>(rock, out var rockPosition) ||
                !world.TryGet<Size>(rock, out var rockSize))
                continue;

            var dx = rockPosition.X + rockSize.W * 0.5f - px;
            if (dx < 0f) dx = -dx;
            var dy = rockPosition.Y + rockSize.H * 0.5f - py;
            if (dy < 0f) dy = -dy;
            var distance = dx > dy ? dx : dy;
            if (distance > 24f)
                continue;

            if (best.IsNone || distance < bestDistance)
            {
                best = rock;
                bestDistance = distance;
            }
        }

        if (best.IsNone)
            return;

        var hit = world.Get<Rock>(best);
        hit.Hp -= 1;
        world.Set(best, hit);

        var source = world.Get<Name>(best).Value;
        if (hit.Hp == 0)
        {
            if (world.TryGet<Sprite>(best, out var sprite))
            {
                sprite.Visible = false;
                world.Set(best, sprite);
            }

            ctx.Emit("rock.broken", source, null);
        }
        else
        {
            ctx.Emit("rock.hit", source, null);
        }
    }
}

/// <summary>
/// Overlapping a door of the current map switches maps: the map resource
/// flips, the player teleports to the spawn beside the target door (never on
/// top of it — that would ping-pong) and picks up the target MapId, and a
/// map.entered event records the switch. Runs after movement, so a same-tick
/// arrival counts. Doors of the other map are filtered out — the maps share
/// coordinates.
/// </summary>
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
        foreach (var door in world.Query<Door>())
        {
            if (world.Get<MapId>(door).Id != map ||
                !world.TryGet<Position>(door, out var doorPosition) ||
                !world.TryGet<Size>(door, out var doorSize))
                continue;

            if (!Collision.AabbAabb(
                    playerRect, new RectF(doorPosition.X, doorPosition.Y, doorSize.W, doorSize.H), out _, out _))
                continue;

            var target = world.Get<Door>(door).Map;
            world.SetResource("map", target);
            position.X = target == Maps.Mine ? MapSwitchGame.MineSpawnX : MapSwitchGame.FarmSpawnX;
            position.Y = MapSwitchGame.SpawnY;
            world.Set(player, position);
            var id = world.Get<MapId>(player);
            id.Id = target;
            world.Set(player, id);
            ctx.Emit("map.entered", "player", new Dictionary<string, string>
            {
                ["map"] = target == Maps.Mine ? "mine" : "farm"
            });
            return;
        }
    }
}

/// <summary>
/// Last system of the tick: Sprite.Visible = (entity's MapId == current map).
/// The inactive map is hidden, not offscreen — the maps share one coordinate
/// space — so why-not-visible reports "Invisible" for other-map entities and
/// what-at can never hit them. Runs after door.switch, so a switch takes
/// effect in the same tick.
/// </summary>
public sealed class MapVisibilitySystem : ISystem
{
    public string Name => "map.visibility";

    public void Tick(World world, TickContext ctx)
    {
        var map = world.GetResource<int>("map");
        foreach (var entity in world.Query<MapId>())
        {
            if (!world.TryGet<Sprite>(entity, out var sprite))
                continue;

            var visible = world.Get<MapId>(entity).Id == map;
            if (sprite.Visible != visible)
            {
                sprite.Visible = visible;
                world.Set(entity, sprite);
            }
        }
    }
}

/// <summary>
/// Two-map spike for the multi-map convention (docs/requirements-breakdown.md
/// gap #1). Verified finding: tile grids are anchored at the world origin
/// (FrameExtractor.ExtractTiles computes tileX * tileSize - camera.X), so
/// maps cannot be spatially separated in world space — the camera move that
/// takes the entities offscreen takes the tiles with it. The convention that
/// works with the current API is map-local coordinate spaces: both maps live
/// at (0,0) in one World, every entity carries MapId, systems filter on it,
/// map.visibility hides the inactive map, and switching = flip the map
/// resource + teleport the player to the target map's entry. State stays
/// preserved and simulated on both maps at all times (snapshot/replay clean).
/// </summary>
public sealed class MapSwitchGame : IGame
{
    public const string GameId = "example.mapswitch";
    public const int ViewportWidth = 320;
    public const int ViewportHeight = 180;

    public const int MapWidth = 20;
    public const int MapHeight = 11;
    public const float TileSize = 16f;
    public const float PlayerSpeed = 4f;

    /// <summary>Spawn beside the target door, never overlapping it.</summary>
    public const float FarmSpawnX = 256f;
    public const float MineSpawnX = 32f;
    public const float SpawnY = 84f;

    // Per-layer flat colours (no tileset: the spike verifies state, not art).
    private static readonly uint[] FarmColors = { 0x2e7d32ffu, 0x795548ffu, 0x4e342effu };
    private static readonly uint[] MineColors = { 0x37474fffu, 0x90a4aeffu };

    public string Id => GameId;

    int IGame.ViewportWidth => ViewportWidth;
    int IGame.ViewportHeight => ViewportHeight;

    public IReadOnlyList<string> Actions { get; } =
        new[] { "move.left", "move.right", "move.up", "move.down", "act" };

    public ComponentCatalog CreateCatalog()
    {
        // Registration order is part of the canonical snapshot format.
        var catalog = new ComponentCatalog();
        catalog.Register(new PositionCodec());
        catalog.Register(new SizeCodec());
        catalog.Register(new SpriteCodec());
        catalog.Register(new MapIdCodec());
        catalog.Register(new GrowthCodec());
        catalog.Register(new RockCodec());
        catalog.Register(new PatrolCodec());
        catalog.Register(new DoorCodec());
        return catalog;
    }

    public World CreateWorld()
    {
        var world = new World(CreateCatalog());
        world.DeclareResource("farm", BuildFarm(), TilemapLayers.Codec);
        world.DeclareResource("mine", BuildMine(), TilemapLayers.Codec);
        world.DeclareResource("map", Maps.Farm);
        return world;
    }

    public Schedule CreateSchedule(IReadOnlyList<string>? systems = null)
    {
        systems ??= new[]
        {
            "player.move", "crop.grow", "monster.patrol", "player.act", "door.switch", "map.visibility"
        };
        var schedule = new Schedule();
        foreach (var name in systems)
        {
            schedule.Add(name switch
            {
                "player.move" => new PlayerMoveSystem(),
                "crop.grow" => new CropGrowSystem(),
                "monster.patrol" => new MonsterPatrolSystem(),
                "player.act" => new PlayerActSystem(),
                "door.switch" => new DoorSwitchSystem(),
                "map.visibility" => new MapVisibilitySystem(),
                _ => throw new GameQueryException(
                    $"unknown system '{name}'; known systems: player.move, crop.grow, monster.patrol, " +
                    "player.act, door.switch, map.visibility")
            });
        }

        return schedule;
    }

    public void Populate(World world)
    {
        // Spawn order is the snapshot/query order; keep it stable. Farm
        // entities carry MapId 0, mine entities MapId 1.
        var player = world.Create();
        world.Set(player, new Name { Value = "player" });
        world.Set(player, new Position { X = 32f, Y = SpawnY });
        world.Set(player, new Size { W = 8f, H = 8f });
        world.Set(player, new Sprite { Color = 0xffcc44ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(player, new MapId { Id = Maps.Farm });

        var crop1 = world.Create();
        world.Set(crop1, new Name { Value = "crop1" });
        world.Set(crop1, new Position { X = 64f, Y = 48f });
        world.Set(crop1, new Size { W = 8f, H = 8f });
        world.Set(crop1, new Sprite { Color = 0x66bb6affu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(crop1, new MapId { Id = Maps.Farm });
        world.Set(crop1, new Growth { Ticks = 0 });

        var crop2 = world.Create();
        world.Set(crop2, new Name { Value = "crop2" });
        world.Set(crop2, new Position { X = 96f, Y = 48f });
        world.Set(crop2, new Size { W = 8f, H = 8f });
        world.Set(crop2, new Sprite { Color = 0x66bb6affu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(crop2, new MapId { Id = Maps.Farm });
        world.Set(crop2, new Growth { Ticks = 0 });

        // Farm-side landmark: the pixel-check anchor that proves "the sign owns
        // this pixel on the farm" and, on the mine map, that it does not.
        var sign = world.Create();
        world.Set(sign, new Name { Value = "sign" });
        world.Set(sign, new Position { X = 200f, Y = 40f });
        world.Set(sign, new Size { W = 8f, H = 8f });
        world.Set(sign, new Sprite { Color = 0xeeeeeeffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(sign, new MapId { Id = Maps.Farm });

        var doorMine = world.Create();
        world.Set(doorMine, new Name { Value = "door.mine" });
        world.Set(doorMine, new Position { X = 272f, Y = 80f });
        world.Set(doorMine, new Size { W = 16f, H = 16f });
        world.Set(doorMine, new Sprite { Color = 0x42a5f5ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(doorMine, new MapId { Id = Maps.Farm });
        world.Set(doorMine, new Door { Map = Maps.Mine });

        var monster = world.Create();
        world.Set(monster, new Name { Value = "m1" });
        world.Set(monster, new Position { X = 64f, Y = 144f });
        world.Set(monster, new Size { W = 8f, H = 8f });
        world.Set(monster, new Sprite { Color = 0xef5350ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(monster, new MapId { Id = Maps.Mine });
        world.Set(monster, new Patrol { MinX = 32f, MaxX = 256f, Speed = 1f, Dir = 1f });

        var rock1 = world.Create();
        world.Set(rock1, new Name { Value = "rock1" });
        world.Set(rock1, new Position { X = 144f, Y = 80f });
        world.Set(rock1, new Size { W = 16f, H = 16f });
        world.Set(rock1, new Sprite { Color = 0xbdbdbdffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(rock1, new MapId { Id = Maps.Mine });
        world.Set(rock1, new Rock { Hp = 2 });

        var rock2 = world.Create();
        world.Set(rock2, new Name { Value = "rock2" });
        world.Set(rock2, new Position { X = 96f, Y = 80f });
        world.Set(rock2, new Size { W = 16f, H = 16f });
        world.Set(rock2, new Sprite { Color = 0xbdbdbdffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(rock2, new MapId { Id = Maps.Mine });
        world.Set(rock2, new Rock { Hp = 2 });

        var doorFarm = world.Create();
        world.Set(doorFarm, new Name { Value = "door.farm" });
        world.Set(doorFarm, new Position { X = 16f, Y = 80f });
        world.Set(doorFarm, new Size { W = 16f, H = 16f });
        world.Set(doorFarm, new Sprite { Color = 0x42a5f5ffu, Layer = 2, Visible = true, Alpha = 1f });
        world.Set(doorFarm, new MapId { Id = Maps.Mine });
        world.Set(doorFarm, new Door { Map = Maps.Farm });
    }

    /// <summary>
    /// Only the current map's tile layers are submitted ("换渲染层"): the other
    /// map's tiles cannot leak. The camera stays at the origin — maps are
    /// map-local coordinate spaces; scrolling inside one map is a camera move
    /// within that space and works unchanged.
    /// </summary>
    public DrawList ExtractFrame(World world, TextureStore? textures = null, FontStore? fonts = null)
    {
        var tiles = Maps.Current(world);
        var colors = world.GetResource<int>("map") == Maps.Farm ? FarmColors : MineColors;

        var layers = new List<TilemapRenderLayer>(tiles.LayerCount);
        for (var i = 0; i < tiles.LayerCount; i++)
            layers.Add(new TilemapRenderLayer(tiles.Layer(i), tileset: null, orientations: null, color: colors[i]));

        return FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, layers, textures, fonts);
    }

    public VisibilityReport DiagnoseVisibility(World world, DrawList frame, string entityName) =>
        FrameExtractor.Diagnose(world, frame, entityName);

    public Dictionary<string, object?> Summary(World world)
    {
        var growth = 0;
        foreach (var crop in world.Query<Growth>())
            growth += world.Get<Growth>(crop).Ticks;

        var rocks = 0;
        foreach (var rock in world.Query<Rock>())
            if (world.Get<Rock>(rock).Hp > 0)
                rocks++;

        return new()
        {
            ["map"] = world.GetResource<int>("map"),
            ["growth"] = growth,
            ["rocks"] = rocks
        };
    }

    private static TilemapLayers BuildFarm()
    {
        // Layer 0 floor (visual only), layer 1 fence (solid), layer 2 tilled
        // soil (visual only, starts empty, filled by the act key).
        var map = new TilemapLayers(MapWidth, MapHeight, TileSize, layerCount: 3);
        map.SetCollision(0, false);
        map.SetCollision(1, true);
        map.SetCollision(2, false);
        FillFloor(map, 0);
        FillBorder(map, 1);
        return map;
    }

    private static TilemapLayers BuildMine()
    {
        // Layer 0 floor (visual only), layer 1 wall (solid) = border + one
        // interior pillar at tile (11,5) that the walk script bumps into.
        var map = new TilemapLayers(MapWidth, MapHeight, TileSize, layerCount: 2);
        map.SetCollision(0, false);
        map.SetCollision(1, true);
        FillFloor(map, 0);
        FillBorder(map, 1);
        map.SetTile(1, 11, 5, 1);
        return map;
    }

    private static void FillFloor(TilemapLayers map, int layer)
    {
        for (var x = 0; x < MapWidth; x++)
            for (var y = 0; y < MapHeight; y++)
                map.SetTile(layer, x, y, 1);
    }

    private static void FillBorder(TilemapLayers map, int layer)
    {
        for (var x = 0; x < MapWidth; x++)
        {
            map.SetTile(layer, x, 0, 1);
            map.SetTile(layer, x, MapHeight - 1, 1);
        }

        for (var y = 0; y < MapHeight; y++)
        {
            map.SetTile(layer, 0, y, 1);
            map.SetTile(layer, MapWidth - 1, y, 1);
        }
    }
}
