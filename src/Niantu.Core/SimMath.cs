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

    /// <summary>
    /// Deterministic sine of an angle in degrees (Y-down screen convention:
    /// positive angles rotate clockwise). Uses only the allowed math surface
    /// (+ - * /, float remainder), never the platform libm, so results are
    /// bit-identical across platforms -- this is the deterministic
    /// transcendental the math contract sanctions. Accuracy is ~6e-8, far
    /// beyond pixel precision.
    /// </summary>
    public static float SinDegrees(float degrees)
    {
        var d = degrees % 360f;
        if (d < 0f) d += 360f;
        if (d <= 90f) return SinQuarter(d);
        if (d <= 180f) return SinQuarter(180f - d);
        if (d <= 270f) return -SinQuarter(d - 180f);
        return -SinQuarter(360f - d);
    }

    /// <summary>Deterministic cosine of an angle in degrees (see <see cref="SinDegrees"/>).</summary>
    public static float CosDegrees(float degrees) => SinDegrees(degrees + 90f);

    /// <summary>Taylor sine on [0, 90] degrees through x^11 (error ~6e-8).</summary>
    private static float SinQuarter(float degrees)
    {
        // π/180 as a correctly rounded float literal: no compiler or libm
        // involved in the constant.
        const float degreesToRadians = 0.017453292519943295f;
        var r = degrees * degreesToRadians;
        var t = r * r;
        return r * (1f + t * (-(1f / 6f) + t * (1f / 120f + t * (-(1f / 5040f) + t * (1f / 362880f + t * -(1f / 39916800f))))));
    }
}
