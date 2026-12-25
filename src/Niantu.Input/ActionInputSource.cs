using Niantu.Abstractions;

namespace Niantu.Input;

/// <summary>
/// Held-action state derived from every input source: pressed keys, gamepad
/// buttons, held axis directions, multi-touch regions, swipe pulses and
/// quantized analog channels. Several sources may drive one action; the action
/// is down while any of its sources is active. The pointer channel (position +
/// down) is tracked alongside. Everything this class emits is deterministic
/// event data: swipes are pure geometry (no timing), analogs are quantized.
/// </summary>
public sealed class ActionInputSource : IInputSource
{
    private readonly HashSet<string> _pressedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, HashSet<string>> _pressedButtons = new();
    private readonly HashSet<string> _pressedMouseButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, HashSet<string>> _heldAxisDirections = new();
    private readonly HashSet<string> _heldTouches = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Dictionary<string, bool>> _heldByPlayer = new();
    private readonly Dictionary<string, bool> _held = new(StringComparer.Ordinal);

    private readonly Dictionary<int, (int X, int Y)> _touches = new();
    private readonly Dictionary<int, (int X, int Y)> _touchOrigins = new();
    private readonly Dictionary<int, Dictionary<string, byte>> _analogValues = new();
    private readonly Dictionary<int, Dictionary<string, float>> _axisValues = new();
    private readonly Dictionary<int, Dictionary<string, byte>> _emittedStrength = new();
    private readonly List<string> _pendingPulses = new();
    private readonly List<AnalogChange> _pendingAnalogs = new();
    private readonly List<StrengthChange> _pendingStrengths = new();

    private static HashSet<string> SlotSet(Dictionary<int, HashSet<string>> map, int player)
    {
        if (!map.TryGetValue(player, out var set)) map[player] = set = new HashSet<string>(StringComparer.Ordinal);
        return set;
    }

    private int _pointerX;
    private int _pointerY;
    private bool _pointerDown;

    /// <summary>Current primary pointer state (logical viewport pixels).</summary>
    public PointerSample Pointer => new(_pointerX, _pointerY, _pointerDown);

    /// <summary>All active touches (id -> position), for multi-touch hosts.</summary>
    public IReadOnlyDictionary<int, (int X, int Y)> Touches => _touches;

    /// <summary>
    /// Updates one key and returns the resulting action transitions, or an
    /// empty list when nothing changed (unbound key, or a second key of an
    /// action that is already held). A key change can flip chord actions too
    /// (the key may be one of their modifiers), so every affected action is
    /// re-evaluated in stable action order. An <paramref name="echo"/> repeat
    /// changes no state: it only lands the per-tick echo edge on the held
    /// actions.
    /// </summary>
    public IReadOnlyList<InputTransition> UpdateKey(ActionMap map, string keyName, bool down, bool echo = false)
    {
        if (down) _pressedKeys.Add(keyName);
        else _pressedKeys.Remove(keyName);

        var actions = new SortedSet<string>(StringComparer.Ordinal);
        var direct = map.ActionFor(keyName);
        if (direct is not null) actions.Add(direct);
        foreach (var chordAction in map.ChordActionsFor(keyName)) actions.Add(chordAction);

        List<InputTransition>? transitions = null;
        foreach (var action in actions)
        {
            if (echo && down)
            {
                if (_heldByPlayer.TryGetValue(0, out var held) &&
                    held.TryGetValue(action, out var heldNow) && heldNow)
                    (transitions ??= new List<InputTransition>()).Add(new InputTransition(action, true, 0, Echo: true));
                continue;
            }
            var transition = Apply(map, 0, action);
            if (transition is not null) (transitions ??= new List<InputTransition>()).Add(transition.Value);
        }
        return (IReadOnlyList<InputTransition>?)transitions ?? Array.Empty<InputTransition>();
    }

    /// <summary>
    /// Updates one gamepad button on one player slot (device name such as
    /// "a", "dpleft"; slot 0 is synthetic/automation input, physical pads take
    /// slots 1..7).
    /// </summary>
    public InputTransition? UpdateGamepadButton(ActionMap map, string button, bool down, int player = 0)
    {
        var action = map.ButtonActionFor(button);
        if (action is null) return null;

        var buttons = SlotSet(_pressedButtons, player);
        if (down) buttons.Add(button);
        else buttons.Remove(button);

        return Apply(map, player, action);
    }

