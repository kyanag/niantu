using Niantu.Abstractions;
using Niantu.Assets;
using Niantu.Core;
using Niantu.Headless;
using Niantu.Input;
using System.Runtime.InteropServices;
using SdlApi = global::SDL.SDL3;
using SdlAudioDeviceID = global::SDL.SDL_AudioDeviceID;
using SdlAudioFormat = global::SDL.SDL_AudioFormat;
using SdlAudioSpec = global::SDL.SDL_AudioSpec;
using SdlAudioStream = global::SDL.SDL_AudioStream;
using SdlEvent = global::SDL.SDL_Event;
using SdlGamepad = global::SDL.SDL_Gamepad;
using SdlGamepadAxis = global::SDL.SDL_GamepadAxis;
using SdlGamepadButton = global::SDL.SDL_GamepadButton;
using SdlJoystickID = global::SDL.SDL_JoystickID;
using SdlPenAxis = global::SDL.SDL_PenAxis;
using SdlEventType = global::SDL.SDL_EventType;
using SdlInitFlags = global::SDL.SDL_InitFlags;
using SdlScancode = global::SDL.SDL_Scancode;
using SdlWheelDirection = global::SDL.SDL_MouseWheelDirection;
using SdlWindow = global::SDL.SDL_Window;
using SdlWindowFlags = global::SDL.SDL_WindowFlags;

namespace Niantu.Platform.SDL3;

/// <summary>What one event pump produced: action transitions, an optional
/// pointer state, queued swipe pulses/analog changes and the quit flag.</summary>
public sealed class FrameInput
{
    public FrameInput(
        bool quitRequested,
        IReadOnlyList<InputTransition> transitions,
        PointerSample? pointer = null,
        IReadOnlyList<string>? swipePulses = null,
        IReadOnlyList<AnalogChange>? analogChanges = null,
        IReadOnlyList<TouchChange>? touchChanges = null,
        IReadOnlyList<StrengthChange>? strengthChanges = null,
        int relativeDx = 0,
        int relativeDy = 0,
        string? text = null)
    {
        QuitRequested = quitRequested;
        Transitions = transitions;
        Pointer = pointer;
        SwipePulses = swipePulses ?? Array.Empty<string>();
        AnalogChanges = analogChanges ?? Array.Empty<AnalogChange>();
        TouchChanges = touchChanges ?? Array.Empty<TouchChange>();
        StrengthChanges = strengthChanges ?? Array.Empty<StrengthChange>();
        RelativeDx = relativeDx;
        RelativeDy = relativeDy;
        Text = text ?? string.Empty;
    }

    public bool QuitRequested { get; }
    public IReadOnlyList<InputTransition> Transitions { get; }
    public PointerSample? Pointer { get; }
    /// <summary>Swipe gestures detected this pump (one-tick action pulses).</summary>
    public IReadOnlyList<string> SwipePulses { get; }
    /// <summary>Quantized analog channel changes this pump.</summary>
    public IReadOnlyList<AnalogChange> AnalogChanges { get; }
    /// <summary>Touch point changes this pump (finger and pen, with pressure).</summary>
    public IReadOnlyList<TouchChange> TouchChanges { get; }
    public IReadOnlyList<StrengthChange> StrengthChanges { get; }
    /// <summary>Mouse motion delta of the pump, in logical pixels.</summary>
    public int RelativeDx { get; }
    public int RelativeDy { get; }
    /// <summary>Text composed during the pump (IME commits included).</summary>
    public string Text { get; }
}

public sealed class Sdl3PlatformOptions
{
    public string Title { get; init; } = "niantu";
    public int LogicalWidth { get; init; } = 320;
    public int LogicalHeight { get; init; } = 180;
    /// <summary>Window size multiplier over the logical resolution.</summary>
    public int WindowScale { get; init; } = 3;
    public bool Resizable { get; init; } = true;
    /// <summary>Create the window hidden (smoke tests, CI).</summary>
    public bool Hidden { get; init; }
    public bool VSync { get; init; } = true;
    public ActionMap Actions { get; init; } = ActionMap.Default();
    /// <summary>Key names that quit the host instead of producing actions.</summary>
    public IReadOnlyList<string> QuitKeys { get; init; } = new[] { "Escape" };
}

/// <summary>
/// SDL3-backed host platform: window, event pump and action mapping. This is
/// the only place SDL types appear; everything outside sees the ports from
/// Niantu.Abstractions plus plain action names. The window surface is consumed
/// by <see cref="Sdl3Renderer"/>, which draws the same DrawList the software
/// renderer consumes headlessly.
/// </summary>
public sealed unsafe class Sdl3Platform : IPlatform, IHaptics, IDisposable
{
    private readonly Sdl3PlatformOptions _options;
    private readonly ActionInputSource _input = new();
    private readonly Dictionary<SdlJoystickID, nint> _gamepads = new();
    /// <summary>Gamepad device to player slot (1..7); slot 0 is the shared
    /// keyboard/mouse/touch stream. Slots free up on unplug.</summary>
    private readonly Dictionary<SdlJoystickID, int> _padSlots = new();
    private readonly Sdl3Audio _audio = new();
    private readonly SdlWindow* _window;
    private bool _disposed;

