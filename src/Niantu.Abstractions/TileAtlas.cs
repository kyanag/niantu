namespace Niantu.Abstractions;

/// <summary>
/// Where each tile of a tilemap lives inside one atlas texture (a Tiled
/// tileset image, or any grid layout). Pure render-side metadata like
/// <see cref="TextureStore"/>: host code builds it when loading a map, the
/// frame extractor turns it into source rects for tile draw commands.
/// Local tile ids are zero-based (Tiled gid minus firstgid).
/// </summary>
public sealed class TilesetAtlas
{
    public TilesetAtlas(
        string texture,
        int columns,
        float tileWidth,
        float tileHeight,
        float margin = 0f,
        float spacing = 0f)
    {
        if (string.IsNullOrWhiteSpace(texture))
            throw new ArgumentException("atlas texture name is required", nameof(texture));
        if (columns <= 0)
            throw new ArgumentOutOfRangeException(nameof(columns), "atlas columns must be positive");
        if (tileWidth <= 0f || tileHeight <= 0f)
            throw new ArgumentOutOfRangeException(nameof(tileWidth), "atlas tile size must be > 0");
        if (margin < 0f || spacing < 0f)
            throw new ArgumentOutOfRangeException(nameof(margin), "atlas margin/spacing must be >= 0");

        Texture = texture;
        Columns = columns;
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        Margin = margin;
        Spacing = spacing;
    }

    /// <summary>Texture name as registered in the <see cref="TextureStore"/>.</summary>
    public string Texture { get; }

    /// <summary>Tiles per atlas row.</summary>
    public int Columns { get; }

    public float TileWidth { get; }
    public float TileHeight { get; }
    public float Margin { get; }
    public float Spacing { get; }

    /// <summary>Source rect of a zero-based local tile id (row-major atlas grid).</summary>
    public RectF SourceRect(int localId)
    {
        if (localId < 0)
            throw new ArgumentOutOfRangeException(nameof(localId), "local tile id must be >= 0");
        var column = localId % Columns;
        var row = localId / Columns;
        return new RectF(
            Margin + column * (TileWidth + Spacing),
            Margin + row * (TileHeight + Spacing),
            TileWidth,
            TileHeight);
    }
}
