using System.Globalization;
using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Games.VisualNovel;

/// <summary>
/// The VN state machine: tap detection on top of held actions (one tap moves
/// one line however long the key is held), mode transitions between reading /
/// choosing / backlog / ended, and node entry effects (typewriter reset, the
/// first backlog line, save points, endings). Choice navigation runs through
/// the engine's focus primitive (UiInteraction.SetFocus) so the same focus
/// state a real-time host sees drives the keyboard/gamepad navigation here.
/// </summary>
public sealed class VnInputSystem : ISystem
{
    public string Name => "vn.input";

    public void Tick(World world, TickContext ctx)
    {
        var stateEntity = world.FindByName("state");
        if (stateEntity.IsNone || !world.TryGet<VnState>(stateEntity, out var state)) return;

        var confirm = Edge(ctx, "confirm", ref state.PrevConfirm);
        var cancel = Edge(ctx, "cancel", ref state.PrevCancel);
        var backlog = Edge(ctx, "backlog", ref state.PrevBacklog);
        var up = Edge(ctx, "move.up", ref state.PrevUp);
        var down = Edge(ctx, "move.down", ref state.PrevDown);

        // The backlog overlay swallows every tap except its own close keys.
        if (state.Mode == 2)
        {
            if (confirm || cancel || backlog)
            {
                state.Mode = 0;
                ctx.Emit("backlog.close", "state", null);
            }

            world.Set(stateEntity, state);
            return;
        }

        // An ended run is terminal: hosts restart from a snapshot.
        if (state.Mode == 3)
        {
            world.Set(stateEntity, state);
            return;
        }

        if (backlog)
        {
            state.Mode = 2;
            ctx.Emit("backlog.open", "state", null);
            world.Set(stateEntity, state);
            return;
        }

        // Node entry effects: tick 1 after Populate, and whenever a scenario
        // restore points the state at another node.
        if (state.EnteredNode != state.Node)
            Enter(world, ctx, ref state);

        if (state.Mode == 1)
        {
            var choices = VnScript.Nodes[state.Node].Choices!;
            if (up) state.Choice = (state.Choice + choices.Length - 1) % choices.Length;
            if (down) state.Choice = (state.Choice + 1) % choices.Length;
            if (confirm)
            {
                var pick = choices[state.Choice];
                ctx.Emit("choice.picked", "state", new Dictionary<string, string>
                {
                    ["label"] = pick.Label,
                    ["node"] = pick.Next.ToString(CultureInfo.InvariantCulture)
                });
                state.Node = pick.Next;
                Enter(world, ctx, ref state);
            }
        }
        else if (confirm)
        {
            var node = VnScript.Nodes[state.Node];
            var line = node.Lines[state.Line];
            if (state.Reveal < line.Length)
            {
                // The first tap of a line skips the typewriter, not the line.
                state.Reveal = line.Length;
            }
            else
            {
                state.Line++;
                if (state.Line < node.Lines.Length)
                {
                    state.Reveal = 0;
                    PushHistory(world, node.Speaker, node.Lines[state.Line]);
                }
                else if (node.Choices is { Length: > 0 })
                {
                    // The dialog body keeps showing the last line behind the
                    // choices; clamp the cursor so it stays a valid index.
                    state.Line = node.Lines.Length - 1;
                    state.Mode = 1;
                    state.Choice = 0;
                }
                else if (node.Next >= 0)
                {
                    state.Node = node.Next;
                    Enter(world, ctx, ref state);
                }
                else
                {
                    // Defensive: a terminal node without an Ending tag ends too.
                    state.Line = node.Lines.Length - 1;
                    state.Mode = 3;
                    world.SetResource("ending", node.Ending ?? "");
                }
            }
        }

        world.Set(stateEntity, state);
    }

