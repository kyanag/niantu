using System.Text.Json;

namespace Niantu.Input;

/// <summary>
/// Host-side, device-neutral input policy: translates raw device vocabulary
/// (key names such as "A"/"Left", gamepad buttons such as "a"/"dpleft", axes
/// such as "leftx", touch/pointer regions) into stable simulation actions
/// ("move.left"). The simulation only ever sees action names, never devices.
/// Axes become discrete press/release transitions with hysteresis and touch
/// regions become held actions while the pointer is inside them, so recorded
/// input stays deterministic event data.
/// </summary>
public sealed class ActionMap
{
    private readonly Dictionary<string, string> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _buttons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _mouseButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _wheels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _doubleClicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AxisBinding> _axes = new();
    private readonly List<TouchBinding> _touches = new();
    private readonly List<SwipeBinding> _swipes = new();
    private readonly List<ChordBinding> _chords = new();
    private readonly List<AnalogBinding> _analogs = new();

    /// <summary>Mouse button names the map understands (SDL-style).</summary>
    public static readonly IReadOnlyList<string> MouseButtonNames =
        new[] { "left", "right", "middle", "x1", "x2" };

    /// <summary>Wheel directions the map understands.</summary>
    public static readonly IReadOnlyList<string> WheelDirections =
        new[] { "up", "down", "left", "right" };

    /// <summary>
    /// One gamepad axis mapped to zero, one or two directional actions.
    /// A direction presses at Threshold and releases below Release
    /// (hysteresis, both magnitudes 0..1).
    /// </summary>
    public readonly record struct AxisBinding(
        string Axis,
        string? NegativeAction,
        string? PositiveAction,
        float Threshold,
        float Release);

    /// <summary>One touch/pointer region mapped to a held action.</summary>
    public readonly record struct TouchBinding(int X, int Y, int Width, int Height, string Action)
    {
        public bool Contains(int px, int py) =>
            px >= X && py >= Y && px < X + Width && py < Y + Height;
    }

    /// <summary>
    /// One swipe gesture mapped to a one-tick action pulse. Detection is pure
    /// geometry (press point to release point), never timing.
    /// </summary>
    public readonly record struct SwipeBinding(string Direction, string Action, int MinDistance);

    /// <summary>
    /// One chord: the action is down while the key and every modifier key are
    /// held together (Ctrl+A style). Modifiers are ordinary key names, so they
    /// can be bound to actions of their own.
    /// </summary>
    public readonly record struct ChordBinding(string Key, string Action, IReadOnlyList<string> Modifiers);

    /// <summary>
    /// One analog channel: a raw device axis quantized to a 0..255 value the
    /// simulation can read. "signed" maps -1..1 to 0..255 (128 = neutral),
    /// "unsigned" maps 0..1 (0 = rest, triggers).
    /// </summary>
    public readonly record struct AnalogBinding(
        string Channel,
        string Axis,
        string Range,
        bool Invert,
        float Deadzone);

    /// <summary>
    /// Arrow keys, WASD, Space/Z to jump and the matching gamepad defaults.
    /// Menu vocabulary: Enter/X or gamepad x confirms, Escape or gamepad b
    /// cancels, Tab or gamepad y opens a game's overlay (the VN backlog).
    /// </summary>
    public static ActionMap Default()
    {
        var map = new ActionMap();
        map.Bind("Left", "move.left");
        map.Bind("A", "move.left");
        map.Bind("Right", "move.right");
        map.Bind("D", "move.right");
        map.Bind("Up", "move.up");
        map.Bind("W", "move.up");
        map.Bind("Down", "move.down");
        map.Bind("S", "move.down");
        map.Bind("Space", "jump");
        map.Bind("Z", "jump");
        map.Bind("Enter", "confirm");
        map.Bind("X", "confirm");
        map.Bind("Escape", "cancel");
        map.Bind("Tab", "backlog");
        map.BindButton("dpleft", "move.left");
        map.BindButton("dpright", "move.right");
        map.BindButton("dpup", "move.up");
        map.BindButton("dpdown", "move.down");
        map.BindButton("a", "jump");
        map.BindButton("x", "confirm");
        map.BindButton("b", "cancel");
        map.BindButton("y", "backlog");
        map.BindAxis("leftx", "move.left", "move.right");
        map.BindAxis("lefty", "move.up", "move.down");
        map.BindMouseButton("right", "pointer.right");
        map.BindMouseButton("middle", "pointer.middle");
        map.BindWheel("up", "wheel.up");
        map.BindWheel("down", "wheel.down");
        map.BindWheel("left", "wheel.left");
        map.BindWheel("right", "wheel.right");
        return map;
    }