    private Sdl3Platform(Sdl3PlatformOptions options, SdlWindow* window)
    {
        _options = options;
        _window = window;
    }

    public string Name => "sdl3";
    public IInputSource Input => _input;
    public IAudio Audio => _audio;
    public IHaptics Haptics => this;
    public IFileSystem Files { get; } = new SystemFileSystem();

    /// <summary>Logical simulation resolution the renderer letterboxes into the window.</summary>
    public int LogicalWidth => _options.LogicalWidth;
    public int LogicalHeight => _options.LogicalHeight;

    public static Sdl3Platform Create(Sdl3PlatformOptions? options = null)
    {
        options ??= new Sdl3PlatformOptions();
        if (options.LogicalWidth <= 0 || options.LogicalHeight <= 0)
            throw new ArgumentException("logical dimensions must be positive");
        if (options.WindowScale < 1)
            throw new ArgumentException("window scale must be >= 1");

        if (!SdlApi.SDL_Init(SdlInitFlags.SDL_INIT_VIDEO | SdlInitFlags.SDL_INIT_EVENTS | SdlInitFlags.SDL_INIT_GAMEPAD))
            throw new InvalidOperationException($"SDL_Init failed: {SdlApi.SDL_GetError()}");

        var flags = SdlWindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
        if (options.Resizable) flags |= SdlWindowFlags.SDL_WINDOW_RESIZABLE;
        if (options.Hidden) flags |= SdlWindowFlags.SDL_WINDOW_HIDDEN;

        var window = SdlApi.SDL_CreateWindow(
            options.Title,
            options.LogicalWidth * options.WindowScale,
            options.LogicalHeight * options.WindowScale,
            flags);
        if (window is null)
        {
            var error = SdlApi.SDL_GetError();
            SdlApi.SDL_Quit();
            throw new InvalidOperationException($"SDL_CreateWindow failed: {error}");
        }

        return new Sdl3Platform(options, window);
    }

    /// <summary>Creates a renderer that draws into this window.</summary>
    public Sdl3Renderer CreateRenderer(Sdl3RendererOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var renderer = SdlApi.SDL_CreateRenderer(_window, (byte*)null);
        if (renderer is null)
            throw new InvalidOperationException($"SDL_CreateRenderer failed: {SdlApi.SDL_GetError()}");

        return new Sdl3Renderer(
            renderer,
            _options.LogicalWidth,
            _options.LogicalHeight,
            _options.VSync,
            options ?? new Sdl3RendererOptions());
    }

    /// <summary>
    /// Drains the platform event queue. Keyboard events are translated to
    /// actions through the <see cref="ActionMap"/>; repeated key-down events
    /// (key repeat) are ignored so a held key is one transition pair.
    /// </summary>
    public FrameInput PumpEvents()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var transitions = new List<InputTransition>();
        var touchChanges = new List<TouchChange>();
        PointerSample? pointer = null;
        var quit = false;

