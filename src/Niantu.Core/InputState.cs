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
///
/// Input arrives per player slot: slot 0 is the shared keyboard/mouse/touch
/// stream (and synthetic automation input), slots 1..7 are gamepads in
/// connect order. No-argument reads are the union across slots -- a
/// single-player game sees exactly the historical merged behavior -- while
/// per-slot reads serve local multiplayer.
/// </summary>
public sealed class InputState
{
    /// <summary>Input slots: 0 = shared keyboard/mouse/touch, 1..7 = gamepads.</summary>
    public const int MaxPlayers = 8;

    private readonly Dictionary<int, HashSet<string>> _held = new();
    private readonly Dictionary<int, HashSet<string>> _pressed = new();
    private readonly Dictionary<int, HashSet<string>> _released = new();
    private readonly Dictionary<int, HashSet<string>> _echoed = new();

    /// <summary>Merged analog channels (last writer wins): the no-argument read.</summary>
    private readonly Dictionary<string, byte> _analogs = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Dictionary<string, byte>> _analogsByPlayer = new();

    /// <summary>Explicit press strengths per slot (analog-driven actions).</summary>
    private readonly Dictionary<int, Dictionary<string, byte>> _strengths = new();

    private static void ValidatePlayer(int player)
    {
        if ((uint)player >= MaxPlayers)
            throw new ArgumentOutOfRangeException(
                nameof(player), $"player slot must be in 0..{MaxPlayers - 1}");
    }

    private static HashSet<string> Slot(Dictionary<int, HashSet<string>> map, int player)
    {
        ValidatePlayer(player);
        if (!map.TryGetValue(player, out var set)) map[player] = set = new HashSet<string>(StringComparer.Ordinal);
        return set;
    }

    /// <summary>Union read: the action is down in any slot.</summary>
    public bool IsDown(string action)
    {
        foreach (var pair in _held)
            if (pair.Value.Contains(action)) return true;
        return false;
    }

    /// <summary>Per-slot read: the action is down in this player's slot.</summary>
    public bool IsDown(int player, string action) => Slot(_held, player).Contains(action);

    /// <summary>
    /// True on the tick an action's press edge happens in any slot: the down
    /// transition lands here while the action was not already held. One-shot
    /// semantics for "press = one thing" games (grid steps, jumps, UI
    /// confirms): a same-tick re-press counts again, a spurious repeat-down
    /// does not. The edge clears at the start of the next tick's input
    /// application.
    /// </summary>
    public bool Pressed(string action)
    {
        foreach (var pair in _pressed)
            if (pair.Value.Contains(action)) return true;
        return false;
    }

    /// <summary>Per-slot press edge (see <see cref="Pressed(string)"/>).</summary>
    public bool Pressed(int player, string action) => Slot(_pressed, player).Contains(action);

    /// <summary>
    /// True on the tick an action's release edge happens in any slot: the up
    /// transition lands here while the action was held. The pair of
    /// <see cref="Pressed(string)"/>: charge-and-release mechanics (hold to
    /// charge, let go to fire) read this. Clears with the press edge each tick.
    /// </summary>
    public bool Released(string action)
    {
        foreach (var pair in _released)
            if (pair.Value.Contains(action)) return true;
        return false;
    }

    /// <summary>Per-slot release edge (see <see cref="Released(string)"/>).</summary>
    public bool Released(int player, string action) => Slot(_released, player).Contains(action);

    /// <summary>
    /// True on the tick a key-repeat (echo) lands for a held action in any
    /// slot: hold-to-repeat UIs (menus, scroll lists) step on echoes instead
    /// of counting presses. Clears with the press/release edges each tick.
    /// </summary>
    public bool Echoed(string action)
    {
        foreach (var pair in _echoed)
            if (pair.Value.Contains(action)) return true;
        return false;
    }

    /// <summary>Per-slot echo edge (see <see cref="Echoed(string)"/>).</summary>
    public bool Echoed(int player, string action) => Slot(_echoed, player).Contains(action);

