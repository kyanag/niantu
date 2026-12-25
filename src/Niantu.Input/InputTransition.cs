namespace Niantu.Input;

/// <summary>One device-agnostic action state change. Player is the input slot
/// (0 = shared keyboard/mouse/touch, 1..7 = gamepads); it stays 0 for the
/// shared slot so single-player streams keep their exact shape. Echo marks a
/// key repeat: no state change, just the per-tick echo edge.</summary>
public readonly record struct InputTransition(string Action, bool Down, int Player = 0, bool Echo = false);

/// <summary>Pointer state sample (logical viewport pixels; the pointer channel).</summary>
public readonly record struct PointerSample(int X, int Y, bool Down);

/// <summary>One touch point change from a device pump (press/motion/lift).</summary>
public readonly record struct TouchChange(int Id, int X, int Y, byte Pressure, bool Down);
