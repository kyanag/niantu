using System.Globalization;
using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Party;

/// <summary>
/// Leader movement + party follow formation. Followers trail the previous
/// member along the leader's facing vector at a fixed spacing, with per-axis
/// tile collision. Frozen while a dialogue or backlog is open.
/// </summary>
public sealed class PartyMoveSystem : ISystem
{
    public string Name => "party.move";

    public void Tick(World world, TickContext ctx)
    {
        if (!DialogState.IsClosed(world))
            return;

        var leader = world.FindByName("player");
        if (leader.IsNone || !world.TryGet<Position>(leader, out var position) ||
            !world.TryGet<Size>(leader, out var size))
            return;

        var tiles = world.GetResource<TilemapLayers>("map");
        var member = world.Get<PartyMember>(leader);
        var dx = (ctx.Input.IsDown("move.right") ? 1f : 0f) - (ctx.Input.IsDown("move.left") ? 1f : 0f);
        var dy = (ctx.Input.IsDown("move.down") ? 1f : 0f) - (ctx.Input.IsDown("move.up") ? 1f : 0f);

        if (dx != 0f) member.DirX = dx;
        if (dy != 0f) member.DirY = dy;
        world.Set(leader, member);

        MoveWithCollision(world, leader, dx * PartyGame.LeaderSpeed, dy * PartyGame.LeaderSpeed, tiles);

        // Formation: player <- ally.aria <- ally.boro.
        var previous = leader;
        foreach (var follower in new[] { "ally_aria", "ally_boro" })
        {
            var entity = world.FindByName(follower);
            if (entity.IsNone || !world.TryGet<Position>(previous, out var leadPos) ||
                !world.TryGet<Position>(entity, out var pos))
                continue;
            var lead = world.Get<PartyMember>(previous);
            var targetX = leadPos.X - lead.DirX * PartyGame.FormationSpacing;
            var targetY = leadPos.Y - lead.DirY * PartyGame.FormationSpacing;
            var gapX = targetX - pos.X;
            var gapY = targetY - pos.Y;
            var stepX = Math.Abs(gapX) > 1.5f ? Math.Sign(gapX) * Math.Min(Math.Abs(gapX), PartyGame.FollowerSpeed) : 0f;
            var stepY = Math.Abs(gapY) > 1.5f ? Math.Sign(gapY) * Math.Min(Math.Abs(gapY), PartyGame.FollowerSpeed) : 0f;
            MoveWithCollision(world, entity, stepX, stepY, tiles);
            previous = entity;
        }

        // Camera follows the leader, clamped to map bounds.
        var tileW = tiles.Width * PartyGame.TileSize;
        var tileH = tiles.Height * PartyGame.TileSize;
        var posNow = world.Get<Position>(leader);
        var sz = world.Get<Size>(leader);
        world.SetResource("camx", SimMath.Clamp(
            posNow.X + sz.W * 0.5f - PartyGame.ViewportWidth * 0.5f, 0f, tileW - PartyGame.ViewportWidth));
        world.SetResource("camy", SimMath.Clamp(
            posNow.Y + sz.H * 0.5f - PartyGame.ViewportHeight * 0.5f, 0f, tileH - PartyGame.ViewportHeight));
    }

    private static void MoveWithCollision(
        World world, Entity entity, float dx, float dy, TilemapLayers tiles)
    {
        if (!world.TryGet<Position>(entity, out var position) || !world.TryGet<Size>(entity, out var size))
            return;
        var tileW = tiles.Width * PartyGame.TileSize;
        var tileH = tiles.Height * PartyGame.TileSize;

        if (dx != 0f)
        {
            var old = position.X;
            position.X = SimMath.Clamp(position.X + dx, 0f, tileW - size.W);
            world.Set(entity, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.X = old;
                world.Set(entity, position);
            }
        }
        if (dy != 0f)
        {
            var old = position.Y;
            position.Y = SimMath.Clamp(position.Y + dy, 0f, tileH - size.H);
            world.Set(entity, position);
            if (Collision.AabbTilemap(new RectF(position.X, position.Y, size.W, size.H), tiles, out _, out _))
            {
                position.Y = old;
                world.Set(entity, position);
            }
        }
    }
}