    /// <summary>Runs a node's entry effects and resets the line cursor.</summary>
    private static void Enter(World world, TickContext ctx, ref VnState state)
    {
        var node = VnScript.Nodes[state.Node];
        state.EnteredNode = state.Node;
        state.Line = 0;
        state.Choice = 0;
        state.Reveal = 0;
        state.Mode = 0;
        PushHistory(world, node.Speaker, node.Lines[0]);

        if (node.SavePoint)
        {
            world.SetResource("savepoints", world.GetResource<int>("savepoints") + 1);
            ctx.Emit("savepoint", "state", new Dictionary<string, string>
            {
                ["node"] = state.Node.ToString(CultureInfo.InvariantCulture)
            });
        }

        if (node.Ending is not null)
        {
            state.Mode = 3;
            state.Reveal = node.Lines[0].Length;
            world.SetResource("ending", node.Ending);
            ctx.Emit("ending", "state", new Dictionary<string, string> { ["ending"] = node.Ending });
        }
        // Choice nodes start reading too: the choices appear only after the
        // last line is advanced (see the confirm path in Tick).
    }

    /// <summary>Shifts the backlog ring and records the line just shown.</summary>
    private static void PushHistory(World world, string speaker, string line)
    {
        var historyEntity = world.FindByName("history");
        if (historyEntity.IsNone || !world.TryGet<VnHistory>(historyEntity, out var history)) return;
        history.L6 = history.L5;
        history.L5 = history.L4;
        history.L4 = history.L3;
        history.L3 = history.L2;
        history.L2 = history.L1;
        history.L1 = speaker.Length == 0 ? line : speaker + "：" + line;
        world.Set(historyEntity, history);
    }

    /// <summary>Rising edge of a held action; keeps the tick's state for the next edge.</summary>
    private static bool Edge(TickContext ctx, string action, ref byte previous)
    {
        var down = ctx.Input.IsDown(action);
        var pressed = down && previous == 0;
        previous = down ? (byte)1 : (byte)0;
        return pressed;
    }
}

/// <summary>
/// The typewriter: while a line is reading, two more characters show per
/// tick. Tapping confirm snaps the reveal to the full line (see VnInputSystem).
/// </summary>
public sealed class VnTypewriterSystem : ISystem
{
    public string Name => "vn.typewriter";

    /// <summary>Characters revealed per tick (the pacing knob for creative tasks).</summary>
    public const int CharsPerTick = 2;

    public void Tick(World world, TickContext ctx)
    {
        var stateEntity = world.FindByName("state");
        if (stateEntity.IsNone || !world.TryGet<VnState>(stateEntity, out var state)) return;
        if (state.Mode != 0) return;

        var line = VnScript.Nodes[state.Node].Lines[state.Line];
        if (state.Reveal >= line.Length) return;

        state.Reveal = Math.Min(line.Length, state.Reveal + CharsPerTick);
        world.Set(stateEntity, state);
    }
}

/// <summary>
/// The presentation pass: writes the visible frame every tick -- speaker and
/// typewriter body, the portrait's visibility, the choice buttons (laid out
/// with UiLayout, tinted by and carrying UiFocus) and the backlog overlay
/// projected from the history ring. Pure view: it only writes display
/// components (Text, Sprite, Position/Size of buttons, UiElement.Interactive),
/// never VN state.
/// </summary>
public sealed class VnPresentSystem : ISystem
{
    public string Name => "vn.present";

    private static readonly List<Size> ChoiceSizes = new()
    {
        new Size { W = 120f, H = 18f },
        new Size { W = 120f, H = 18f },
        new Size { W = 120f, H = 18f },
    };