    public IReadOnlyDictionary<string, string> Bindings => _bindings;
    public IReadOnlyDictionary<string, string> Buttons => _buttons;
    public IReadOnlyDictionary<string, string> MouseButtons => _mouseButtons;
    public IReadOnlyDictionary<string, string> Wheels => _wheels;
    public IReadOnlyDictionary<string, string> DoubleClicks => _doubleClicks;
    public IReadOnlyList<ChordBinding> Chords => _chords;
    public IReadOnlyList<AxisBinding> Axes => _axes;
    public IReadOnlyList<TouchBinding> Touches => _touches;
    public IReadOnlyList<SwipeBinding> Swipes => _swipes;
    public IReadOnlyList<AnalogBinding> Analogs => _analogs;

    /// <summary>Binds a key to an action. Rebinding the same key replaces the previous binding.</summary>
    public void Bind(string key, string action)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("key name is required", nameof(key));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _bindings[key] = action;
    }

    public bool Unbind(string key) => _bindings.Remove(key);

    /// <summary>Binds a gamepad button (device name such as "a", "dpleft") to an action.</summary>
    public void BindButton(string button, string action)
    {
        if (string.IsNullOrWhiteSpace(button))
            throw new ArgumentException("button name is required", nameof(button));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _buttons[button] = action;
    }

    public bool UnbindButton(string button) => _buttons.Remove(button);

    /// <summary>
    /// Binds a mouse button ("left" / "right" / "middle" / "x1" / "x2") to an
    /// action with held semantics like a key. The left button additionally
    /// drives the pointer channel regardless of its binding.
    /// </summary>
    public void BindMouseButton(string button, string action)
    {
        if (!MouseButtonNames.Contains(button, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException(
                $"mouse button must be one of {string.Join("/", MouseButtonNames)}", nameof(button));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _mouseButtons[button] = action;
    }

    public bool UnbindMouseButton(string button) => _mouseButtons.Remove(button);

    public string? MouseButtonActionFor(string? button) =>
        button is not null && _mouseButtons.TryGetValue(button, out var action) ? action : null;

    /// <summary>
    /// Binds one wheel direction ("up" / "down" / "left" / "right") to an
    /// action. Each wheel notch queues a one-tick action pulse like a swipe.
    /// </summary>
    public void BindWheel(string direction, string action)
    {
        if (!WheelDirections.Contains(direction, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException(
                $"wheel direction must be one of {string.Join("/", WheelDirections)}", nameof(direction));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _wheels[direction] = action;
    }

    public bool UnbindWheel(string direction) => _wheels.Remove(direction);

    public string? WheelActionFor(string? direction) =>
        direction is not null && _wheels.TryGetValue(direction, out var action) ? action : null;

    /// <summary>
    /// Binds a mouse button's double-click ("left" / "right" / "middle" /
    /// "x1" / "x2") to an action. Two clicks inside the source's
    /// double-click window queue a one-tick action pulse like a swipe.
    /// </summary>
    public void BindDoubleClick(string button, string action)
    {
        if (!MouseButtonNames.Contains(button, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException(
                $"mouse button must be one of {string.Join("/", MouseButtonNames)}", nameof(button));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _doubleClicks[button] = action;
    }

    public bool UnbindDoubleClick(string button) => _doubleClicks.Remove(button);

    public string? DoubleClickActionFor(string? button) =>
        button is not null && _doubleClicks.TryGetValue(button, out var action) ? action : null;

    /// <summary>
    /// Binds a chord: <paramref name="action"/> is down while
    /// <paramref name="key"/> and every modifier key are held together
    /// (Ctrl+A style). Releasing any part releases the action. A chord is
    /// just another action source, so it merges with plain bindings of the
    /// same action. Modifiers are ordinary key names.
    /// </summary>
    public void BindChord(string key, string action, params string[] modifiers)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("key name is required", nameof(key));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        if (modifiers is null || modifiers.Length == 0)
            throw new ArgumentException("at least one modifier key is required", nameof(modifiers));
        foreach (var modifier in modifiers)
        {
            if (string.IsNullOrWhiteSpace(modifier))
                throw new ArgumentException("modifier key names must not be empty", nameof(modifiers));
        }
        if (modifiers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != modifiers.Length)
            throw new ArgumentException("modifier keys must be distinct", nameof(modifiers));
        if (modifiers.Contains(key, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("the chord key cannot also be its own modifier", nameof(modifiers));

        _chords.RemoveAll(existing =>
            existing.Key.Equals(key, StringComparison.OrdinalIgnoreCase) &&
            existing.Action == action);
        _chords.Add(new ChordBinding(key, action, modifiers.ToArray()));
    }

    public bool UnbindChord(string key, string action) =>
        _chords.RemoveAll(existing =>
            existing.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && existing.Action == action) > 0;

    /// <summary>Actions of every chord involving the key (its key or one of its modifiers).</summary>
    public IEnumerable<string> ChordActionsFor(string keyName)
    {
        foreach (var chord in _chords)
        {
            if (chord.Key.Equals(keyName, StringComparison.OrdinalIgnoreCase) ||
                chord.Modifiers.Contains(keyName, StringComparer.OrdinalIgnoreCase))
                yield return chord.Action;
        }
    }

    /// <summary>
    /// Binds a gamepad axis (device name such as "leftx", "righttrigger") to up
    /// to two directional actions. At least one action is required; release
    /// must be below threshold (hysteresis).
    /// </summary>
    public void BindAxis(
        string axis,
        string? negativeAction,
        string? positiveAction,
        float threshold = 0.5f,
        float release = 0.4f)
    {
        if (string.IsNullOrWhiteSpace(axis))
            throw new ArgumentException("axis name is required", nameof(axis));
        if (negativeAction is null && positiveAction is null)
            throw new ArgumentException("an axis needs at least one action", nameof(axis));
        if (threshold <= 0f || threshold > 1f)
            throw new ArgumentOutOfRangeException(nameof(threshold), "threshold must be in (0, 1]");
        if (release < 0f || release >= threshold)
            throw new ArgumentOutOfRangeException(nameof(release), "release must be in [0, threshold)");

        _axes.RemoveAll(existing => string.Equals(existing.Axis, axis, StringComparison.OrdinalIgnoreCase));
        _axes.Add(new AxisBinding(axis, negativeAction, positiveAction, threshold, release));
    }

    /// <summary>
    /// Binds a touch/pointer region (logical viewport pixels) to a held action:
    /// the action is down while the pointer is inside the rect. Regions may
    /// overlap; a point activates every region containing it.
    /// </summary>
    public void BindTouch(int x, int y, int width, int height, string action)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "touch region must have positive size");
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        _touches.Add(new TouchBinding(x, y, width, height, action));
    }

    /// <summary>Every action whose touch region contains the point.</summary>
    public IEnumerable<string> TouchActionsAt(int x, int y)
    {
        foreach (var touch in _touches)
        {
            if (touch.Contains(x, y)) yield return touch.Action;
        }
    }

    /// <summary>
    /// Binds a swipe gesture ("left" / "right" / "up" / "down") to a one-tick
    /// action pulse. Detection is pure geometry: the press-to-release
    /// displacement must dominate one axis and reach MinDistance.
    /// </summary>
    public void BindSwipe(string direction, string action, int minDistance = 24)
    {
        if (direction is not ("left" or "right" or "up" or "down"))
            throw new ArgumentException("swipe direction must be left, right, up or down", nameof(direction));
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("action name is required", nameof(action));
        if (minDistance < 4)
            throw new ArgumentOutOfRangeException(nameof(minDistance), "minDistance must be >= 4");
        _swipes.Add(new SwipeBinding(direction, action, minDistance));
    }

    /// <summary>
    /// Binds a raw device axis to a named analog channel (0..255). Range
    /// "signed" maps -1..1 to 0..255 (128 = neutral), "unsigned" maps 0..1
    /// (triggers). Values inside the deadzone collapse to neutral.
    /// </summary>
    public void BindAnalog(
        string channel,
        string axis,
        string range = "signed",
        bool invert = false,
        float deadzone = 0.08f)
    {
        if (string.IsNullOrWhiteSpace(channel))
            throw new ArgumentException("channel name is required", nameof(channel));
        if (string.IsNullOrWhiteSpace(axis))
            throw new ArgumentException("axis name is required", nameof(axis));
        if (range is not ("signed" or "unsigned"))
            throw new ArgumentException("range must be 'signed' or 'unsigned'", nameof(range));
        if (deadzone < 0f || deadzone >= 0.95f)
            throw new ArgumentOutOfRangeException(nameof(deadzone), "deadzone must be in [0, 0.95)");

        _analogs.RemoveAll(existing => string.Equals(existing.Channel, channel, StringComparison.Ordinal));
        _analogs.Add(new AnalogBinding(channel, axis, range, invert, deadzone));
    }

    public string? ActionFor(string? keyName) =>
        keyName is not null && _bindings.TryGetValue(keyName, out var action) ? action : null;

    public string? ButtonActionFor(string? button) =>
        button is not null && _buttons.TryGetValue(button, out var action) ? action : null;

    public AxisBinding? AxisBindingFor(string? axis)
    {
        if (axis is null) return null;
        foreach (var binding in _axes)
        {
            if (string.Equals(binding.Axis, axis, StringComparison.OrdinalIgnoreCase)) return binding;
        }
        return null;
    }

    /// <summary>Action behind a held axis direction key such as "leftx+" or "leftx-".</summary>
    public string? AxisDirectionAction(string directionKey)
    {
        var binding = AxisBindingFor(directionKey[..^1]);
        if (binding is null) return null;
        return directionKey[^1] == '+' ? binding.Value.PositiveAction : binding.Value.NegativeAction;
    }

    public string ToJson(bool indented = false) =>
        JsonSerializer.Serialize(
            ToDto(),
            (indented ? ActionMapJsonContext.Indented : ActionMapJsonContext.Compact).ActionMapBindingDto);

    public static ActionMap FromJson(string json, string source = "<memory>")
    {
        ActionMapBindingDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(json, ActionMapJsonContext.Compact.ActionMapBindingDto);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: invalid action map JSON: {exception.Message}");
        }

        if (dto?.Bindings is null)
            throw new InvalidDataException($"{source}: action map needs a \"bindings\" object");

        var map = new ActionMap();
        foreach (var pair in dto.Bindings)
        {
            if (map._bindings.ContainsKey(pair.Key))
                throw new InvalidDataException(
                    $"{source}: key '{pair.Key}' is bound twice (key names are case-insensitive)");
            map.Bind(pair.Key, pair.Value);
        }

        foreach (var pair in dto.Buttons ?? new Dictionary<string, string>())
        {
            if (map._buttons.ContainsKey(pair.Key))
                throw new InvalidDataException(
                    $"{source}: gamepad button '{pair.Key}' is bound twice (button names are case-insensitive)");
            map.BindButton(pair.Key, pair.Value);
        }

        foreach (var pair in dto.MouseButtons ?? new Dictionary<string, string>())
        {
            if (map._mouseButtons.ContainsKey(pair.Key))
                throw new InvalidDataException(
                    $"{source}: mouse button '{pair.Key}' is bound twice (button names are case-insensitive)");
            try
            {
                map.BindMouseButton(pair.Key, pair.Value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: mouse button '{pair.Key}': {exception.Message}");
            }
        }

        foreach (var pair in dto.Wheels ?? new Dictionary<string, string>())
        {
            if (map._wheels.ContainsKey(pair.Key))
                throw new InvalidDataException(
                    $"{source}: wheel direction '{pair.Key}' is bound twice (directions are case-insensitive)");
            try
            {
                map.BindWheel(pair.Key, pair.Value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: wheel '{pair.Key}': {exception.Message}");
            }
        }

        foreach (var pair in dto.DoubleClicks ?? new Dictionary<string, string>())
        {
            if (map._doubleClicks.ContainsKey(pair.Key))
                throw new InvalidDataException(
                    $"{source}: double-click '{pair.Key}' is bound twice (button names are case-insensitive)");
            try
            {
                map.BindDoubleClick(pair.Key, pair.Value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: double-click '{pair.Key}': {exception.Message}");
            }
        }

        foreach (var chord in dto.Chords ?? new List<ActionMapChordDto>())
        {
            if (string.IsNullOrWhiteSpace(chord.Key) || string.IsNullOrWhiteSpace(chord.Action))
                throw new InvalidDataException($"{source}: every chord binding needs \"key\" and \"action\"");
            try
            {
                map.BindChord(chord.Key!, chord.Action!, (chord.Modifiers ?? new List<string>()).ToArray());
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: chord '{chord.Key}': {exception.Message}");
            }
        }

        foreach (var axis in dto.Axes ?? new List<ActionMapAxisDto>())
        {
            if (string.IsNullOrWhiteSpace(axis.Axis))
                throw new InvalidDataException($"{source}: every axis binding needs an \"axis\" name");
            try
            {
                map.BindAxis(axis.Axis!, axis.Negative, axis.Positive, axis.Threshold, axis.Release);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: axis '{axis.Axis}': {exception.Message}");
            }
        }

        foreach (var touch in dto.Touches ?? new List<ActionMapTouchDto>())
        {
            if (string.IsNullOrWhiteSpace(touch.Action))
                throw new InvalidDataException($"{source}: every touch binding needs an \"action\"");
            try
            {
                map.BindTouch(touch.X, touch.Y, touch.Width, touch.Height, touch.Action!);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: touch region: {exception.Message}");
            }
        }

        foreach (var swipe in dto.Swipes ?? new List<ActionMapSwipeDto>())
        {
            if (string.IsNullOrWhiteSpace(swipe.Action) || string.IsNullOrWhiteSpace(swipe.Direction))
                throw new InvalidDataException($"{source}: every swipe binding needs \"direction\" and \"action\"");
            try
            {
                map.BindSwipe(swipe.Direction!, swipe.Action!, swipe.MinDistance);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: swipe '{swipe.Direction}': {exception.Message}");
            }
        }

        foreach (var analog in dto.Analogs ?? new List<ActionMapAnalogDto>())
        {
            if (string.IsNullOrWhiteSpace(analog.Channel) || string.IsNullOrWhiteSpace(analog.Axis))
                throw new InvalidDataException($"{source}: every analog binding needs \"channel\" and \"axis\"");
            try
            {
                map.BindAnalog(analog.Channel!, analog.Axis!, analog.Range ?? "signed", analog.Invert, analog.Deadzone);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"{source}: analog '{analog.Channel}': {exception.Message}");
            }
        }

        return map;
    }

    private ActionMapBindingDto ToDto()
    {
        var dto = new ActionMapBindingDto { Bindings = _bindings };
        if (_buttons.Count > 0) dto.Buttons = _buttons;
        if (_mouseButtons.Count > 0) dto.MouseButtons = _mouseButtons;
        if (_wheels.Count > 0) dto.Wheels = _wheels;
        if (_doubleClicks.Count > 0) dto.DoubleClicks = _doubleClicks;
        if (_chords.Count > 0)
        {
            dto.Chords = _chords
                .Select(chord => new ActionMapChordDto
                {
                    Key = chord.Key,
                    Action = chord.Action,
                    Modifiers = chord.Modifiers.ToList()
                })
                .ToList();
        }
        if (_axes.Count > 0)
        {
            dto.Axes = _axes
                .Select(binding => new ActionMapAxisDto
                {
                    Axis = binding.Axis,
                    Negative = binding.NegativeAction,
                    Positive = binding.PositiveAction,
                    Threshold = binding.Threshold,
                    Release = binding.Release
                })
                .ToList();
        }
        if (_touches.Count > 0)
        {
            dto.Touches = _touches
                .Select(touch => new ActionMapTouchDto
                {
                    X = touch.X,
                    Y = touch.Y,
                    Width = touch.Width,
                    Height = touch.Height,
                    Action = touch.Action
                })
                .ToList();
        }
        if (_swipes.Count > 0)
        {
            dto.Swipes = _swipes
                .Select(swipe => new ActionMapSwipeDto
                {
                    Direction = swipe.Direction,
                    Action = swipe.Action,
                    MinDistance = swipe.MinDistance
                })
                .ToList();
        }
        if (_analogs.Count > 0)
        {
            dto.Analogs = _analogs
                .Select(analog => new ActionMapAnalogDto
                {
                    Channel = analog.Channel,
                    Axis = analog.Axis,
                    Range = analog.Range,
                    Invert = analog.Invert,
                    Deadzone = analog.Deadzone
                })
                .ToList();
        }
        return dto;
    }
}