/// <summary>
/// ④ dialogue state machine (comparison twin of ⑤ VnInputSystem). Adds
/// quest/flag-gated choices, node-enter quest effects, and world freeze; drops
/// VN-only portrait/savepoint/ending/focus machinery.
/// </summary>
public static class DialogState
{
    public const int Reading = 0;
    public const int Choosing = 1;
    public const int Backlog = 2;
    public const int Closed = 3;

    public static Entity Entity(World world) => world.FindByName("dialog");

    public static bool IsClosed(World world)
    {
        var entity = Entity(world);
        return entity.IsNone || world.Get<PartyDialog>(entity).Mode == Closed;
    }

    public static int[] AllowedChoices(World world, int nodeIndex)
    {
        var quest = world.GetResource<PartyQuestState>("quest");
        var flags = world.GetResource<PartyFlags>("flags");
        var choices = PartyContent.Nodes.Entries[nodeIndex].Value.Choices;
        var list = new List<int>();
        for (var i = 0; i < choices.Length; i++)
        {
            var c = choices[i];
            var stageOk = c.RequireStage switch
            {
                -1 => true,
                0 => quest.Stage == 0,
                1 => quest.Stage >= 1,
                _ => quest.Stage >= c.RequireStage
            };
            var flagOk = c.RequireFlag is null || flags.Has(c.RequireFlag);
            if (stageOk && flagOk) list.Add(i);
        }
        return list.ToArray();
    }

    public static void PushHistory(World world, string speaker, string line)
    {
        var history = world.FindByName("history");
        if (history.IsNone || !world.TryGet<PartyHistory>(history, out var h)) return;
        h.L6 = h.L5;
        h.L5 = h.L4;
        h.L4 = h.L3;
        h.L3 = h.L2;
        h.L2 = h.L1;
        h.L1 = speaker + ": " + line;
        world.Set(history, h);
    }

    /// <summary>Keeps the queryable scalar stage mirror in sync with the quest resource.</summary>
    public static void SetQuestStage(World world, int stage, int? kills = null)
    {
        var quest = world.GetResource<PartyQuestState>("quest");
        quest.Stage = stage;
        if (kills.HasValue) quest.Kills = kills.Value;
        world.SetResource("quest", quest);
        world.SetResource("questStage", stage);
    }

    public static void Enter(World world, TickContext ctx, ref PartyDialog d, int nodeIndex)
    {
        var node = PartyContent.Nodes.Entries[nodeIndex].Value;
        d.Node = nodeIndex;
        d.Line = 0;
        d.Reveal = 0;
        d.Choice = 0;
        d.Mode = Reading;
        PushHistory(world, node.Speaker, node.Lines[0]);
        ctx.Emit("dialog.node", "dialog", new Dictionary<string, string> { ["id"] = node.Id });

        if (node.QuestGive > 0)
        {
            var quest = world.GetResource<PartyQuestState>("quest");
            if (quest.Stage < node.QuestGive)
            {
                SetQuestStage(world, node.QuestGive);
                ctx.Emit("quest.started", "dialog", null);
            }
        }
        if (node.CompleteQuest > 0)
        {
            if (world.GetResource<PartyQuestState>("quest").Stage >= 2)
            {
                SetQuestStage(world, 3);
                ctx.Emit("quest.completed", "dialog", null);
            }
        }
        if (node.FlagSet is not null)
        {
            var flags = world.GetResource<PartyFlags>("flags");
            if (flags.Add(node.FlagSet))
            {
                world.SetResource("flags", flags);
                ctx.Emit("flag.set", "dialog", new Dictionary<string, string> { ["flag"] = node.FlagSet });
            }
        }
    }
}