    /// <summary>
    /// Updates one mouse button ("left" / "right" / "middle" / "x1" / "x2")
    /// and returns the resulting action transition, or null when the button is
    /// unbound or the action state did not change. Held semantics like a key;
    /// the left button drives the pointer channel separately. A second press
    /// inside <see cref="DoubleClickWindowMs"/> queues the button's
    /// double-click pulse (drain with <see cref="TakeSwipePulses"/>); the
    /// timestamp is the host's monotonic milliseconds (defaults to now).
    /// </summary>
    public InputTransition? UpdateMouseButton(ActionMap map, string button, bool down, long? timestampMs = null)
    {
        if (down)
        {
            var now = timestampMs ?? Environment.TickCount64;
            var doubleAction = map.DoubleClickActionFor(button);
            if (doubleAction is not null &&
                _lastClickMs.TryGetValue(button, out var previous) &&
                now - previous >= 0 && now - previous <= DoubleClickWindowMs)
            {
                _pendingPulses.Add(doubleAction);
            }
            _lastClickMs[button] = now;
        }

        var action = map.MouseButtonActionFor(button);
        if (action is null) return null;

        if (down) _pressedMouseButtons.Add(button);
        else _pressedMouseButtons.Remove(button);

        return Apply(map, 0, action);
    }

    /// <summary>Host-side double-click window in milliseconds (default 500).</summary>
    public long DoubleClickWindowMs { get; set; } = 500;

    private readonly Dictionary<string, long> _lastClickMs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// One wheel notch in a direction ("up" / "down" / "left" / "right"):
    /// queues a one-tick action pulse like a swipe gesture (drain with
    /// <see cref="TakeSwipePulses"/>). Unbound directions are silent.
    /// </summary>
    public void WheelPulse(ActionMap map, string direction)
    {
        var action = map.WheelActionFor(direction);
        if (action is not null) _pendingPulses.Add(action);
    }

    /// <summary>
    /// Applies one gamepad axis sample (normalized to -1..1) on one player
    /// slot and returns the action transitions it caused. A direction presses
    /// at the binding threshold and releases below its release threshold
    /// (hysteresis), so a wobbling stick near the edge cannot flap. Analog
    /// channel changes are queued separately (drain with
    /// <see cref="TakeAnalogChanges"/>).
    /// </summary>
    public IReadOnlyList<InputTransition> UpdateGamepadAxis(ActionMap map, string axis, float value, int player = 0)
    {
        if (!_analogValues.TryGetValue(player, out var values))
            _analogValues[player] = values = new Dictionary<string, byte>(StringComparer.Ordinal);
        if (!_axisValues.TryGetValue(player, out var axisValues))
            _axisValues[player] = axisValues = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        axisValues[axis] = value;
        foreach (var analog in map.Analogs)
        {
            if (!string.Equals(analog.Axis, axis, StringComparison.OrdinalIgnoreCase)) continue;
            var quantized = Quantize(analog, value);
            if (values.TryGetValue(analog.Channel, out var previous) && previous == quantized) continue;
            values[analog.Channel] = quantized;
            _pendingAnalogs.Add(new AnalogChange(analog.Channel, quantized, player));
        }

        var binding = map.AxisBindingFor(axis);
        if (binding is null) return Array.Empty<InputTransition>();

        List<InputTransition>? transitions = null;
        var axisBinding = binding.Value;
        var directions = SlotSet(_heldAxisDirections, player);

        void ApplyDirection(string directionKey, string? action, bool positive)
        {
            if (action is null) return;
            var held = directions.Contains(directionKey);
            var now = positive
                ? value >= (held ? axisBinding.Release : axisBinding.Threshold)
                : value <= -(held ? axisBinding.Release : axisBinding.Threshold);
            if (now == held) return;

            if (now) directions.Add(directionKey);
            else directions.Remove(directionKey);

            var transition = Apply(map, player, action);
            if (transition is not null) (transitions ??= new List<InputTransition>()).Add(transition.Value);
        }

        ApplyDirection(axis + "-", axisBinding.NegativeAction, positive: false);
        ApplyDirection(axis + "+", axisBinding.PositiveAction, positive: true);

        // Magnitude changes while held alter action strength without a
        // transition (half-pushed stick = half speed).
        UpdateStrength(map, player, axisBinding.NegativeAction);
        UpdateStrength(map, player, axisBinding.PositiveAction);

        return (IReadOnlyList<InputTransition>?)transitions ?? Array.Empty<InputTransition>();
    }

