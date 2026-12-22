namespace Niantu.Input;

/// <summary>One device-agnostic action state change.</summary>
public readonly record struct InputTransition(string Action, bool Down);

/// <summary>Pointer state sample (logical viewport pixels; the pointer channel).</summary>
public readonly record struct PointerSample(int X, int Y, bool Down);