public sealed class DialogInputSystem : ISystem
{
    public string Name => "dialog.input";

    public void Tick(World world, TickContext ctx)
    {
        var entity = DialogState.Entity(world);
        if (entity.IsNone || !world.TryGet<PartyDialog>(entity, out var d)) return;

        var confirm = Edge(ctx, "confirm", ref d.PrevConfirm);
        var cancel = Edge(ctx, "cancel", ref d.PrevCancel);
        var backlog = Edge(ctx, "backlog", ref d.PrevBacklog);
        var up = Edge(ctx, "move.up", ref d.PrevUp);
        var down = Edge(ctx, "move.down", ref d.PrevDown);

        // NPC interaction starts a dialogue from the closed world mode.
        if (d.Mode == DialogState.Closed)
        {
            if (!confirm)
            {
                world.Set(entity, d);
                return;
            }
            var npc = NearbyNpc(world);
            if (npc < 0)
            {
                world.Set(entity, d);
                return;
            }
            d.Npc = npc;
            DialogState.Enter(world, ctx, ref d, npc == 0 ? 0 : 3);
            world.Set(entity, d);
            ctx.Emit("dialog.opened", "dialog", new Dictionary<string, string>
            {
                ["npc"] = npc == 0 ? "elder" : "scout"
            });
            return;
        }

        if (d.Mode == DialogState.Backlog)
        {
            if (confirm || cancel || backlog)
            {
                d.Mode = d.ReturnMode;
                ctx.Emit("backlog.close", "dialog", null);
            }
            world.Set(entity, d);
            return;
        }
        if (cancel)
        {
            d.Mode = DialogState.Closed;
            ctx.Emit("dialog.closed", "dialog", null);
            world.Set(entity, d);
            return;
        }
        if (backlog)
        {
            d.ReturnMode = d.Mode;
            d.Mode = DialogState.Backlog;
            ctx.Emit("backlog.open", "dialog", null);
            world.Set(entity, d);
            return;
        }

        var node = PartyContent.Nodes.Entries[d.Node].Value;
        if (d.Mode == DialogState.Choosing)
        {
            var allowed = DialogState.AllowedChoices(world, d.Node);
            var at = Array.IndexOf(allowed, d.Choice);
            if (at < 0) at = 0;
            if (up) at = (at + allowed.Length - 1) % allowed.Length;
            if (down) at = (at + 1) % allowed.Length;
            d.Choice = allowed[at];
            if (confirm)
            {
                var choice = node.Choices[d.Choice];
                ctx.Emit("choice.picked", "dialog", new Dictionary<string, string>
                {
                    ["label"] = choice.Label,
                    ["next"] = choice.Next.ToString(CultureInfo.InvariantCulture)
                });
                if (choice.Next < 0)
                {
                    d.Mode = DialogState.Closed;
                    ctx.Emit("dialog.closed", "dialog", null);
                }
                else
                {
                    DialogState.Enter(world, ctx, ref d, choice.Next);
                }
            }
            world.Set(entity, d);
            return;
        }

        // Reading mode: first tap snaps the typewriter; second tap advances.
        if (confirm)
        {
            var line = node.Lines[d.Line];
            if (d.Reveal < line.Length)
            {
                d.Reveal = line.Length;
            }
            else
            {
                d.Line++;
                if (d.Line < node.Lines.Length)
                {
                    d.Reveal = 0;
                    DialogState.PushHistory(world, node.Speaker, node.Lines[d.Line]);
                }
                else if (node.Choices.Length > 0)
                {
                    d.Line = node.Lines.Length - 1;
                    d.Mode = DialogState.Choosing;
                    d.Choice = DialogState.AllowedChoices(world, d.Node)[0];
                }
                else if (node.Next >= 0)
                {
                    DialogState.Enter(world, ctx, ref d, node.Next);
                }
                else
                {
                    d.Line = node.Lines.Length - 1;
                    d.Mode = DialogState.Closed;
                    ctx.Emit("dialog.closed", "dialog", null);
                }
            }
        }
        world.Set(entity, d);
    }