    /// <summary>Pointer press: starts touch-region actions at the point (touch id 0).</summary>
    public IReadOnlyList<InputTransition> PointerDown(ActionMap map, int x, int y) =>
        PointerDown(map, 0, x, y);

    /// <summary>Pointer move: while held, touch-region actions follow the point.</summary>
    public IReadOnlyList<InputTransition> PointerMove(ActionMap map, int x, int y) =>
        PointerMove(map, 0, x, y);

    /// <summary>Pointer release: touch-region actions of this touch come up.</summary>
    public IReadOnlyList<InputTransition> PointerUp(ActionMap map) => PointerUp(map, 0);

    /// <summary>Multi-touch press: an independent touch with its own id.</summary>
    public IReadOnlyList<InputTransition> PointerDown(ActionMap map, int id, int x, int y)
    {
        _pointerX = x;
        _pointerY = y;
        _pointerDown = true;
        _touches[id] = (x, y);
        _touchOrigins[id] = (x, y);
        return ApplyTouch(map);
    }

    /// <summary>Multi-touch move for one touch id.</summary>
    public IReadOnlyList<InputTransition> PointerMove(ActionMap map, int id, int x, int y)
    {
        _pointerX = x;
        _pointerY = y;
        if (!_touches.ContainsKey(id)) return Array.Empty<InputTransition>();
        _touches[id] = (x, y);
        return ApplyTouch(map);
    }

    /// <summary>
    /// Multi-touch release. If the touch travelled a swipe gesture (pure
    /// geometry: dominant axis over the binding's min distance), matching
    /// bindings queue one-tick action pulses (drain with
    /// <see cref="TakeSwipePulses"/>).
    /// </summary>
    public IReadOnlyList<InputTransition> PointerUp(ActionMap map, int id)
    {
        if (_touches.Remove(id, out var position) &&
            _touchOrigins.Remove(id, out var origin))
        {
            var dx = position.X - origin.X;
            var dy = position.Y - origin.Y;
            var direction = SwipeDirection(dx, dy);
            if (direction is not null)
            {
                foreach (var swipe in map.Swipes)
                {
                    if (swipe.Direction == direction &&
                        Math.Max(Math.Abs(dx), Math.Abs(dy)) >= swipe.MinDistance)
                    {
                        _pendingPulses.Add(swipe.Action);
                    }
                }
            }
        }

        _pointerDown = _touches.Count > 0;
        if (_touches.Count > 0)
        {
            var primary = _touches.OrderBy(pair => pair.Key).First().Value;
            _pointerX = primary.X;
            _pointerY = primary.Y;
        }

        return ApplyTouch(map);
    }

    /// <summary>
    /// One-tick action pulses queued by swipe gestures and wheel notches since
    /// the last drain. The host records them as a press at the effective tick
    /// and a release at the next one, so games observe exactly one held tick.
    /// </summary>
    public IReadOnlyList<string> TakeSwipePulses()
    {
        var pulses = _pendingPulses.ToArray();
        _pendingPulses.Clear();
        return pulses;
    }

    /// <summary>Quantized analog channel changes since the last drain.</summary>
    public IReadOnlyList<AnalogChange> TakeAnalogChanges()
    {
        var changes = _pendingAnalogs.ToArray();
        _pendingAnalogs.Clear();
        return changes;
    }

    /// <summary>Strength changes queued since the last drain.</summary>
    public IReadOnlyList<StrengthChange> TakeStrengthChanges()
    {
        var changes = _pendingStrengths.ToArray();
        _pendingStrengths.Clear();
        return changes;
    }

    private float _relativeDx;
    private float _relativeDy;
    private readonly System.Text.StringBuilder _text = new();

    /// <summary>
    /// Accumulates mouse motion in logical pixels (fractional deltas survive
    /// until the drain rounds them). Drain with <see cref="TakeRelativeDelta"/>.
    /// </summary>
    public void MoveRelative(float dx, float dy)
    {
        _relativeDx += dx;
        _relativeDy += dy;
    }

