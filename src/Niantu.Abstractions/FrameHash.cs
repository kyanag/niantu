namespace Niantu.Abstractions;

/// <summary>
/// Stable 16-hex FNV-1a hash of rendered RGBA pixels (one hash per frame).
/// Lets agents and tests compare rendered frames without diffing PNG bytes.
/// Pixel words are hashed as R,G,B,A bytes; endianness is fixed by the
/// explicit byte order.
/// </summary>
public static class FrameHash
{
    private const ulong OffsetBasis = 14695981039346656037;
    private const ulong Prime = 1099511628211;

    public static string Compute(ReadOnlySpan<uint> pixels)
    {
        var hash = OffsetBasis;
        Span<byte> bytes = stackalloc byte[4];
        foreach (var pixel in pixels)
        {
            bytes[0] = (byte)(pixel >> 24);
            bytes[1] = (byte)(pixel >> 16);
            bytes[2] = (byte)(pixel >> 8);
            bytes[3] = (byte)pixel;
            foreach (var value in bytes)
            {
                hash ^= value;
                hash *= Prime;
            }
        }

        return hash.ToString("x16");
    }
}