    private static int NearbyNpc(World world)
    {
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var position) ||
            !world.TryGet<Size>(player, out var size))
            return -1;
        var px = position.X + size.W * 0.5f;
        var py = position.Y + size.H * 0.5f;
        for (var npc = 0; npc < 2; npc++)
        {
            var entity = world.FindByName(npc == 0 ? "npc_elder" : "npc_scout");
            if (entity.IsNone || !world.TryGet<Position>(entity, out var np)) continue;
            var dx = np.X + 8f < px ? px - (np.X + 8f) : np.X + 8f - px;
            var dy = np.Y + 8f < py ? py - (np.Y + 8f) : np.Y + 8f - py;
            if (dx <= 24f && dy <= 24f) return npc;
        }
        return -1;
    }

    private static bool Edge(TickContext ctx, string action, ref byte previous)
    {
        var down = ctx.Input.IsDown(action);
        var pressed = down && previous == 0;
        previous = down ? (byte)1 : (byte)0;
        return pressed;
    }
}

/// <summary>#4 typewriter: two characters per tick while reading; the first
/// confirm tap snaps the line (see DialogInputSystem).</summary>
public sealed class DialogTypewriterSystem : ISystem
{
    public string Name => "dialog.typewriter";

    public const int CharsPerTick = 2;

    public void Tick(World world, TickContext ctx)
    {
        var entity = DialogState.Entity(world);
        if (entity.IsNone || !world.TryGet<PartyDialog>(entity, out var d) || d.Mode != DialogState.Reading)
            return;
        var line = PartyContent.Nodes.Entries[d.Node].Value.Lines[d.Line];
        if (d.Reveal >= line.Length) return;
        d.Reveal = Math.Min(line.Length, d.Reveal + CharsPerTick);
        world.Set(entity, d);
    }
}

/// <summary>Semi-real-time combat: leader area strike (jump), ally auto-attacks,
/// and foe pursuit/contact. Frozen while a dialogue is open.</summary>
public sealed class SemiRealTimeCombatSystem : ISystem
{
    public string Name => "combat.semi";