        SdlEvent sdlEvent;
        while (SdlApi.SDL_PollEvent(&sdlEvent))
        {
            switch ((SdlEventType)sdlEvent.type)
            {
                case SdlEventType.SDL_EVENT_QUIT:
                case SdlEventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
                    quit = true;
                    break;

                case SdlEventType.SDL_EVENT_KEY_DOWN:
                case SdlEventType.SDL_EVENT_KEY_UP:
                    var keyName = SdlApi.SDL_GetScancodeName(sdlEvent.key.scancode);
                    if (string.IsNullOrEmpty(keyName)) break;

                    if (IsQuitKey(keyName))
                    {
                        quit = true;
                        break;
                    }

                    // Key repeats are echo markers (hold-to-repeat UIs), not
                    // state changes.
                    transitions.AddRange(_input.UpdateKey(
                        _options.Actions, keyName, sdlEvent.key.down, echo: sdlEvent.key.repeat));
                    break;

                case SdlEventType.SDL_EVENT_GAMEPAD_ADDED:
                {
                    var pad = SdlApi.SDL_OpenGamepad(sdlEvent.gdevice.which);
                    if (pad is null) break;
                    // Gamepads take the lowest free player slot 1..7 (slot 0
                    // is the shared keyboard/mouse/touch stream); a pad beyond
                    // that is opened no further and ignored.
                    var slot = -1;
                    for (var candidate = 1; candidate < InputState.MaxPlayers; candidate++)
                    {
                        if (!_padSlots.ContainsValue(candidate)) { slot = candidate; break; }
                    }
                    if (slot < 0)
                    {
                        SdlApi.SDL_CloseGamepad(pad);
                        break;
                    }
                    _padSlots[sdlEvent.gdevice.which] = slot;
                    _gamepads[sdlEvent.gdevice.which] = (nint)pad;
                    break;
                }

                case SdlEventType.SDL_EVENT_GAMEPAD_REMOVED:
                    _padSlots.Remove(sdlEvent.gdevice.which);
                    if (_gamepads.Remove(sdlEvent.gdevice.which, out var handle))
                        SdlApi.SDL_CloseGamepad((SdlGamepad*)handle);
                    break;

                case SdlEventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN:
                case SdlEventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                {
                    if (!_padSlots.TryGetValue(sdlEvent.gbutton.which, out var player)) break;
                    var buttonName = SdlApi.SDL_GetGamepadStringForButton((SdlGamepadButton)sdlEvent.gbutton.button);
                    if (string.IsNullOrEmpty(buttonName)) break;

                    var buttonTransition =
                        _input.UpdateGamepadButton(_options.Actions, buttonName, sdlEvent.gbutton.down, player);
                    if (buttonTransition is not null) transitions.Add(buttonTransition.Value);
                    break;
                }

                case SdlEventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                {
                    if (!_padSlots.TryGetValue(sdlEvent.gaxis.which, out var player)) break;
                    var axisName = SdlApi.SDL_GetGamepadStringForAxis((SdlGamepadAxis)sdlEvent.gaxis.axis);
                    if (string.IsNullOrEmpty(axisName)) break;

                    transitions.AddRange(
                        _input.UpdateGamepadAxis(_options.Actions, axisName, sdlEvent.gaxis.value / 32767f, player));
                    break;
                }

                // Pointer channel: mouse and touch feed the same logical-pixel
                // pointer state; touch regions become held actions while the
                // pointer is inside them.
                case SdlEventType.SDL_EVENT_MOUSE_MOTION:
                    transitions.AddRange(_input.PointerMove(
                        _options.Actions,
                        ToLogicalX(sdlEvent.motion.x),
                        ToLogicalY(sdlEvent.motion.y)));
                    _input.MoveRelative(
                        ToLogicalScale(sdlEvent.motion.xrel),
                        ToLogicalScale(sdlEvent.motion.yrel));
                    pointer = _input.Pointer;
                    break;

                case SdlEventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                case SdlEventType.SDL_EVENT_MOUSE_BUTTON_UP:
                {
                    var down = (SdlEventType)sdlEvent.type == SdlEventType.SDL_EVENT_MOUSE_BUTTON_DOWN;
                    var mouseName = MouseName(sdlEvent.button.button);
                    if (mouseName is null) break;

                    // The left button additionally drives the pointer channel
                    // (position + down) like a touch; every button can be bound
                    // to a held action through the action map.
                    if (mouseName == "left")
                    {
                        if (down)
                            transitions.AddRange(_input.PointerDown(
                                _options.Actions,
                                ToLogicalX(sdlEvent.button.x),
                                ToLogicalY(sdlEvent.button.y)));
                        else
                            transitions.AddRange(_input.PointerUp(_options.Actions));
                    }

                    var mouseTransition = _input.UpdateMouseButton(_options.Actions, mouseName, down);
                    if (mouseTransition is not null) transitions.Add(mouseTransition.Value);
                    pointer = _input.Pointer;
                    break;
                }

                // Wheel notches become one-tick action pulses through the
                // swipe pipeline (a flipped wheel is un-mirrored first).
                case SdlEventType.SDL_EVENT_MOUSE_WHEEL:
                {
                    var x = sdlEvent.wheel.x;
                    var y = sdlEvent.wheel.y;
                    if ((SdlWheelDirection)sdlEvent.wheel.direction == SdlWheelDirection.SDL_MOUSEWHEEL_FLIPPED)
                    {
                        x = -x;
                        y = -y;
                    }
                    if (y > 0f) _input.WheelPulse(_options.Actions, "up");
                    else if (y < 0f) _input.WheelPulse(_options.Actions, "down");
                    if (x > 0f) _input.WheelPulse(_options.Actions, "right");
                    else if (x < 0f) _input.WheelPulse(_options.Actions, "left");
                    break;
                }

                // Committed text (IME composition included) feeds the text
                // channel for name and chat entry.
                case SdlEventType.SDL_EVENT_TEXT_INPUT:
                {
                    var typed = Marshal.PtrToStringUTF8((nint)sdlEvent.text.text);
                    if (!string.IsNullOrEmpty(typed)) _input.AppendText(typed);
                    break;
                }

                case SdlEventType.SDL_EVENT_FINGER_DOWN:
                {
                    var fingerId = (int)sdlEvent.tfinger.fingerID;
                    var x = ToLogicalTouch(sdlEvent.tfinger.x);
                    var y = ToLogicalTouch(sdlEvent.tfinger.y);
                    transitions.AddRange(_input.PointerDown(_options.Actions, fingerId, x, y));
                    touchChanges.Add(new TouchChange(fingerId, x, y, QuantizePressure(sdlEvent.tfinger.pressure), true));
                    pointer = _input.Pointer;
                    break;
                }

                case SdlEventType.SDL_EVENT_FINGER_MOTION:
                {
                    var fingerId = (int)sdlEvent.tfinger.fingerID;
                    var x = ToLogicalTouch(sdlEvent.tfinger.x);
                    var y = ToLogicalTouch(sdlEvent.tfinger.y);
                    transitions.AddRange(_input.PointerMove(_options.Actions, fingerId, x, y));
                    touchChanges.Add(new TouchChange(fingerId, x, y, QuantizePressure(sdlEvent.tfinger.pressure), true));
                    pointer = _input.Pointer;
                    break;
                }

                case SdlEventType.SDL_EVENT_FINGER_UP:
                {
                    var fingerId = (int)sdlEvent.tfinger.fingerID;
                    transitions.AddRange(_input.PointerUp(_options.Actions, fingerId));
                    touchChanges.Add(new TouchChange(fingerId, 0, 0, 0, false));
                    pointer = _input.Pointer;
                    break;
                }

                // A pen is a touch point with pressure: contact enters the
                // same touch channel (slice C) and drives the pointer/regions
                // like a finger. Position rides on down/motion events; the
                // pressure value rides on pen-axis events (SDL_PEN_AXIS_PRESSURE).
                case SdlEventType.SDL_EVENT_PEN_DOWN:
                {
                    var penId = (int)sdlEvent.ptouch.which;
                    var x = ToLogicalX(sdlEvent.ptouch.x);
                    var y = ToLogicalY(sdlEvent.ptouch.y);
                    transitions.AddRange(_input.PointerDown(_options.Actions, penId, x, y));
                    touchChanges.Add(new TouchChange(penId, x, y, PenPressure(penId), true));
                    pointer = _input.Pointer;
                    break;
                }

                case SdlEventType.SDL_EVENT_PEN_MOTION:
                {
                    var penId = (int)sdlEvent.pmotion.which;
                    var x = ToLogicalX(sdlEvent.pmotion.x);
                    var y = ToLogicalY(sdlEvent.pmotion.y);
                    transitions.AddRange(_input.PointerMove(_options.Actions, penId, x, y));
                    touchChanges.Add(new TouchChange(penId, x, y, PenPressure(penId), true));
                    pointer = _input.Pointer;
                    break;
                }

                case SdlEventType.SDL_EVENT_PEN_AXIS:
                {
                    if (sdlEvent.paxis.axis != SdlPenAxis.SDL_PEN_AXIS_PRESSURE) break;
                    var penId = (int)sdlEvent.paxis.which;
                    var pressure = QuantizePressure(sdlEvent.paxis.value);
                    _penPressure[penId] = pressure;
                    touchChanges.Add(new TouchChange(
                        penId, ToLogicalX(sdlEvent.paxis.x), ToLogicalY(sdlEvent.paxis.y), pressure, true));
                    break;
                }

                case SdlEventType.SDL_EVENT_PEN_UP:
                {
                    var penId = (int)sdlEvent.ptouch.which;
                    transitions.AddRange(_input.PointerUp(_options.Actions, penId));
                    touchChanges.Add(new TouchChange(penId, 0, 0, 0, false));
                    _penPressure.Remove(penId);
                    pointer = _input.Pointer;
                    break;
                }
            }
        }

