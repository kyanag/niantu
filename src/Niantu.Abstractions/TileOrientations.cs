namespace Niantu.Abstractions;

/// <summary>Quarter turns clockwise plus axis flips for one tile cell.</summary>
public readonly record struct TileOrientation(int Quarters, bool FlipX, bool FlipY)
{
    /// <summary>Clockwise degrees for the draw command.</summary>
    public float Degrees => Quarters * 90f;
}

/// <summary>
/// Per-cell render orientation for a tilemap: quarter turns clockwise plus
/// axis flips -- the full dihedral set, enough for Tiled's flipped tiles.
/// Render-side only like <see cref="TilesetAtlas"/>: collision and simulation
/// see plain tile values, orientations never enter snapshots. Packed per cell
/// as quarters | flipX&lt;&lt;2 | flipY&lt;&lt;3.
/// </summary>
public sealed class TileOrientations
{
    private readonly byte[] _packed;

    public TileOrientations(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "orientation grid dimensions must be positive");
        Width = width;
        Height = height;
        _packed = new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Sets one cell's orientation (quarters: 0..3 clockwise).</summary>
    public void Set(int x, int y, int quarters, bool flipX, bool flipY)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            throw new ArgumentOutOfRangeException(nameof(x), $"orientation cell {x},{y} is outside the {Width}x{Height} grid");
        if (quarters < 0 || quarters > 3)
            throw new ArgumentOutOfRangeException(nameof(quarters), "quarter turns must be 0..3");
        _packed[y * Width + x] = (byte)(quarters | (flipX ? 4 : 0) | (flipY ? 8 : 0));
    }

    /// <summary>One cell's orientation; cells never set report identity.</summary>
    public TileOrientation At(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return default;
        var packed = _packed[y * Width + x];
        return new TileOrientation(packed & 3, (packed & 4) != 0, (packed & 8) != 0);
    }
}
