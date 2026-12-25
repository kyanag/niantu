using Niantu.Core;

namespace Niantu.Headless;

/// <summary>
/// Records live action transitions into an <see cref="InputScript"/> at the tick
/// where they take effect. The recorded script must be the script the live
/// session applies from, and it is exactly what a replay applies afterwards:
/// that symmetry is what makes a windowed session reproducible headlessly.
/// </summary>
public sealed class InputRecorder
{
    public InputScript Script { get; } = new();

    /// <summary>
    /// Records one action transition for the given absolute tick. The tick must
    /// be the next tick the session will step (session.Tick + 1).
    /// </summary>
    public void Record(int tick, string action, bool down) => Record(tick, 0, action, down);

    /// <summary>Records one action transition for one input slot (0 = shared, 1..7 = gamepads).</summary>
    public void Record(int tick, int player, string action, bool down)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (player < 0 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(nameof(player), $"player slot must be in 0..{InputState.MaxPlayers - 1}");
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        Script.Events.Add(new InputEvent { Tick = tick, Action = action, Down = down, Player = player });
    }

    /// <summary>
    /// Records one pointer state for the given absolute tick (logical pixels).
    /// Several records per tick are allowed; they apply in order, so the last
    /// one wins like a real frame's final pointer state.
    /// </summary>
    public void RecordPointer(int tick, int x, int y, bool down)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");

        Script.PointerEvents.Add(new InputPointerEvent { Tick = tick, X = x, Y = y, Down = down });
    }

    /// <summary>Records one quantized analog channel change for the given tick.</summary>
    public void RecordAnalog(int tick, string channel, byte value) =>
        RecordAnalog(tick, 0, channel, value);

    /// <summary>Records one analog channel change for one input slot.</summary>
    public void RecordAnalog(int tick, int player, string channel, byte value)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (player < 0 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(nameof(player), $"player slot must be in 0..{InputState.MaxPlayers - 1}");
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));

        Script.AnalogEvents.Add(new InputAnalogEvent { Tick = tick, Channel = channel, Value = value, Player = player });
    }

    /// <summary>Records one action strength change for the given tick.</summary>
    public void RecordStrength(int tick, string action, byte value) =>
        RecordStrength(tick, 0, action, value);

    /// <summary>Records one action strength change for one input slot.</summary>
    public void RecordStrength(int tick, int player, string action, byte value)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (player < 0 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(nameof(player), $"player slot must be in 0..{InputState.MaxPlayers - 1}");
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        Script.StrengthEvents.Add(new InputStrengthEvent { Tick = tick, Action = action, Value = value, Player = player });
    }

    /// <summary>Records one mouse motion delta for the given tick (logical pixels).</summary>
    public void RecordRelative(int tick, int dx, int dy)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");

        Script.RelativeEvents.Add(new InputRelativeEvent { Tick = tick, Dx = dx, Dy = dy });
    }

    /// <summary>Records one text composition commit for the given tick.</summary>
    public void RecordText(int tick, string text)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (string.IsNullOrEmpty(text))
            throw new ArgumentException("text must not be empty", nameof(text));

        Script.TextEvents.Add(new InputTextEvent { Tick = tick, Text = text });
    }

    /// <summary>Records one touch point change (press/motion/lift) for the given tick.</summary>
    public void RecordTouch(int tick, int id, int x, int y, byte pressure, bool down)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (id < 0)
            throw new ArgumentOutOfRangeException(nameof(id), "touch id must be >= 0");

        Script.TouchEvents.Add(new InputTouchEvent
        {
            Tick = tick, Id = id, X = x, Y = y, Pressure = pressure, Down = down
        });
    }
}
