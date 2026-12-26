using Niantu.Core;
using Niantu.Std2D;

namespace Arpg;

/// <summary>
/// #5 minimap: game-side HUD state projection (room outlines + enemy dots),
/// not a second viewport. Every minimap quad is a normal entity whose Position
/// is projected from dungeon state on the last system of the tick; the camera
/// offset is added so FrameExtractor (which subtracts camera) draws it in fixed
/// screen space. HUD text/HP bar live here too.
/// </summary>
public sealed class HudProjectionSystem : ISystem
{
    public string Name => "hud.project";

    public void Tick(World world, TickContext ctx)
    {
        var camX = world.GetResource<float>("camx");
        var camY = world.GetResource<float>("camy");
        var map = world.GetResource<int>("map");
        var dungeon = map == ArpgMaps.Dungeon;
        var player = world.FindByName("player");
        var hero = player.IsNone ? default : world.Get<ArpgHero>(player);

        foreach (var entity in world.Query<ArpgHud>())
        {
            var role = world.Get<ArpgHud>(entity).Role;
            var name = world.Get<Name>(entity).Value;

            if (role == 3 || role == 4 || role == 5 || role == 6)
            {
                world.Set(entity, new Position { X = camX + 4f, Y = camY + (role - 3) * 8f + 12f });
                var text = world.Get<Text>(entity);
                text.Value = role switch
                {
                    3 => $"HP {hero.Hp}/{hero.MaxHp}",
                    4 => $"GEAR +{hero.GearPower} A{hero.AffixId}",
                    5 => dungeon ? "CRYPT" : "TOWN",
                    _ => $"KILL {world.GetResource<int>("kills")}"
                };
                world.Set(entity, text);
                continue;
            }

            if (!world.TryGet<Position>(entity, out var position) ||
                !world.TryGet<Sprite>(entity, out var sprite))
                continue;

            switch (role)
            {
                case 1: // hp bar background
                case 2: // hp bar fill
                {
                    position.X = camX + 4f;
                    position.Y = camY + 4f;
                    if (role == 2)
                    {
                        var size = world.Get<Size>(entity);
                        size.W = Math.Max(1f, 48f * hero.Hp / Math.Max(1, hero.MaxHp));
                        world.Set(entity, size);
                    }
                    break;
                }
                case 7: // minimap panel
                {
                    position.X = camX + ArpgGame.MiniX;
                    position.Y = camY + ArpgGame.MiniY;
                    sprite.Visible = dungeon;
                    break;
                }
                case 8: // minimap player dot
                {
                    var px = 0f;
                    var py = 0f;
                    if (!player.IsNone && world.TryGet<Position>(player, out var ppos))
                    {
                        px = ppos.X;
                        py = ppos.Y;
                    }
                    position.X = camX + ArpgGame.MiniX + px * ArpgGame.MiniScale - 1f;
                    position.Y = camY + ArpgGame.MiniY + py * ArpgGame.MiniScale - 1f;
                    sprite.Visible = dungeon;
                    break;
                }
                case 9: // minimap room outline bar
                {
                    var bar = world.Get<ArpgRoomBar>(entity);
                    var rooms = world.GetResource<ArpgRoomGrid>("rooms");
                    if (bar.Room >= rooms.Rooms.Count)
                    {
                        sprite.Visible = false;
                        break;
                    }
                    var room = rooms.Rooms[bar.Room];
                    var rx = camX + ArpgGame.MiniX + room.X * ArpgGame.TileSize * ArpgGame.MiniScale;
                    var ry = camY + ArpgGame.MiniY + room.Y * ArpgGame.TileSize * ArpgGame.MiniScale;
                    var rw = room.W * ArpgGame.TileSize * ArpgGame.MiniScale;
                    var rh = room.H * ArpgGame.TileSize * ArpgGame.MiniScale;
                    var size = world.Get<Size>(entity);
                    switch (bar.Side)
                    {
                        case 0: position.X = rx; position.Y = ry; size.W = rw; size.H = 1f; break;
                        case 1: position.X = rx + rw - 1f; position.Y = ry; size.W = 1f; size.H = rh; break;
                        case 2: position.X = rx; position.Y = ry + rh - 1f; size.W = rw; size.H = 1f; break;
                        default: position.X = rx; position.Y = ry; size.W = 1f; size.H = rh; break;
                    }
                    world.Set(entity, size);
                    sprite.Visible = dungeon;
                    break;
                }
                case 10: // minimap enemy dot
                {
                    var slot = world.Get<ArpgEnemyDot>(entity).Slot;
                    if (!dungeon || slot >= ArpgGame.MiniDotSlots)
                    {
                        sprite.Visible = false;
                        break;
                    }
                    var index = 0;
                    var found = false;
                    foreach (var monster in world.Query<ArpgMonster>())
                    {
                        if (world.Get<ArpgMapId>(monster).Id != ArpgMaps.Dungeon ||
                            world.Get<ArpgMonster>(monster).Hp <= 0 ||
                            !world.TryGet<Position>(monster, out var mp))
                            continue;
                        if (index++ != slot)
                            continue;
                        position.X = camX + ArpgGame.MiniX + mp.X * ArpgGame.MiniScale - 1f;
                        position.Y = camY + ArpgGame.MiniY + mp.Y * ArpgGame.MiniScale - 1f;
                        sprite.Color = world.Get<ArpgMonster>(monster).Kind == 1 ? 0xff9800ffu : 0xef5350ffu;
                        sprite.Visible = true;
                        found = true;
                        break;
                    }
                    if (!found)
                        sprite.Visible = false;
                    break;
                }
            }

            world.Set(entity, position);
            world.Set(entity, sprite);
        }
    }
}