    /// <summary>Motion delta since the last drain, rounded to logical pixels.</summary>
    public (int Dx, int Dy) TakeRelativeDelta()
    {
        var delta = ((int)MathF.Round(_relativeDx), (int)MathF.Round(_relativeDy));
        _relativeDx = 0f;
        _relativeDy = 0f;
        return delta;
    }

    /// <summary>Accumulates typed text (drain with <see cref="TakeText"/>).</summary>
    public void AppendText(string text) => _text.Append(text);

    /// <summary>Text composed since the last drain (then cleared).</summary>
    public string TakeText()
    {
        var text = _text.ToString();
        _text.Clear();
        return text;
    }

    private static string? SwipeDirection(int dx, int dy)
    {
        var ax = Math.Abs(dx);
        var ay = Math.Abs(dy);
        if (ax < 4 && ay < 4) return null;
        return ax >= ay
            ? dx < 0 ? "left" : "right"
            : dy < 0 ? "up" : "down";
    }

    private static byte Quantize(ActionMap.AnalogBinding binding, float raw)
    {
        if (binding.Invert) raw = -raw;
        var magnitude = MathF.Abs(raw);
        if (magnitude <= binding.Deadzone)
        {
            raw = 0f;
        }
        else
        {
            raw = Math.Sign(raw) * (magnitude - binding.Deadzone) / (1f - binding.Deadzone);
        }

        var normalized = binding.Range == "unsigned"
            ? Math.Clamp(raw, 0f, 1f)
            : (Math.Clamp(raw, -1f, 1f) + 1f) / 2f;
        return (byte)Math.Clamp((int)MathF.Round(normalized * 255f), 0, 255);
    }