    public void Tick(World world, TickContext ctx)
    {
        if (!DialogState.IsClosed(world))
            return;

        var tiles = world.GetResource<TilemapLayers>("map");
        var player = world.FindByName("player");
        if (player.IsNone || !world.TryGet<Position>(player, out var ppos) ||
            !world.TryGet<Size>(player, out var psize))
            return;

        // Leader strike: hits up to 4 foes within 20px in id order.
        if (ctx.Input.Pressed("jump"))
        {
            var leader = world.Get<PartyMember>(player);
            var px = ppos.X + psize.W * 0.5f;
            var py = ppos.Y + psize.H * 0.5f;
            var hits = 0;
            foreach (var foe in world.Query<PartyFoe>())
            {
                if (hits >= 4 || !world.TryGet<Position>(foe, out var fpos)) continue;
                var enemy = world.Get<PartyFoe>(foe);
                if (enemy.Hp <= 0) continue;
                var dx = fpos.X < px ? px - fpos.X : fpos.X - px;
                var dy = fpos.Y < py ? py - fpos.Y : fpos.Y - py;
                if (dx > 20f || dy > 20f) continue;
                enemy.Hp -= leader.Atk;
                var source = world.Get<Name>(foe).Value;
                if (enemy.Hp <= 0)
                {
                    if (world.TryGet<Sprite>(foe, out var sprite))
                    {
                        sprite.Visible = false;
                        world.Set(foe, sprite);
                    }
                    world.Set(foe, enemy);
                    ctx.Emit("foe.died", source, null);
                    ProgressQuest(world, ctx);
                }
                else
                {
                    world.Set(foe, enemy);
                    ctx.Emit("foe.hit", source, null);
                }
                hits++;
            }
            if (hits > 0)
                ctx.Emit("party.attack", "player", new Dictionary<string, string> { ["targets"] = hits.ToString() });
        }

        // Ally auto-attacks: deterministic cadence offset by slot.
        var allies = new[] { "ally_aria", "ally_boro" };
        for (var slot = 0; slot < allies.Length; slot++)
        {
            var ally = world.FindByName(allies[slot]);
            if (ally.IsNone || !world.TryGet<Position>(ally, out var apos)) continue;
            var member = world.Get<PartyMember>(ally);
            if (ctx.Tick <= 0 || (ctx.Tick + slot * 15) % 30 != 0) continue;
            var ax = apos.X + 4f;
            var ay = apos.Y + 4f;
            foreach (var foe in world.Query<PartyFoe>())
            {
                if (!world.TryGet<Position>(foe, out var fpos)) continue;
                var enemy = world.Get<PartyFoe>(foe);
                if (enemy.Hp <= 0) continue;
                var dx = fpos.X + 4f < ax ? ax - (fpos.X + 4f) : fpos.X + 4f - ax;
                var dy = fpos.Y + 4f < ay ? ay - (fpos.Y + 4f) : fpos.Y + 4f - ay;
                if (dx > 40f || dy > 40f) continue;
                enemy.Hp -= member.Atk;
                var source = world.Get<Name>(foe).Value;
                if (enemy.Hp <= 0)
                {
                    if (world.TryGet<Sprite>(foe, out var sprite))
                    {
                        sprite.Visible = false;
                        world.Set(foe, sprite);
                    }
                    world.Set(foe, enemy);
                    ctx.Emit("foe.died", source, null);
                    ProgressQuest(world, ctx);
                }
                else
                {
                    world.Set(foe, enemy);
                    ctx.Emit("foe.hit", source, null);
                }
                ctx.Emit("ally.attack", "player", null);
                break;
            }
        }

        // Foe pursuit + contact damage on a 45-tick cadence.
        var party = new List<Entity> { player };
        foreach (var name in allies)
        {
            var e = world.FindByName(name);
            if (!e.IsNone) party.Add(e);
        }
        var tileW = tiles.Width * PartyGame.TileSize;
        var tileH = tiles.Height * PartyGame.TileSize;
        foreach (var foe in world.Query<PartyFoe>())
        {
            if (!world.TryGet<Position>(foe, out var fpos) || !world.TryGet<Size>(foe, out var fsize)) continue;
            var enemy = world.Get<PartyFoe>(foe);
            if (enemy.Hp <= 0) continue;
            var fcx = fpos.X + fsize.W * 0.5f;
            var fcy = fpos.Y + fsize.H * 0.5f;
            var pcx = ppos.X + psize.W * 0.5f;
            var pcy = ppos.Y + psize.H * 0.5f;
            if (Math.Abs(pcx - fcx) <= 96f && Math.Abs(pcy - fcy) <= 96f)
            {
                enemy.AttackIn -= 1;
                var stepX = pcx < fcx ? -1.2f : 1.2f;
                var stepY = pcy < fcy ? -1.2f : 1.2f;
                if (Math.Abs(pcx - fcx) > 10f) StepAxis(world, foe, 0, stepX, tiles, tileW, tileH);
                if (Math.Abs(pcy - fcy) > 10f) StepAxis(world, foe, 1, stepY, tiles, tileW, tileH);
                fpos = world.Get<Position>(foe);
                if (enemy.AttackIn <= 0)
                {
                    enemy.AttackIn = 45;
                    foreach (var target in party)
                    {
                        if (!world.TryGet<Position>(target, out var tpos) ||
                            !world.TryGet<Size>(target, out var tsize)) continue;
                        if (Math.Abs(tpos.X - fpos.X) > 14f || Math.Abs(tpos.Y - fpos.Y) > 14f) continue;
                        var member = world.Get<PartyMember>(target);
                        member.Hp -= enemy.Role == 1 ? 3 : 1;
                        if (member.Hp <= 0)
                        {
                            if (target == player)
                            {
                                member.Hp = member.MaxHp;
                                world.Set(player, new Position { X = PartyGame.StartX, Y = PartyGame.StartY });
                                ctx.Emit("party.wipe", "player", null);
                            }
                            else
                            {
                                member.Hp = 1;
                            }
                        }
                        world.Set(target, member);
                        ctx.Emit("party.hurt", world.Get<Name>(target).Value, null);
                        break;
                    }
                }
            }
            else
            {
                enemy.AttackIn = 45;
            }
            world.Set(foe, enemy);
        }
    }

