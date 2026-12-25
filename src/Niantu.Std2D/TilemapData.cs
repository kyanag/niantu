using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// Tile grid held as a world resource (its size is dynamic, so it is not a
/// component). Tile value 0 is empty, anything else is solid. The whole grid
/// is snapshot state: mutations (doors, destructibles) replay deterministically.
/// </summary>
public sealed class TilemapData
{
    private readonly byte[] _tiles;

    public TilemapData(int width, int height, float tileSize, byte[]? tiles = null)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "tilemap dimensions must be positive");
        if (float.IsNaN(tileSize) || tileSize <= 0f)
            throw new ArgumentOutOfRangeException(nameof(tileSize), "tile size must be > 0");
        if (tiles is not null && tiles.Length != width * height)
            throw new ArgumentException($"tiles array must have {width * height} entries", nameof(tiles));

        Width = width;
        Height = height;
        TileSize = tileSize;
        _tiles = tiles ?? new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public float TileSize { get; }

    public byte TileAt(int tileX, int tileY) =>
        tileX < 0 || tileY < 0 || tileX >= Width || tileY >= Height ? (byte)0 : _tiles[tileY * Width + tileX];

    public void SetTile(int tileX, int tileY, byte value)
    {
        if (tileX < 0 || tileY < 0 || tileX >= Width || tileY >= Height)
            throw new ArgumentOutOfRangeException(nameof(tileX), $"tile {tileX},{tileY} is outside the {Width}x{Height} tilemap");
        _tiles[tileY * Width + tileX] = value;
    }

    public bool SolidAt(int tileX, int tileY) => TileAt(tileX, tileY) != 0;

    public bool SolidAtWorld(float x, float y) =>
        SolidAt((int)MathF.Floor(x / TileSize), (int)MathF.Floor(y / TileSize));

    public RectF TileRect(int tileX, int tileY) =>
        new(tileX * TileSize, tileY * TileSize, TileSize, TileSize);

    /// <summary>
    /// Every tile coordinate the rect touches (including empty and out-of-bounds
    /// ones). Half-open like AabbAabb: a rect whose right/bottom edge lands
    /// exactly on a tile boundary does not touch the next tile. The bounds are
    /// computed by exact boundary arithmetic — a subtract-epsilon nudge is lost
    /// to float32 rounding at coordinates beyond ~64 and turns edge touches
    /// into false hits (caught by examples/map-switch).
    /// </summary>
    public IEnumerable<(int X, int Y)> OverlappingTiles(RectF bounds)
    {
        if (bounds.Right <= bounds.X || bounds.Bottom <= bounds.Y)
            yield break;

        var minX = (int)MathF.Floor(bounds.X / TileSize);
        var minY = (int)MathF.Floor(bounds.Y / TileSize);
        var maxX = (int)MathF.Ceiling(bounds.Right / TileSize) - 1;
        var maxY = (int)MathF.Ceiling(bounds.Bottom / TileSize) - 1;

        for (var tileY = minY; tileY <= maxY; tileY++)
        {
            for (var tileX = minX; tileX <= maxX; tileX++)
            {
                yield return (tileX, tileY);
            }
        }
    }

    /// <summary>Row-major tile copy (canonical snapshot form uses the same order).</summary>
    public byte[] ToArray() => (byte[])_tiles.Clone();

    public static TilemapCodec Codec { get; } = new();
}

/// <summary>Canonical JSON codec for the tilemap resource.</summary>
public sealed class TilemapCodec : IResourceCodec<TilemapData>
{
    public void Write(Utf8JsonWriter writer, TilemapData value)
    {
        writer.WriteStartObject();
        writer.WriteNumber("Width", value.Width);
        writer.WriteNumber("Height", value.Height);
        writer.WriteNumber("TileSize", value.TileSize);
        writer.WritePropertyName("Tiles");
        writer.WriteStartArray();
        foreach (var tile in value.ToArray()) writer.WriteNumberValue(tile);
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public TilemapData Read(JsonElement element)
    {
        var width = element.GetProperty("Width").GetInt32();
        var height = element.GetProperty("Height").GetInt32();
        var tileSize = element.GetProperty("TileSize").GetSingle();
        var tiles = new byte[width * height];
        var index = 0;
        foreach (var tile in element.GetProperty("Tiles").EnumerateArray())
        {
            tiles[index++] = tile.GetByte();
        }
        return new TilemapData(width, height, tileSize, tiles);
    }
}
