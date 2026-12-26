using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Brawler;

/// <summary>Shared accessors and constants for the beat-'em-up systems.</summary>
internal static class BrawlerAccess
{
    public static Entity Player(World world) => world.FindByName("player");

    public static uint EnemyColor(int kind) => kind switch
    {
        1 => 0xef5350ffu, // grunt
        2 => 0xab47bcffu, // brute
        _ => 0xffa726ffu  // boss
    };

    public static int WaveKinds(int wave, int index) => wave switch
    {
        1 => 1,                         // 2 grunts
        2 => index == 1 ? 2 : 1,        // grunt, brute, grunt
        _ => index switch { 0 => 2, 2 => 3, _ => 1 } // brute, grunt, boss
    };

    public static int WaveSize(int wave) => wave switch { 1 => 2, 2 => 3, _ => 3 };

    public static RectF AttackBox(Position pos, Size size, int facing, int reach)
    {
        var x = facing >= 0 ? pos.X + size.W * 0.5f : pos.X + size.W * 0.5f - reach;
        // Strict lane band: adjacent lanes (28 px apart) never overlap this box.
        return new RectF(x, pos.Y - 1f, reach, size.H + 2f);
    }

    public static void SyncEnemySprite(World world, Entity enemy, BrawlerFighter fighter)
    {
        if (!world.TryGet<Sprite>(enemy, out var sprite)) return;
        var visible = fighter.Hp > 0;
        var color = fighter.HitFlash > 0 ? 0xffffffffu : EnemyColor(fighter.Kind);
        if (sprite.Visible != visible || sprite.Color != color)
        {
            sprite.Visible = visible;
            sprite.Color = color;
            world.Set(enemy, sprite);
        }
    }
}

/// <summary>Hitstop countdown: while hitstop > 0 all gameplay systems freeze; this system still advances.</summary>
public sealed class HitstopSystem : ISystem
{
    public string Name => "hitstop.tick";

    public void Tick(World world, TickContext ctx)
    {
        var hitstop = world.GetResource<int>("hitstop");
        if (hitstop > 0) world.SetResource("hitstop", hitstop - 1);
    }
}

/// <summary>Player lane movement, dash, guard and 3-hit combo startup.</summary>
public sealed class PlayerControlSystem : ISystem
{
    public string Name => "player.control";