    private static void ProgressQuest(World world, TickContext ctx)
    {
        var quest = world.GetResource<PartyQuestState>("quest");
        if (quest.Stage != 1) return;
        quest.Kills += 1;
        if (quest.Kills >= quest.Goal)
        {
            DialogState.SetQuestStage(world, 2, quest.Kills);
            ctx.Emit("quest.ready", "quest", null);
        }
        else
        {
            world.SetResource("quest", quest);
        }
    }

    private static void StepAxis(
        World world, Entity entity, int axis, float delta, TilemapLayers tiles, float tileW, float tileH)
    {
        if (!world.TryGet<Position>(entity, out var p) || !world.TryGet<Size>(entity, out var s)) return;
        var old = axis == 0 ? p.X : p.Y;
        if (axis == 0) p.X = SimMath.Clamp(p.X + delta, 0f, tileW - s.W);
        else p.Y = SimMath.Clamp(p.Y + delta, 0f, tileH - s.H);
        world.Set(entity, p);
        if (Collision.AabbTilemap(new RectF(p.X, p.Y, s.W, s.H), tiles, out _, out _))
        {
            if (axis == 0) p.X = old; else p.Y = old;
            world.Set(entity, p);
        }
    }
}

/// <summary>Presentation pass: dialogue box, typewriter body, gated choices,
/// backlog overlay and HUD quest/party tracker (pure view state).</summary>
public sealed class DialogPresentSystem : ISystem
{
    public string Name => "dialog.present";

    private static readonly string[] ChoiceNames = { "choice_1", "choice_2", "choice_3" };

