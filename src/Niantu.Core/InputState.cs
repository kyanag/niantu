namespace Niantu.Core;

/// <summary>
/// Action-level input for one tick. A platform adapter (or replay log)
/// converts raw keyboard/gamepad events into these named actions.
/// </summary>
public sealed class InputState
{
    private readonly Dictionary<string, bool> _held = new(StringComparer.Ordinal);

    public bool IsDown(string action) => _held.ContainsKey(action);

    public void Set(string action, bool down)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        if (down) _held[action] = true;
        else _held.Remove(action);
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

    public void Restore(IEnumerable<string> actions)
    {
        _held.Clear();
        foreach (var action in actions)
        {
            if (!string.IsNullOrWhiteSpace(action)) _held[action] = true;
        }
    }

    public void Clear()
    {
        _held.Clear();
        _analogs.Clear();
        PointerX = 0;
        PointerY = 0;
        PointerDown = false;
    }
}