    /// <summary>
    /// Marks one echo edge (the input stream calls this for key-repeat
    /// events). Only a held action echoes; a repeat after release is ignored.
    /// </summary>
    public void MarkEcho(int player, string action)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        if (Slot(_held, player).Contains(action)) Slot(_echoed, player).Add(action);
    }

    /// <summary>Applies one action transition to the shared slot 0.</summary>
    public void Set(string action, bool down) => Set(0, action, down);

    /// <summary>Applies one action transition to one player slot.</summary>
    public void Set(int player, string action, bool down)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));

        var held = Slot(_held, player);
        if (down)
        {
            if (held.Add(action)) Slot(_pressed, player).Add(action);
        }
        else
        {
            if (held.Remove(action)) Slot(_released, player).Add(action);
            if (_strengths.TryGetValue(player, out var strengths)) strengths.Remove(action);
        }
    }

    /// <summary>Clears the per-tick press/release edges; the input stream calls this once per tick, before applying that tick's transitions.</summary>
    public void BeginTick()
    {
        foreach (var pair in _pressed) pair.Value.Clear();
        foreach (var pair in _released) pair.Value.Clear();
        foreach (var pair in _echoed) pair.Value.Clear();
        RelativeDx = 0;
        RelativeDy = 0;
        TextEntered = string.Empty;
    }

    /// <summary>Union of held actions across all slots, in stable name order.</summary>
    public IReadOnlyList<string> HeldActions
    {
        get
        {
            var union = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in _held) union.UnionWith(pair.Value);
            return union.OrderBy(action => action, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>Held actions of one player slot, in stable name order.</summary>
    public IReadOnlyList<string> HeldActionsOf(int player) =>
        Slot(_held, player).OrderBy(action => action, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Slots with any input state (held actions or analog channels), ascending.
    /// The snapshot's per-player input block is built from this.
    /// </summary>
    public IReadOnlyList<int> Players
    {
        get
        {
            var slots = new SortedSet<int>();
            foreach (var pair in _held)
                if (pair.Value.Count > 0) slots.Add(pair.Key);
            foreach (var pair in _analogsByPlayer)
                if (pair.Value.Count > 0) slots.Add(pair.Key);
            foreach (var pair in _strengths)
                if (pair.Value.Count > 0) slots.Add(pair.Key);
            return slots.ToArray();
        }
    }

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

    /// <summary>
    /// Mouse motion delta for this tick in logical pixels (mouse-look and
    /// drag-to-look input). Accumulates over the tick's motion events and
    /// clears at the next <see cref="BeginTick"/>: transient like the edges,
    /// never in the snapshot.
    /// </summary>
    public int RelativeDx { get; private set; }

    /// <summary>Vertical companion of <see cref="RelativeDx"/>.</summary>
    public int RelativeDy { get; private set; }

    public void AddRelative(int dx, int dy)
    {
        RelativeDx += dx;
        RelativeDy += dy;
    }

    /// <summary>
    /// Text typed this tick (IME composition commits included), for name and
    /// chat entry. Composes over the tick's text events and clears at the
    /// next <see cref="BeginTick"/>: transient like the edges.
    /// </summary>
    public string TextEntered { get; private set; } = string.Empty;

    public void AppendText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        TextEntered += text;
    }

    /// <summary>Merged analog channel value (0..255), 0 when unknown.</summary>
    public byte GetAnalog(string channel) =>
        _analogs.TryGetValue(channel, out var value) ? value : (byte)0;

    /// <summary>One player slot's analog channel value (0..255), 0 when unknown.</summary>
    public byte GetAnalog(int player, string channel)
    {
        ValidatePlayer(player);
        return _analogsByPlayer.TryGetValue(player, out var channels) &&
               channels.TryGetValue(channel, out var value)
            ? value
            : (byte)0;
    }

    /// <summary>Sets an analog channel on the shared slot 0.</summary>
    public void SetAnalog(string channel, byte value) => SetAnalog(0, channel, value);

    /// <summary>
    /// Restores the merged analog view without touching any slot (snapshot
    /// restore: the merged last-writer value is not attributable to a slot).
    /// </summary>
    public void RestoreAnalog(string channel, byte value)
    {
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));
        _analogs[channel] = value;
    }

    /// <summary>
    /// Sets one player slot's analog channel. The merged read keeps its
    /// historical last-writer-wins semantics across slots.
    /// </summary>
    public void SetAnalog(int player, string channel, byte value)
    {
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));
        ValidatePlayer(player);
        if (!_analogsByPlayer.TryGetValue(player, out var channels))
            _analogsByPlayer[player] = channels = new Dictionary<string, byte>(StringComparer.Ordinal);
        channels[channel] = value;
        _analogs[channel] = value;
    }

    /// <summary>
    /// Press strength of the action (0..255): 0 when up, 255 when held at
    /// full force (digital sources), or the analog magnitude when an axis
    /// drives the action (half-pushed stick = half strength). Union read:
    /// the strongest slot wins.
    /// </summary>
    public byte GetStrength(string action)
    {
        byte strength = 0;
        foreach (var pair in _held)
        {
            if (pair.Value.Contains(action))
            {
                var value = GetStrength(pair.Key, action);
                if (value > strength) strength = value;
            }
        }
        return strength;
    }

    /// <summary>Per-slot press strength (see <see cref="GetStrength(string)"/>).</summary>
    public byte GetStrength(int player, string action)
    {
        if (!IsDown(player, action)) return 0;
        return _strengths.TryGetValue(player, out var strengths) &&
               strengths.TryGetValue(action, out var value)
            ? value
            : (byte)255;
    }

    /// <summary>Sets an explicit press strength on the shared slot 0.</summary>
    public void SetStrength(string action, byte value) => SetStrength(0, action, value);

    /// <summary>
    /// Sets one slot's explicit press strength. The value lives until the
    /// action releases (a held action without an explicit value reads 255).
    /// </summary>
    public void SetStrength(int player, string action, byte value)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        ValidatePlayer(player);
        if (!_strengths.TryGetValue(player, out var strengths))
            _strengths[player] = strengths = new Dictionary<string, byte>(StringComparer.Ordinal);
        strengths[action] = value;
    }

    /// <summary>
    /// Explicit strength values of one slot that differ from the held default
    /// (255) -- the snapshot's per-player strengths (its writer sorts them).
    /// </summary>
    public IReadOnlyDictionary<string, byte> StrengthsOf(int player)
    {
        ValidatePlayer(player);
        var result = new Dictionary<string, byte>(StringComparer.Ordinal);
        if (!_strengths.TryGetValue(player, out var strengths)) return result;
        foreach (var pair in strengths)
            if (pair.Value != 255) result[pair.Key] = pair.Value;
        return result;
    }

    /// <summary>Known analog channels in stable name order (merged view).</summary>
    public IReadOnlyList<string> AnalogChannels =>
        _analogs.Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    /// <summary>One player slot's analog channels in stable name order.</summary>
    public IReadOnlyList<string> AnalogChannelsOf(int player)
    {
        ValidatePlayer(player);
        return _analogsByPlayer.TryGetValue(player, out var channels)
            ? channels.Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
    }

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

    /// <summary>
    /// Replaces all held action state with the given actions on slot 0 (the
    /// legacy single-stream restore: no press/release edges fire).
    /// </summary>
    public void Restore(IEnumerable<string> actions)
    {
        _held.Clear();
        _pressed.Clear();
        _released.Clear();
        Restore(0, actions);
    }

    /// <summary>Replaces one player slot's held actions without firing edges.</summary>
    public void Restore(int player, IEnumerable<string> actions)
    {
        var held = Slot(_held, player);
        held.Clear();
        foreach (var action in actions)
        {
            if (!string.IsNullOrWhiteSpace(action)) held.Add(action);
        }
    }

    public void Clear()
    {
        _held.Clear();
        _pressed.Clear();
        _released.Clear();
        _analogs.Clear();
        _analogsByPlayer.Clear();
        _strengths.Clear();
        _touches.Clear();
        PointerX = 0;
        PointerY = 0;
        PointerDown = false;
    }
}