    public void Tick(World world, TickContext ctx)
    {
        var dEntity = DialogState.Entity(world);
        if (dEntity.IsNone || !world.TryGet<PartyDialog>(dEntity, out var d)) return;
        var node = PartyContent.Nodes.Entries[d.Node].Value;
        var backlogOpen = d.Mode == DialogState.Backlog;
        var inDialog = d.Mode != DialogState.Closed;
        var camX = world.GetResource<float>("camx");
        var camY = world.GetResource<float>("camy");

        SetPanel(world, "dialog_panel", camX + 4f, camY + 112f, 312f, 64f, inDialog && !backlogOpen);
        SetTextAt(world, "dialog_speaker", 8f, 114f, inDialog && !backlogOpen ? node.Speaker : "",
            inDialog && !backlogOpen && node.Speaker.Length > 0);
        var line = node.Lines[Math.Min(d.Line, node.Lines.Length - 1)];
        SetTextAt(world, "dialog_body", 8f, 124f,
            inDialog && !backlogOpen ? line.Substring(0, Math.Min(d.Reveal, line.Length)) : "",
            inDialog && !backlogOpen);

        var choosing = d.Mode == DialogState.Choosing;
        var allowed = choosing ? DialogState.AllowedChoices(world, d.Node) : Array.Empty<int>();
        for (var i = 0; i < ChoiceNames.Length; i++)
        {
            var on = choosing && i < allowed.Length;
            var box = world.FindByName(ChoiceNames[i]);
            if (!box.IsNone && world.TryGet<Sprite>(box, out var boxSprite))
            {
                boxSprite.Visible = on;
                boxSprite.Color = on && allowed[i] == d.Choice ? 0xf0b850ffu : 0x5068a0ffu;
                world.Set(box, boxSprite);
                if (on)
                {
                    world.Set(box, new Position { X = camX + 196f, Y = camY + 114f + i * 18f });
                    world.Set(box, new Size { W = 116f, H = 16f });
                }
            }
            SetTextAt(world, ChoiceNames[i] + "_label", 198f, 115f + i * 18f,
                on ? node.Choices[allowed[i]].Label : "", on);
        }

        world.TryGet<PartyHistory>(world.FindByName("history"), out var history);
        SetPanel(world, "backlog_panel", camX + 4f, camY + 8f, 312f, 128f, backlogOpen);
        for (var i = 1; i <= 6; i++)
        {
            var text = i switch
            {
                1 => history.L1, 2 => history.L2, 3 => history.L3,
                4 => history.L4, 5 => history.L5, _ => history.L6
            };
            // Plain 8x8 bitmap text has no wrap; fit each line inside the 312px panel.
            var shown = text is null ? "" : text.Length > 32 ? text.Substring(0, 32) : text;
            SetTextAt(world, "backlog_" + i, 8f, 12f + (i - 1) * 20f,
                backlogOpen ? shown : "", backlogOpen);
        }

        // HUD: leader HP + quest tracker + party HP.
        var player = world.FindByName("player");
        var hero = player.IsNone ? default : world.Get<PartyMember>(player);
        var quest = world.GetResource<PartyQuestState>("quest");
        var questText = quest.Stage switch
        {
            0 => "QUEST: NONE",
            1 => $"QUEST: SLAY {quest.Kills}/{quest.Goal}",
            2 => "QUEST: RETURN TO ELDER",
            _ => "QUEST: DONE"
        };
        SetTextAt(world, "hud_hp", 4f, 4f, $"HP {hero.Hp}/{hero.MaxHp}", !inDialog);
        SetTextAt(world, "hud_quest", 4f, 12f, questText, !inDialog);
        var aria = world.FindByName("ally_aria");
        var boro = world.FindByName("ally_boro");
        var ariaHp = aria.IsNone ? 0 : world.Get<PartyMember>(aria).Hp;
        var boroHp = boro.IsNone ? 0 : world.Get<PartyMember>(boro).Hp;
        SetTextAt(world, "hud_party", 4f, 20f, $"PARTY {ariaHp} {boroHp}", !inDialog);
    }

    /// <summary>Screen-space text: camera offset is added because ExtractFrame
    /// subtracts the camera before rasterising.</summary>
    private static void SetTextAt(World world, string name, float screenX, float screenY,
        string value, bool visible)
    {
        var entity = world.FindByName(name);
        if (entity.IsNone || !world.TryGet<Text>(entity, out var text)) return;
        text.Value = value;
        world.Set(entity, text);
        world.Set(entity, new Position
        {
            X = world.GetResource<float>("camx") + screenX,
            Y = world.GetResource<float>("camy") + screenY
        });
        if (world.TryGet<Sprite>(entity, out var sprite))
        {
            sprite.Visible = visible;
            world.Set(entity, sprite);
        }
    }

    private static void SetPanel(World world, string name, float x, float y,
        float w, float h, bool visible)
    {
        var entity = world.FindByName(name);
        if (entity.IsNone || !world.TryGet<Sprite>(entity, out var sprite)) return;
        world.Set(entity, new Position { X = x, Y = y });
        world.Set(entity, new Size { W = w, H = h });
        if (sprite.Visible == visible) return;
        sprite.Visible = visible;
        world.Set(entity, sprite);
    }
}