    public void Tick(World world, TickContext ctx)
    {
        var stateEntity = world.FindByName("state");
        if (stateEntity.IsNone || !world.TryGet<VnState>(stateEntity, out var state)) return;
        var node = VnScript.Nodes[state.Node];
        var backlogOpen = state.Mode == 2;

        // Speaker, typewriter body and the ending tag hide behind the overlay.
        SetText(world, "dialog.speaker", node.Speaker, !backlogOpen && node.Speaker.Length > 0);
        var line = node.Lines[state.Line];
        SetText(world, "dialog.body", line.Substring(0, Math.Min(state.Reveal, line.Length)), !backlogOpen);
        var ending = world.GetResource<string>("ending");
        SetText(world, "ending.tag", state.Mode == 3 ? "结局：" + ending : "", state.Mode == 3 && !backlogOpen);

        // The portrait follows the node's portrait name.
        ShowSprite(world, "portrait.moon", node.Portrait == VnScript.Moon);

        // Choices: one column on the right, centred labels, focus tint.
        var choosing = state.Mode == 1;
        var choices = node.Choices;
        var rects = choosing ? UiLayout.Column(new RectF(176f, 36f, 128f, 96f), 8f, 2f, ChoiceSizes, align: 1) : null;
        for (var i = 0; i < ChoiceSizes.Count; i++)
        {
            var on = choosing && choices is not null && i < choices.Length;
            var button = world.FindByName($"choice.{i + 1}");
            if (!button.IsNone && world.TryGet<Sprite>(button, out var buttonSprite))
            {
                buttonSprite.Visible = on;
                buttonSprite.Color = on && state.Choice == i ? 0xf0b850ffu : 0x5068a0ffu;
                world.Set(button, buttonSprite);

                var ui = world.Get<UiElement>(button);
                ui.Interactive = on ? (byte)1 : (byte)0;
                world.Set(button, ui);

                if (on && rects is not null)
                {
                    world.Set(button, new Position { X = rects[i].X, Y = rects[i].Y });
                    world.Set(button, new Size { W = rects[i].Width, H = rects[i].Height });
                }
            }

            // The label follows its button: centred by TextFont.Align inside
            // the button's wrap width.
            var label = world.FindByName($"choice.{i + 1}.label");
            if (on && rects is not null && !label.IsNone && world.TryGet<Position>(label, out var labelPosition))
            {
                labelPosition.X = rects[i].X;
                labelPosition.Y = rects[i].Y + 2f;
                world.Set(label, labelPosition);
            }

            SetText(world, $"choice.{i + 1}.label", on ? choices![i].Label : "", on);
        }

        if (choosing)
        {
            var target = world.FindByName($"choice.{state.Choice + 1}");
            if (!target.IsNone && UiInteraction.Focused(world) != target)
                UiInteraction.SetFocus(world, target);
        }
        else
        {
            foreach (var focused in world.Query<UiFocus>().ToList())
                world.Remove<UiFocus>(focused);
        }

        // The backlog overlay projects the ring, newest first.
        world.TryGet<VnHistory>(world.FindByName("history"), out var history);
        ShowSprite(world, "backlog.panel", backlogOpen);
        SetText(world, "backlog.1", history.L1 ?? "", backlogOpen);
        SetText(world, "backlog.2", history.L2 ?? "", backlogOpen);
        SetText(world, "backlog.3", history.L3 ?? "", backlogOpen);
        SetText(world, "backlog.4", history.L4 ?? "", backlogOpen);
        SetText(world, "backlog.5", history.L5 ?? "", backlogOpen);
        SetText(world, "backlog.6", history.L6 ?? "", backlogOpen);
    }

    private static void SetText(World world, string name, string value, bool visible)
    {
        var entity = world.FindByName(name);
        if (entity.IsNone || !world.TryGet<Text>(entity, out var text)) return;
        text.Value = value;
        world.Set(entity, text);
        ShowSprite(world, name, visible);
    }

    private static void ShowSprite(World world, string name, bool visible)
    {
        var entity = world.FindByName(name);
        if (entity.IsNone || !world.TryGet<Sprite>(entity, out var sprite)) return;
        sprite.Visible = visible;
        world.Set(entity, sprite);
    }
}
