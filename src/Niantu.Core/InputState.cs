namespace Niantu.Core;

/// <summary>
/// One active touch point (finger or pen) in logical viewport pixels.
/// Pressure is quantized to 0..255 like analog channels (255 = firm contact
/// when the device reports no pressure). Touch points are input state, not
/// simulation state: they are deterministic per input stream but never
/// gameplay state on their own.
/// </summary>
public readonly record struct TouchSample(int Id, int X, int Y, byte Pressure);

/// <summary>
/// Action-level input for one tick. A platform adapter (or replay log)
/// converts raw keyboard/gamepad events into these named actions.
/// </summary>
public sealed class InputState
{
    private readonly Dictionary<string, bool> _held = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pressed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _released = new(StringComparer.Ordinal);

    public bool IsDown(string action) => _held.ContainsKey(action);

    /// <summary>
    /// True on the tick an action's press edge happens: the down transition
    /// lands here while the action was not already held. One-shot semantics
    /// for "press = one thing" games (grid steps, jumps, UI confirms): a
    /// same-tick re-press counts again, a spurious repeat-down does not. The
    /// edge clears at the start of the next tick's input application.
    /// </summary>
    public bool Pressed(string action) => _pressed.Contains(action);

    /// <summary>
    /// True on the tick an action's release edge happens: the up transition
    /// lands here while the action was held. The pair of
    /// <see cref="Pressed"/>: charge-and-release mechanics (hold to charge,
    /// let go to fire) read this. Clears with the press edge each tick.
    /// </summary>
    public bool Released(string action) => _released.Contains(action);

    public void Set(string action, bool down)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        if (down)
        {
            if (!_held.ContainsKey(action)) _pressed.Add(action);
            _held[action] = true;
        }
        else
        {
            if (_held.Remove(action)) _released.Add(action);
        }
    }

    /// <summary>Clears the per-tick press/release edges; the input stream calls this once per tick, before applying that tick's transitions.</summary>
    public void BeginTick()
    {
        _pressed.Clear();
        _released.Clear();
    }

    public IReadOnlyList<string> HeldActions =>
        _held.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    /// <summary>Pointer input state in logical viewport pixels (the pointer channel).</summary>
    public int PointerX { get; private set; }
    public int PointerY { get; private set; }
    public bool PointerDown { get; private set; }

    public void SetPointer(int x, int y, bool down)
    {
        PointerX = x;
        PointerY = y;
        PointerDown = down;
    }

    private readonly Dictionary<string, byte> _analogs = new(StringComparer.Ordinal);

    /// <summary>Quantized analog channel value (0..255), 0 when unknown.</summary>
    public byte GetAnalog(string channel) =>
        _analogs.TryGetValue(channel, out var value) ? value : (byte)0;

    public void SetAnalog(string channel, byte value)
    {
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));
        _analogs[channel] = value;
    }

    /// <summary>Known analog channels in stable name order.</summary>
    public IReadOnlyList<string> AnalogChannels =>
        _analogs.Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    private readonly Dictionary<int, TouchSample> _touches = new();

    /// <summary>
    /// Active touch points in ascending id order. Ids are device finger/pen
    /// ids (or script-assigned ids); the ordering makes enumeration
    /// deterministic regardless of arrival order.
    /// </summary>
    public IReadOnlyList<TouchSample> Touches =>
        _touches.Values.OrderBy(touch => touch.Id).ToArray();

    /// <summary>Places or updates one touch point (press or motion).</summary>
    public void SetTouch(int id, int x, int y, byte pressure)
    {
        if (id < 0)
            throw new ArgumentOutOfRangeException(nameof(id), "touch id must be >= 0");
        _touches[id] = new TouchSample(id, x, y, pressure);
    }

    /// <summary>Lifts one touch point.</summary>
    public void ClearTouch(int id) => _touches.Remove(id);

    public void Restore(IEnumerable<string> actions)
    {
        _held.Clear();
        _pressed.Clear();
        _released.Clear();
        foreach (var action in actions)
        {
            if (!string.IsNullOrWhiteSpace(action)) _held[action] = true;
        }
    }

    public void Clear()
    {
        _held.Clear();
        _pressed.Clear();
        _released.Clear();
        _analogs.Clear();
        _touches.Clear();
        PointerX = 0;
        PointerY = 0;
        PointerDown = false;
    }
}