    public void Tick(World world, TickContext ctx)
    {
        if (BrawlerRules.Frozen(world)) return;
        var player = BrawlerAccess.Player(world);
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size) ||
            !world.TryGet<BrawlerFighter>(player, out var fighter))
            return;

        fighter.ComboWindow = Math.Max(0, fighter.ComboWindow - 1);
        fighter.Stun = Math.Max(0, fighter.Stun - 1);
        fighter.Invuln = Math.Max(0, fighter.Invuln - 1);
        fighter.Cooldown = Math.Max(0, fighter.Cooldown - 1);
        fighter.HitFlash = Math.Max(0, fighter.HitFlash - 1);
        var dash = Math.Max(0, world.GetResource<int>("dash") - 1);
        var dashCooldown = Math.Max(0, world.GetResource<int>("dashCooldown") - 1);

        if (fighter.AttackTimer > 0) fighter.AttackTimer--;
        if (fighter.AttackTimer == 0 && fighter.ComboWindow == 0)
        {
            fighter.ComboStep = 0;
            if (world.GetResource<int>("combo") != 0) world.SetResource("combo", 0);
        }

        if (fighter.Stun == 0)
        {
            var dx = (ctx.Input.IsDown("move.right") ? 1 : 0) - (ctx.Input.IsDown("move.left") ? 1 : 0);
            var dy = (ctx.Input.IsDown("move.down") ? 1 : 0) - (ctx.Input.IsDown("move.up") ? 1 : 0);
            var speedX = dash > 0 ? BrawlerRules.DashSpeed
                : fighter.AttackTimer > 0 ? 1 : BrawlerRules.PlayerSpeedX;

            if (dash > 0)
            {
                position.X += fighter.Facing * speedX;
            }
            else
            {
                position.X += dx * speedX;
                position.Y += dy * BrawlerRules.PlayerSpeedY;
                if (dx != 0 && fighter.AttackTimer == 0) fighter.Facing = dx > 0 ? 1 : -1;
            }
            position.X = SimMath.Clamp(position.X, 4f, BrawlerRules.WorldWidth - 4f - size.W);
            position.Y = SimMath.Clamp(position.Y, BrawlerRules.BandTop, BrawlerRules.BandBottom);

            if (dash == 0 && fighter.AttackTimer == 0 && fighter.Stun == 0 &&
                ctx.Input.Pressed("confirm") && dashCooldown == 0)
            {
                dash = BrawlerRules.DashTicks;
                dashCooldown = BrawlerRules.DashCooldown;
                ctx.Emit("player.dash", "player", null);
            }
            if (dash == 0 && fighter.AttackTimer == 0 && ctx.Input.Pressed("jump"))
            {
                fighter.ComboStep = fighter.ComboWindow > 0 && fighter.ComboStep < 3
                    ? fighter.ComboStep + 1 : 1;
                fighter.ComboWindow = BrawlerRules.ComboWindow + BrawlerRules.SwingTicks;
                fighter.AttackTimer = BrawlerRules.SwingTicks;
                fighter.AttackKind = fighter.ComboStep;
                var swingId = world.GetResource<int>("swingId") + 1;
                world.SetResource("swingId", swingId);
                world.SetResource("combo", fighter.ComboStep);
                ctx.Emit("combo.start", "player", new Dictionary<string, string>
                {
                    ["step"] = fighter.ComboStep.ToString()
                });
            }
        }

        world.SetResource("dash", dash);
        world.SetResource("dashCooldown", dashCooldown);
        world.Set(player, position);
        world.Set(player, fighter);
        if (world.TryGet<Sprite>(player, out var sprite))
        {
            var color = fighter.HitFlash > 0 ? 0xffffffffu : 0x4fc3f7ffu;
            if (sprite.Color != color)
            {
                sprite.Color = color;
                world.Set(player, sprite);
            }
        }
    }
}

/// <summary>Wave enemies seek the player on the lane band and swing when aligned.</summary>
public sealed class EnemyAiSystem : ISystem
{
    public string Name => "enemy.ai";