    /// <summary>
    /// Recomputes touch-region actions from every active touch (an action is
    /// held while any touch is inside one of its regions) and returns the
    /// transitions. Releases come first, both sides in stable action order.
    /// </summary>
    private IReadOnlyList<InputTransition> ApplyTouch(ActionMap map)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var touch in _touches.Values)
        {
            foreach (var action in map.TouchActionsAt(touch.X, touch.Y)) wanted.Add(action);
        }

        List<InputTransition>? transitions = null;

        void Emit(InputTransition transition) =>
            (transitions ??= new List<InputTransition>()).Add(transition);

        foreach (var action in _heldTouches.Where(action => !wanted.Contains(action))
                     .OrderBy(action => action, StringComparer.Ordinal).ToList())
        {
            _heldTouches.Remove(action);
            var transition = Apply(map, 0, action);
            if (transition is not null) Emit(transition.Value);
        }

        foreach (var action in wanted.Where(action => !_heldTouches.Contains(action))
                     .OrderBy(action => action, StringComparer.Ordinal))
        {
            _heldTouches.Add(action);
            var transition = Apply(map, 0, action);
            if (transition is not null) Emit(transition.Value);
        }

        return (IReadOnlyList<InputTransition>?)transitions ?? Array.Empty<InputTransition>();
    }

    private InputTransition? Apply(ActionMap map, int player, string action)
    {
        var down = IsDown(map, player, action);
        if (!_heldByPlayer.TryGetValue(player, out var held))
            _heldByPlayer[player] = held = new Dictionary<string, bool>(StringComparer.Ordinal);
        var was = held.TryGetValue(action, out var slotHeld) && slotHeld;
        if (was == down)
        {
            // No transition, but an analog magnitude may have moved.
            if (down) UpdateStrength(map, player, action);
            return null;
        }

        if (down) held[action] = true;
        else
        {
            held.Remove(action);
            if (_emittedStrength.TryGetValue(player, out var emitted)) emitted.Remove(action);
        }

        // The merged view (SampleActions) is the union across slots.
        var merged = false;
        foreach (var pair in _heldByPlayer)
        {
            if (pair.Value.TryGetValue(action, out var value) && value) { merged = true; break; }
        }
        if (merged) _held[action] = true;
        else _held.Remove(action);

        if (down) UpdateStrength(map, player, action);
        return new InputTransition(action, down, player);
    }

    private bool IsDown(ActionMap map, int player, string action)
    {
        if (HasDigitalSource(map, player, action)) return true;
        if (_heldAxisDirections.TryGetValue(player, out var directions))
        {
            foreach (var direction in directions)
                if (map.AxisDirectionAction(direction) == action) return true;
        }
        return false;
    }

    /// <summary>Full-strength (digital) sources of the action on its slot.</summary>
    private bool HasDigitalSource(ActionMap map, int player, string action)
    {
        if (player == 0)
        {
            foreach (var pair in map.Bindings)
                if (pair.Value == action && _pressedKeys.Contains(pair.Key)) return true;
            foreach (var pair in map.MouseButtons)
                if (pair.Value == action && _pressedMouseButtons.Contains(pair.Key)) return true;
            foreach (var chord in map.Chords)
                if (chord.Action == action && ChordHeld(chord)) return true;
            if (_heldTouches.Contains(action)) return true;
        }
        if (_pressedButtons.TryGetValue(player, out var buttons))
        {
            foreach (var pair in map.Buttons)
                if (pair.Value == action && buttons.Contains(pair.Key)) return true;
        }
        return false;
    }

    /// <summary>
    /// Recomputes one held action's press strength (0..255) for one slot and
    /// queues a change event when it moves. Digital sources hold 255 (the
    /// implicit held default, never emitted), axis sources contribute their
    /// magnitude; on release the value is cleared. Drained with
    /// <see cref="TakeStrengthChanges"/>.
    /// </summary>
    private void UpdateStrength(ActionMap map, int player, string? action)
    {
        if (action is null) return;
        if (!_heldByPlayer.TryGetValue(player, out var held) ||
            !held.TryGetValue(action, out var down) || !down)
        {
            if (_emittedStrength.TryGetValue(player, out var stale)) stale.Remove(action);
            return;
        }

        byte strength = HasDigitalSource(map, player, action) ? (byte)255 : (byte)0;
        if (strength < 255 &&
            _heldAxisDirections.TryGetValue(player, out var directions) &&
            _axisValues.TryGetValue(player, out var axisValues))
        {
            foreach (var direction in directions)
            {
                if (map.AxisDirectionAction(direction) != action) continue;
                if (!axisValues.TryGetValue(direction[..^1], out var value)) continue;
                var quantized = (byte)Math.Clamp((int)(MathF.Abs(value) * 255f + 0.5f), 0, 255);
                if (quantized > strength) strength = quantized;
            }
        }

        if (!_emittedStrength.TryGetValue(player, out var emitted))
            _emittedStrength[player] = emitted = new Dictionary<string, byte>(StringComparer.Ordinal);
        if (emitted.TryGetValue(action, out var previous))
        {
            if (previous == strength) return;
        }
        else if (strength == 255)
        {
            // 255 is the implicit held default; emit only real deviations.
            return;
        }
        emitted[action] = strength;
        _pendingStrengths.Add(new StrengthChange(action, strength, player));
    }

    private bool ChordHeld(ActionMap.ChordBinding chord)
    {
        if (!_pressedKeys.Contains(chord.Key)) return false;
        foreach (var modifier in chord.Modifiers)
            if (!_pressedKeys.Contains(modifier)) return false;
        return true;
    }

    public IReadOnlyDictionary<string, bool> SampleActions() => _held;

    public void Clear()
    {
        _pressedKeys.Clear();
        _pressedButtons.Clear();
        _pressedMouseButtons.Clear();
        _heldAxisDirections.Clear();
        _heldTouches.Clear();
        _heldByPlayer.Clear();
        _held.Clear();
        _touches.Clear();
        _touchOrigins.Clear();
        _analogValues.Clear();
        _axisValues.Clear();
        _emittedStrength.Clear();
        _pendingPulses.Clear();
        _pendingAnalogs.Clear();
        _pendingStrengths.Clear();
        _lastClickMs.Clear();
        _relativeDx = 0f;
        _relativeDy = 0f;
        _text.Clear();
        _pointerX = 0;
        _pointerY = 0;
        _pointerDown = false;
    }
}

/// <summary>One quantized analog channel change (0..255) for one input slot
/// (0 = shared, 1..7 = gamepads; 0 keeps single-player streams unchanged).</summary>
public readonly record struct AnalogChange(string Channel, byte Value, int Player = 0);

/// <summary>
/// One action strength change (0..255) for one input slot: an analog-driven
/// action's press magnitude while held (half-pushed stick = half strength).
/// Digital sources hold full strength and need no events.
/// </summary>
public readonly record struct StrengthChange(string Action, byte Value, int Player = 0);