        var relative = _input.TakeRelativeDelta();
        var text = _input.TakeText();
        return new FrameInput(
            quit,
            transitions,
            pointer,
            _input.TakeSwipePulses(),
            _input.TakeAnalogChanges(),
            touchChanges,
            _input.TakeStrengthChanges(),
            relative.Dx,
            relative.Dy,
            text);
    }

    /// <summary>Window pixels to logical pixels (relative motion deltas).</summary>
    private float ToLogicalScale(float windowPixels)
    {
        int width, height;
        SdlApi.SDL_GetWindowSize(_window, &width, &height);
        return width > 0 ? windowPixels * _options.LogicalWidth / width : windowPixels;
    }

    private readonly Dictionary<int, byte> _penPressure = new();

    /// <summary>Last pressure seen for a pen (255 = firm contact until told otherwise).</summary>
    private byte PenPressure(int penId) =>
        _penPressure.TryGetValue(penId, out var pressure) ? pressure : (byte)255;

    private static byte QuantizePressure(float pressure) =>
        (byte)Math.Clamp((int)(pressure * 255f + 0.5f), 0, 255);

    private const byte MouseButtonLeft = 1;

    /// <summary>SDL mouse button code to action-map name, or null when unknown.</summary>
    private static string? MouseName(byte button) => button switch
    {
        1 => "left",
        2 => "middle",
        3 => "right",
        4 => "x1",
        5 => "x2",
        _ => null
    };

    private unsafe (int X, int Y) WindowSize()
    {
        int width = 0;
        int height = 0;
        SdlApi.SDL_GetWindowSize(_window, &width, &height);
        return (width, height);
    }

    private int ToLogicalX(float windowX)
    {
        var (width, _) = WindowSize();
        return width <= 0 ? (int)windowX : (int)MathF.Round(windowX * _options.LogicalWidth / width);
    }

    private int ToLogicalY(float windowY)
    {
        var (_, height) = WindowSize();
        return height <= 0 ? (int)windowY : (int)MathF.Round(windowY * _options.LogicalHeight / height);
    }

    /// <summary>Touch coordinates are normalized 0..1 of the window.</summary>
    private int ToLogicalTouch(float normalized) =>
        (int)MathF.Round(normalized * _options.LogicalWidth);

    private bool IsQuitKey(string keyName)
    {
        foreach (var key in _options.QuitKeys)
        {
            if (string.Equals(key, keyName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Queues a synthetic key event (SDL scancode name such as "Left" or "A").
    /// Automation and tests use this to drive a session without a physical
    /// keyboard; <see cref="PumpEvents"/> translates it like a real key.
    /// </summary>
    public void PushKey(string keyName, bool down)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var scancode = SdlApi.SDL_GetScancodeFromName(keyName);
        if (scancode == SdlScancode.SDL_SCANCODE_UNKNOWN)
            throw new ArgumentException($"unknown key name '{keyName}'", nameof(keyName));

        SdlEvent sdlEvent = default;
        sdlEvent.key.type = down ? SdlEventType.SDL_EVENT_KEY_DOWN : SdlEventType.SDL_EVENT_KEY_UP;
        sdlEvent.key.scancode = scancode;
        sdlEvent.key.down = down;
        sdlEvent.key.repeat = false;

        if (!SdlApi.SDL_PushEvent(&sdlEvent))
            throw new InvalidOperationException($"SDL_PushEvent failed: {SdlApi.SDL_GetError()}");
    }

    /// <summary>
    /// Queues a synthetic gamepad button event (SDL name such as "a" or
    /// "dpadleft"). Automation and tests use this to drive a session without a
    /// physical pad; <see cref="PumpEvents"/> translates it like a real press.
    /// The player slot defaults to the shared slot 0 (historical behavior).
    /// </summary>
    public void PushGamepadButton(string button, bool down, int player = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var buttonEnum = SdlApi.SDL_GetGamepadButtonFromString(button);
        if ((int)buttonEnum < 0)
            throw new ArgumentException($"unknown gamepad button '{button}'", nameof(button));

        SdlEvent sdlEvent = default;
        sdlEvent.gbutton.type = down
            ? SdlEventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN
            : SdlEventType.SDL_EVENT_GAMEPAD_BUTTON_UP;
        sdlEvent.gbutton.which = RegisterSyntheticPad(player);
        sdlEvent.gbutton.button = (byte)buttonEnum;
        sdlEvent.gbutton.down = down;

        if (!SdlApi.SDL_PushEvent(&sdlEvent))
            throw new InvalidOperationException($"SDL_PushEvent failed: {SdlApi.SDL_GetError()}");
    }

    /// <summary>
    /// Queues a synthetic gamepad axis sample (SDL axis name such as "leftx",
    /// value normalized to -1..1). <see cref="PumpEvents"/> applies the
    /// ActionMap's threshold/hysteresis like a real stick. The player slot
    /// defaults to the shared slot 0 (historical behavior).
    /// </summary>
    public void PushGamepadAxis(string axis, float value, int player = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (value < -1f || value > 1f)
            throw new ArgumentOutOfRangeException(nameof(value), "axis value must be -1..1");

        var axisEnum = SdlApi.SDL_GetGamepadAxisFromString(axis);
        if ((int)axisEnum < 0)
            throw new ArgumentException($"unknown gamepad axis '{axis}'", nameof(axis));

        SdlEvent sdlEvent = default;
        sdlEvent.gaxis.type = SdlEventType.SDL_EVENT_GAMEPAD_AXIS_MOTION;
        sdlEvent.gaxis.which = RegisterSyntheticPad(player);
        sdlEvent.gaxis.axis = (byte)axisEnum;
        sdlEvent.gaxis.value = (short)Math.Clamp((int)MathF.Round(value * 32767f), short.MinValue, short.MaxValue);

        if (!SdlApi.SDL_PushEvent(&sdlEvent))
            throw new InvalidOperationException($"SDL_PushEvent failed: {SdlApi.SDL_GetError()}");
    }

    private const int SyntheticDeviceBase = 10000;

    /// <summary>Maps a synthetic automation device onto a player slot (0 = shared).</summary>
    private SdlJoystickID RegisterSyntheticPad(int player)
    {
        if (player < 0 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(nameof(player), $"player slot must be in 0..{InputState.MaxPlayers - 1}");
        var deviceId = (SdlJoystickID)(SyntheticDeviceBase + player);
        _padSlots[deviceId] = player;
        return deviceId;
    }

    /// <summary>
    /// Rumbles one player slot's gamepad (or every connected pad when the
    /// player is -1): low/high motor strengths 0..1 for the given milliseconds.
    /// Slots without a physical pad are silently skipped.
    /// </summary>
    public void Rumble(int player, float low, float high, int durationMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (player < -1 || player >= InputState.MaxPlayers)
            throw new ArgumentOutOfRangeException(
                nameof(player), $"player slot must be -1 (every pad) or in 0..{InputState.MaxPlayers - 1}");
        if (low is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(low), "motor strength must be in [0, 1]");
        if (high is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(high), "motor strength must be in [0, 1]");
        if (durationMs < 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), "duration must be >= 0");

        var lowFrequency = (ushort)Math.Clamp((int)(low * 65535f + 0.5f), 0, 65535);
        var highFrequency = (ushort)Math.Clamp((int)(high * 65535f + 0.5f), 0, 65535);
        foreach (var pair in _padSlots)
        {
            if (player >= 0 && pair.Value != player) continue;
            if (!_gamepads.TryGetValue(pair.Key, out var handle)) continue;
            SdlApi.SDL_RumbleGamepad((SdlGamepad*)handle, lowFrequency, highFrequency, (uint)durationMs);
        }
    }

    /// <summary>Stops rumble on one player slot (-1 = every pad).</summary>
    public void Stop(int player) => Rumble(player, 0f, 0f, 0);

    /// <summary>
    /// Captures the mouse (cursor hidden, motion stays in the relative delta
    /// channel) for mouse-look games. Hosts and automation toggle it; the
    /// simulation only ever sees the relative deltas.
    /// </summary>
    public void SetMouseCapture(bool capture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!SdlApi.SDL_SetWindowRelativeMouseMode(_window, capture))
            throw new InvalidOperationException($"SDL_SetWindowRelativeMouseMode failed: {SdlApi.SDL_GetError()}");
    }

    /// <summary>
    /// Enables or disables OS text input (IME popups included) for the text
    /// channel. Hosts and automation toggle it.
    /// </summary>
    public void SetTextInput(bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (enabled) SdlApi.SDL_StartTextInput(_window);
        else SdlApi.SDL_StopTextInput(_window);
    }

    /// <summary>
    /// Queues a synthetic pointer press/release at a logical viewport pixel.
    /// Automation and tests use this to drive touch/pointer input without a
    /// physical device; <see cref="PumpEvents"/> translates it like a real
    /// mouse event (left button).
    /// </summary>
    public void PushPointer(int x, int y, bool down)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var (width, height) = WindowSize();
        SdlEvent sdlEvent = default;
        sdlEvent.button.type = down
            ? SdlEventType.SDL_EVENT_MOUSE_BUTTON_DOWN
            : SdlEventType.SDL_EVENT_MOUSE_BUTTON_UP;
        sdlEvent.button.button = MouseButtonLeft;
        sdlEvent.button.down = down;
        sdlEvent.button.x = width > 0 ? x * width / (float)_options.LogicalWidth : x;
        sdlEvent.button.y = height > 0 ? y * height / (float)_options.LogicalHeight : y;

        if (!SdlApi.SDL_PushEvent(&sdlEvent))
            throw new InvalidOperationException($"SDL_PushEvent failed: {SdlApi.SDL_GetError()}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var handle in _gamepads.Values) SdlApi.SDL_CloseGamepad((SdlGamepad*)handle);
        _gamepads.Clear();
        SdlApi.SDL_DestroyWindow(_window);
        SdlApi.SDL_Quit();
    }
}

/// <summary>
/// SDL3 audio: plays `audio/&lt;cue&gt;.(wav|ogg|mp3)` through one playback
/// stream. Cues decode whole and cache on first use; music streams chunk-wise
/// with bounded memory (docs/audio-gaps-plan.md). Missing files are recorded in
/// <see cref="Misses"/> and skipped (a missing asset must never break the
/// simulation). Headless environments can only verify the pipeline and its
/// failure modes; audible output needs real hardware.
/// </summary>
public sealed unsafe class Sdl3Audio : IAudio, IDisposable
{
    private sealed class AudioSample
    {
        public byte[] Data = Array.Empty<byte>();
        public int SampleRate;
        public int Channels;
    }

    private readonly Dictionary<string, AudioSample> _samples = new(StringComparer.Ordinal);
    private readonly string _assetRoot;
    private SdlAudioStream* _stream;
    private SdlAudioSpec _streamFormat;
    private SdlAudioStream* _musicStream;
    private LoopingPcmStream? _musicSource;
    private byte[] _musicChunk = Array.Empty<byte>();
    private bool _subsystemHeld;
    private bool _disposed;

    /// <param name="assetRoot">Directory holding <c>&lt;cue&gt;.(wav|ogg|mp3)</c> files.</param>
    public Sdl3Audio(string assetRoot = "audio") => _assetRoot = assetRoot;

    public List<string> Played { get; } = new();
    public List<string> Misses { get; } = new();

    /// <summary>Music channel trace: track names and "stop" markers.</summary>
    public List<string> Music { get; } = new();

    public void Play(string cue, float volume = 1f)
    {
        if (string.IsNullOrWhiteSpace(cue))
            throw new ArgumentException("cue name is required", nameof(cue));
        ObjectDisposedException.ThrowIf(_disposed, this);

        Played.Add(cue);

        // The asset check runs before (and independent of) the playback
        // device: a missing asset is recorded even when no audio endpoint
        // exists, so headless environments see the same failure modes.
        var sample = LoadSample(cue);
        if (sample is null) return;
        if (!EnsureStream()) return;

        if (sample.Channels != _streamFormat.channels || sample.SampleRate != _streamFormat.freq)
        {
            var input = InputSpec(sample.SampleRate, sample.Channels);
            SdlApi.SDL_SetAudioStreamFormat(_stream, &input, null);
            _streamFormat = input;
        }

        SdlApi.SDL_SetAudioStreamGain(_stream, volume);
        fixed (byte* data = sample.Data)
        {
            SdlApi.SDL_PutAudioStreamData(_stream, (IntPtr)data, sample.Data.Length);
        }
    }

    public void StopAll()
    {
        if (_disposed) return;
        StopMusic();
        if (_stream is not null) SdlApi.SDL_ClearAudioStream(_stream);
    }

    /// <summary>
    /// Starts or restarts a music track on its own device stream. SDL mixes
    /// streams bound to the same device, so music and sound cues blend. The
    /// track streams chunk-wise from its decoder (bounded memory, see
    /// <see cref="Pump"/>); looping rewinds the decoder at the end for a
    /// seamless bed. Missing tracks are recorded in <see cref="Misses"/> like
    /// cues and never break anything.
    /// </summary>
    public void PlayMusic(string track, float volume = 1f, bool loop = true)
    {
        if (string.IsNullOrWhiteSpace(track))
            throw new ArgumentException("music track is required", nameof(track));
        ObjectDisposedException.ThrowIf(_disposed, this);

        var path = ResolveAsset(track);
        if (path is null)
        {
            Misses.Add(track);
            return;
        }

        IPcmStream source;
        try
        {
            source = AudioLoader.OpenFile(path, track);
        }
        catch (InvalidDataException)
        {
            Misses.Add(track);
            return;
        }

        // The trace records the command regardless of the playback device,
        // like Played/Misses: headless machines see the same trace.
        Music.Add(track);
        _musicSource?.Dispose();
        _musicSource = new LoopingPcmStream(source, loop);
        if (!EnsureMusicStream()) return;

        SdlApi.SDL_ClearAudioStream(_musicStream);
        SdlApi.SDL_SetAudioStreamGain(_musicStream, volume);
        var input = InputSpec(_musicSource.SampleRate, _musicSource.Channels);
        SdlApi.SDL_SetAudioStreamFormat(_musicStream, &input, null);
        var frameBytes = 2 * _musicSource.Channels;
        var chunkFrames = Math.Max(1, _musicSource.SampleRate / 10); // ~100ms per feed
        _musicChunk = new byte[chunkFrames * frameBytes];
        Pump();
    }

    public void StopMusic()
    {
        _musicSource?.Dispose();
        _musicSource = null;
        Music.Add("stop");
        if (_disposed || _musicStream is null) return;
        SdlApi.SDL_ClearAudioStream(_musicStream);
    }

    /// <summary>
    /// Keeps music fed: pulls decoder chunks until the device stream holds a
    /// few chunks of runway. Looping tracks rewind at the end; one-shots stop
    /// feeding once exhausted. Hosts call this once per frame.
    /// </summary>
    public void Pump()
    {
        if (_musicSource is null || _musicStream is null || _disposed) return;
        if (_musicChunk.Length == 0) return;

        const int runwayChunks = 3;
        while (!_musicSource.Finished &&
               SdlApi.SDL_GetAudioStreamQueued(_musicStream) < runwayChunks * _musicChunk.Length)
        {
            var read = _musicSource.Read(_musicChunk);
            if (read <= 0) break;
            fixed (byte* buffer = _musicChunk)
            {
                SdlApi.SDL_PutAudioStreamData(_musicStream, (IntPtr)buffer, read);
            }
        }
    }

    private bool EnsureMusicStream()
    {
        if (_musicStream is not null) return true;
        if (!EnsureStream()) return false;

        SdlAudioSpec spec = new()
        {
            format = SdlAudioFormat.SDL_AUDIO_S16LE,
            channels = 2,
            freq = 44100
        };
        _musicStream = SdlApi.SDL_OpenAudioDeviceStream(
            SdlAudioDeviceDefaultPlayback, &spec, null, IntPtr.Zero);
        if (_musicStream is null) return false;
        SdlApi.SDL_ResumeAudioStreamDevice(_musicStream);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _musicSource?.Dispose();
        _musicSource = null;
        if (_musicStream is not null)
        {
            var musicDevice = SdlApi.SDL_GetAudioStreamDevice(_musicStream);
            SdlApi.SDL_DestroyAudioStream(_musicStream);
            SdlApi.SDL_CloseAudioDevice(musicDevice);
            _musicStream = null;
        }
        if (_stream is not null)
        {
            var device = SdlApi.SDL_GetAudioStreamDevice(_stream);
            SdlApi.SDL_DestroyAudioStream(_stream);
            SdlApi.SDL_CloseAudioDevice(device);
            _stream = null;
        }
        foreach (var sample in _samples.Values)
        {
            sample.Data = Array.Empty<byte>();
        }
        _samples.Clear();
        if (_subsystemHeld)
        {
            _subsystemHeld = false;
            SdlApi.SDL_QuitSubSystem(SdlInitFlags.SDL_INIT_AUDIO);
        }
    }

    private bool EnsureStream()
    {
        if (_stream is not null) return true;

        if (SdlApi.SDL_WasInit(SdlInitFlags.SDL_INIT_AUDIO) == 0)
        {
            if (!SdlApi.SDL_InitSubSystem(SdlInitFlags.SDL_INIT_AUDIO)) return false;
            _subsystemHeld = true;
        }

        SdlAudioSpec spec = new()
        {
            format = SdlAudioFormat.SDL_AUDIO_S16LE,
            channels = 2,
            freq = 44100
        };
        _stream = SdlApi.SDL_OpenAudioDeviceStream(
            SdlAudioDeviceDefaultPlayback, &spec, null, IntPtr.Zero);
        if (_stream is null) return false;

        _streamFormat = spec;
        SdlApi.SDL_ResumeAudioStreamDevice(_stream);
        return true;
    }

    /// <summary>
    /// Cue asset resolution (docs/audio-gaps-plan.md): a name with a supported
    /// extension is used as-is; otherwise extensions are tried in a fixed
    /// order (wav, ogg, mp3) so the same cue name resolves deterministically.
    /// </summary>
    private string? ResolveAsset(string cue)
    {
        var extension = Path.GetExtension(cue).ToLowerInvariant();
        if (Array.IndexOf(AudioLoader.AudioExtensions, extension) >= 0)
        {
            var exact = Path.GetFullPath(Path.Combine(_assetRoot, cue));
            return File.Exists(exact) ? exact : null;
        }

        foreach (var candidate in AudioLoader.AudioExtensions)
        {
            var path = Path.GetFullPath(Path.Combine(_assetRoot, cue + candidate));
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static SdlAudioSpec InputSpec(int sampleRate, int channels) => new()
    {
        format = SdlAudioFormat.SDL_AUDIO_S16LE,
        channels = (byte)channels,
        freq = sampleRate
    };

    private AudioSample? LoadSample(string cue)
    {
        if (_samples.TryGetValue(cue, out var cached)) return cached;

        var path = ResolveAsset(cue);
        if (path is null)
        {
            Misses.Add(cue);
            return null;
        }

        PcmAudio pcm;
        try
        {
            pcm = AudioLoader.LoadFile(path, cue);
        }
        catch (InvalidDataException)
        {
            Misses.Add(cue);
            return null;
        }

        var sample = new AudioSample
        {
            Data = pcm.Samples.ToArray(),
            SampleRate = pcm.SampleRate,
            Channels = pcm.Channels
        };
        _samples[cue] = sample;
        return sample;
    }

    private const SdlAudioDeviceID SdlAudioDeviceDefaultPlayback = unchecked((SdlAudioDeviceID)0xFFFFFFFFu);
}