    public void Tick(World world, TickContext ctx)
    {
        if (BrawlerRules.Frozen(world)) return;
        var player = BrawlerAccess.Player(world);
        if (player.IsNone || !world.TryGet<Position>(player, out var ppos) ||
            !world.TryGet<Size>(player, out var psize))
            return;
        var pCenterX = ppos.X + psize.W * 0.5f;
        var pCenterY = ppos.Y + psize.H * 0.5f;

        foreach (var enemy in world.Query<BrawlerFighter>())
        {
            var fighter = world.Get<BrawlerFighter>(enemy);
            if (fighter.Team != 1 || fighter.Hp <= 0) continue;
            if (!world.TryGet<Position>(enemy, out var pos) || !world.TryGet<Size>(enemy, out var size))
                continue;

            fighter.Stun = Math.Max(0, fighter.Stun - 1);
            fighter.Invuln = Math.Max(0, fighter.Invuln - 1);
            fighter.Cooldown = Math.Max(0, fighter.Cooldown - 1);
            fighter.HitFlash = Math.Max(0, fighter.HitFlash - 1);
            if (fighter.AttackTimer > 0) fighter.AttackTimer--;

            var centerX = pos.X + size.W * 0.5f;
            var centerY = pos.Y + size.H * 0.5f;
            var dx = pCenterX - centerX;
            var dy = pCenterY - centerY;
            fighter.Facing = dx >= 0f ? 1 : -1;

            if (fighter.Stun == 0 && fighter.AttackTimer == 0)
            {
                if (MathF.Abs(dx) > 15f)
                {
                    var step = fighter.Speed * 0.1f * (dx > 0f ? 1f : -1f);
                    var blocked = false;
                    if (MathF.Abs(dy) < 8f)
                    {
                        foreach (var other in world.Query<BrawlerFighter>())
                        {
                            if (other == enemy) continue;
                            var of = world.Get<BrawlerFighter>(other);
                            if (of.Team != 1 || of.Hp <= 0 || !world.TryGet<Position>(other, out var op))
                                continue;
                            if (MathF.Abs(op.X - (pos.X + step)) < 10f && MathF.Abs(op.Y - pos.Y) < 8f)
                            {
                                blocked = true;
                                break;
                            }
                        }
                    }
                    if (!blocked) pos.X += step;
                }
                if (MathF.Abs(dy) > 3f)
                    pos.Y += (dy > 0f ? 1f : -1f) * 0.6f;

                pos.X = SimMath.Clamp(pos.X, 4f, BrawlerRules.WorldWidth - 4f - size.W);
                pos.Y = SimMath.Clamp(pos.Y, BrawlerRules.BandTop, BrawlerRules.BandBottom);

                if (MathF.Abs(dx) <= 18f && MathF.Abs(dy) <= 4f && fighter.Cooldown == 0)
                {
                    fighter.AttackTimer = 6;
                    fighter.AttackKind = 4;
                    fighter.Cooldown = 40 + fighter.Kind * 5;
                    ctx.Emit("enemy.swing", world.TryGetNameById(enemy.Id) ?? "enemy", null);
                }
            }

            world.Set(enemy, pos);
            world.Set(enemy, fighter);
            BrawlerAccess.SyncEnemySprite(world, enemy, fighter);
        }
    }
}

/// <summary>Active melee frames: combo hits, hitstop, knockback, guard and damage.</summary>
public sealed class CombatResolveSystem : ISystem
{
    public string Name => "combat.resolve";

