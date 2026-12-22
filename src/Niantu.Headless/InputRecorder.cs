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
    public void Record(int tick, string action, bool down)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        Script.Events.Add(new InputEvent { Tick = tick, Action = action, Down = down });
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
    public void RecordAnalog(int tick, string channel, byte value)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick), "recorded tick must be >= 1");
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));

        Script.AnalogEvents.Add(new InputAnalogEvent { Tick = tick, Channel = channel, Value = value });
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
