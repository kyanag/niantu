namespace Niantu.Core;

/// <summary>
/// Simulation math lives here on purpose. Keeping it in one place makes a later
/// switch to fixed-point / deterministic implementations possible.
/// </summary>
public static class SimMath
{
    public static float Clamp(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;

    public static int Clamp(int value, int min, int max) =>
        value < min ? min : value > max ? max : value;

    public static float Abs(float value) => value < 0 ? -value : value;

    public static float Sign(float value) => value < 0 ? -1f : value > 0 ? 1f : 0f;

    public static int Sign(int value) => value < 0 ? -1 : value > 0 ? 1 : 0;
}