    public void Tick(World world, TickContext ctx)
    {
        if (BrawlerRules.Frozen(world)) return;
        var player = BrawlerAccess.Player(world);
        if (player.IsNone || !world.TryGet<Position>(player, out var ppos) ||
            !world.TryGet<Size>(player, out var psize) ||
            !world.TryGet<BrawlerFighter>(player, out var pf))
            return;

        var swingId = world.GetResource<int>("swingId");
        var hitstop = 0;

        // Player combo active frames 1..3 of the 5-tick swing.
        var pSwingTick = BrawlerRules.SwingTicks - pf.AttackTimer;
        if (pf.AttackTimer > 0 && pSwingTick >= 1 && pSwingTick <= 3)
        {
            var reach = BrawlerRules.ComboReach(pf.ComboStep);
            var box = BrawlerAccess.AttackBox(ppos, psize, pf.Facing, reach);
            foreach (var enemy in world.Query<BrawlerFighter>())
            {
                var ef = world.Get<BrawlerFighter>(enemy);
                if (ef.Team != 1 || ef.Hp <= 0 || ef.LastSwing == swingId) continue;
                if (!world.TryGet<Position>(enemy, out var epos) || !world.TryGet<Size>(enemy, out var esize))
                    continue;
                if (!Collision.AabbAabb(box, new RectF(epos.X, epos.Y, esize.W, esize.H), out _, out _))
                    continue;

                var damage = BrawlerRules.ComboDamage(pf.ComboStep);
                ef.LastSwing = swingId;
                ef.Hp = Math.Max(0, ef.Hp - damage);
                ef.Stun = pf.ComboStep == 3 ? 10 : 6;
                ef.HitFlash = 4;
                epos.X = SimMath.Clamp(
                    epos.X + pf.Facing * (pf.ComboStep == 3 ? 9f : 5f),
                    4f, BrawlerRules.WorldWidth - 4f - esize.W);
                world.Set(enemy, epos);
                world.Set(enemy, ef);
                BrawlerAccess.SyncEnemySprite(world, enemy, ef);

                var name = world.TryGetNameById(enemy.Id) ?? "enemy";
                hitstop = Math.Max(hitstop, BrawlerRules.ComboHitstop(pf.ComboStep));
                world.SetResource("score", world.GetResource<int>("score") + damage * 10);
                world.SetResource("comboHits", world.GetResource<int>("comboHits") + 1);
                ctx.Emit("combo.hit", name, new Dictionary<string, string>
                {
                    ["step"] = pf.ComboStep.ToString(), ["damage"] = damage.ToString()
                });
                if (ef.Hp <= 0)
                {
                    world.SetResource("kills", world.GetResource<int>("kills") + 1);
                    world.SetResource("score", world.GetResource<int>("score") + ef.Kind * 100);
                    ctx.Emit("enemy.down", name, null);
                }
            }
        }

        // Enemy active frames 2..3 of the 6-tick swing.
        foreach (var enemy in world.Query<BrawlerFighter>())
        {
            var ef = world.Get<BrawlerFighter>(enemy);
            if (ef.Team != 1 || ef.Hp <= 0 || ef.AttackTimer <= 0 || ef.AttackKind != 4) continue;
            var eSwingTick = 6 - ef.AttackTimer;
            if (eSwingTick < 2 || eSwingTick > 3) continue;
            if (!world.TryGet<Position>(enemy, out var epos) || !world.TryGet<Size>(enemy, out var esize))
                continue;
            var box = BrawlerAccess.AttackBox(epos, esize, ef.Facing, 16);
            if (!Collision.AabbAabb(box, new RectF(ppos.X, ppos.Y, psize.W, psize.H), out _, out _))
                continue;

            if (pf.Invuln > 0) continue;
            var guarding = ctx.Input.IsDown("cancel") && pf.AttackTimer == 0;
            var damage = guarding ? Math.Max(1, ef.Damage / 2) : ef.Damage;
            pf.Hp = Math.Max(0, pf.Hp - damage);
            pf.Stun = 6;
            pf.Invuln = 18;
            pf.HitFlash = 4;
            ppos.X = SimMath.Clamp(
                ppos.X + ef.Facing * 4f, 4f, BrawlerRules.WorldWidth - 4f - psize.W);
            world.Set(player, ppos);
            world.Set(player, pf);
            world.SetResource("playerHp", pf.Hp);
            ctx.Emit(guarding ? "player.guard" : "player.hit", "player", new Dictionary<string, string>
            {
                ["damage"] = damage.ToString()
            });
            if (pf.Hp <= 0)
            {
                world.SetResource("stage", 2);
                ctx.Emit("player.down", "player", null);
                break;
            }
        }

        if (hitstop > 0) world.SetResource("hitstop", hitstop);
    }
}

/// <summary>SimRng-spawned wave orchestration: 3 waves, 8 enemies, victory on clear.</summary>
public sealed class WaveSpawnSystem : ISystem
{
    public string Name => "wave.spawn";

    public void Tick(World world, TickContext ctx)
    {
        if (BrawlerRules.Frozen(world)) return;
        var alive = AliveCount(world);
        world.SetResource("enemiesAlive", alive);

        var wave = world.GetResource<int>("wave");
        if (wave == BrawlerRules.WaveCount)
        {
            if (alive == 0)
            {
                world.SetResource("stage", 1);
                ctx.Emit("stage.clear", "world", null);
            }
            return;
        }

        if (alive > 0)
        {
            world.SetResource("waveDelay", 0);
            return;
        }

        var delay = world.GetResource<int>("waveDelay") + 1;
        if (delay < BrawlerRules.WaveDelay)
        {
            world.SetResource("waveDelay", delay);
            return;
        }

        wave++;
        world.SetResource("wave", wave);
        world.SetResource("waveDelay", 0);
        SpawnWave(world, ctx, wave);
        world.SetResource("enemiesAlive", AliveCount(world));
    }

    private static int AliveCount(World world)
    {
        var count = 0;
        foreach (var entity in world.Query<BrawlerFighter>())
        {
            var fighter = world.Get<BrawlerFighter>(entity);
            if (fighter.Team == 1 && fighter.Hp > 0) count++;
        }
        return count;
    }

    private static void SpawnWave(World world, TickContext ctx, int wave)
    {
        var rng = world.GetResource<SimRng>("rng");
        var camx = world.GetResource<float>("camx");
        var size = BrawlerAccess.WaveSize(wave);
        for (var i = 0; i < size; i++)
        {
            var kind = BrawlerAccess.WaveKinds(wave, i);
            var stats = BrawlerRules.EnemyStats(kind);
            var lane = rng.NextInt(0, BrawlerRules.LaneCount);
            var jitter = rng.NextInt(0, 5) - 2;

            var entity = world.Create();
            var name = $"enemy_w{wave}_{i}";
            world.Set(entity, new Name { Value = name });
            world.Set(entity, new Position
            {
                X = camx + BrawlerGame.ViewportWidth + 8f + i * 18f + jitter,
                Y = BrawlerRules.LaneFeet(lane) - 14f
            });
            world.Set(entity, new Size { W = 10f, H = 14f });
            world.Set(entity, new Sprite
            {
                Color = BrawlerAccess.EnemyColor(kind), Layer = 3, Visible = true, Alpha = 1f
            });
            world.Set(entity, new YSort { Mode = 0 });
            world.Set(entity, new BrawlerFighter
            {
                Hp = stats.Hp,
                MaxHp = stats.Hp,
                Team = 1,
                Kind = kind,
                Facing = -1,
                Speed = stats.Speed,
                Damage = stats.Damage
            });
            ctx.Emit("enemy.spawn", name, new Dictionary<string, string>
            {
                ["wave"] = wave.ToString(), ["kind"] = kind.ToString(), ["lane"] = lane.ToString()
            });
        }
        world.SetResource("rng", rng);
        ctx.Emit("wave.started", "world", new Dictionary<string, string>
        {
            ["wave"] = wave.ToString(), ["count"] = size.ToString()
        });
    }
}

/// <summary>Horizontal force-scroll camera clamped to the 640px street.</summary>
public sealed class CameraFollowSystem : ISystem
{
    public string Name => "camera.follow";

    public void Tick(World world, TickContext ctx)
    {
        var player = BrawlerAccess.Player(world);
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return;
        world.SetResource("camx", SimMath.Clamp(
            position.X + size.W * 0.5f - BrawlerGame.ViewportWidth * 0.5f,
            0f, BrawlerRules.WorldWidth - BrawlerGame.ViewportWidth));
        world.SetResource("camy", 0f);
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
        var label = world.GetResource<int>("stage") switch
        {
            1 => "CLEAR",
            2 => "DOWN",
            _ => "FIGHT"
        };
        SetHud(world, "hud_hp", 4f, 4f,
            $"HP{world.GetResource<int>("playerHp"),3} W{world.GetResource<int>("wave")}/3 " +
            $"K{world.GetResource<int>("kills"),1}/{BrawlerRules.TotalEnemies} " +
            $"SC{world.GetResource<int>("score"),4}",
            camx, camy);
        SetHud(world, "hud_combo", 4f, 12f,
            $"C{world.GetResource<int>("combo")} HITS{world.GetResource<int>("comboHits"),2} " +
            $"STOP{world.GetResource<int>("hitstop")} {label}",
            camx, camy);
        SetHud(world, "hud_hint", 4f, 20f, "Z:PUNCH X:DASH ESC:GUARD", camx, camy);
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
