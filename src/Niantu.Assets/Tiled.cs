using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>An object from a Tiled object layer (spawn markers, triggers, zones).</summary>
public sealed class TiledObject
{
    public int Id { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    /// <summary>Position and extent in Tiled pixels (Y grows downward, like the engine).</summary>
    public float X { get; init; }
    public float Y { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
}

/// <summary>One tile layer: row-major raw GIDs, 0 = empty.</summary>
public sealed class TiledLayer
{
    public required string Name { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public required int[] Gids { get; init; }

    /// <summary>Per-cell Tiled flip flags packed as H=1, V=2, D=4 (diagonal).</summary>
    public required byte[] Flags { get; init; }
}

/// <summary>The single tileset of a loaded map (thin scope: one tileset per map).</summary>
public sealed class TiledTileset
{
    public required string Name { get; init; }
    public int FirstGid { get; init; }
    public int Columns { get; init; }
    public int TileCount { get; init; }
    public float TileWidth { get; init; }
    public float TileHeight { get; init; }
    public float Margin { get; init; }
    public float Spacing { get; init; }
    /// <summary>Tileset image path as written in the file; host code loads it as a texture.</summary>
    public required string ImageSource { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
}

/// <summary>
/// A parsed Tiled map (thin scope, see <see cref="Parse"/>): orthogonal, square
/// tiles, one tileset, finite grid. The parser is host-side asset pipeline like
/// TextureLoader -- the result converts into simulation state (TilemapData via
/// <see cref="ToTileBytes"/>) and render metadata (<see cref="BuildAtlas"/>,
/// <see cref="ToTileOrientations"/>) in the caller.
/// </summary>
public sealed class TiledMap
{
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>World units per tile (Tiled tilewidth; square tiles only).</summary>
    public float TileSize { get; init; }

    public required TiledTileset Tileset { get; init; }
    public required IReadOnlyList<TiledLayer> Layers { get; init; }
    public required IReadOnlyList<TiledObject> Objects { get; init; }

    /// <summary>
    /// The chosen tile layer as TilemapData byte values: 0 = empty, otherwise
    /// local tile id + 1 (so TilemapData's "nonzero = solid" collision
    /// semantics work unchanged and the renderer maps value - 1 through the
    /// atlas). layerName null selects the first tile layer.
    /// </summary>
    public byte[] ToTileBytes(string? layerName = null)
    {
        var layer = FindLayer(layerName);
        var values = new byte[layer.Gids.Length];
        for (var i = 0; i < layer.Gids.Length; i++)
        {
            var gid = layer.Gids[i];
            if (gid == 0) continue;
            var local = gid - Tileset.FirstGid;
            if (local < 0 || local > 254)
                throw new InvalidDataException(
                    $"tile gid {gid} maps to local id {local}, outside 0..254; " +
                    "TilemapData values are bytes (split the tileset or use fewer tiles)");
            values[i] = (byte)(local + 1);
        }
        return values;
    }

    /// <summary>The atlas metadata for the tileset under a texture name the host registered.</summary>
    public TilesetAtlas BuildAtlas(string textureName) =>
        new(textureName, Tileset.Columns, Tileset.TileWidth, Tileset.TileHeight, Tileset.Margin, Tileset.Spacing);

    /// <summary>
    /// The chosen tile layer's per-cell render orientation from Tiled's flip
    /// flags (per the TMX format: diagonal flip first, then horizontal and
    /// vertical). Pair it with <see cref="BuildAtlas"/> so flipped tiles render
    /// the way Tiled shows them. layerName null selects the first tile layer.
    /// </summary>
    public TileOrientations ToTileOrientations(string? layerName = null)
    {
        var layer = FindLayer(layerName);
        var orientations = new TileOrientations(Width, Height);
        for (var i = 0; i < layer.Flags.Length; i++)
        {
            var flags = layer.Flags[i];
            if (flags == 0) continue;
            var (quarters, flipX, flipY) = OrientFor(flags);
            orientations.Set(i % Width, i / Width, quarters, flipX, flipY);
        }
        return orientations;
    }

    /// <summary>
    /// Tiled flip flags (packed H=1, V=2, D=4) to quarter turns clockwise plus
    /// axis flips for the "flip first, then rotate" draw convention:
    /// H mirrors left-right, V mirrors top-bottom, H+V turns 180°, and the
    /// diagonal flag contributes a 90/270° turn (transpose = 270° + flip).
    /// </summary>
    internal static (int Quarters, bool FlipX, bool FlipY) OrientFor(byte flags) => flags switch
    {
        0b001 => (0, true, false),   // H: mirror left-right
        0b010 => (0, false, true),   // V: mirror top-bottom
        0b011 => (2, false, false),  // H+V: 180°
        0b100 => (3, true, false),   // D: transpose
        0b101 => (1, false, false),  // D+H: 90°
        0b110 => (3, false, false),  // D+V: 270°
        0b111 => (1, true, false),   // D+H+V: 90° + flip
        _ => (0, false, false)
    };

    private TiledLayer FindLayer(string? layerName)
    {
        if (layerName is null) return Layers[0];
        foreach (var layer in Layers)
        {
            if (layer.Name == layerName) return layer;
        }
        throw new InvalidDataException(
            $"no tile layer named '{layerName}'; known layers: {string.Join(", ", Layers.Select(l => l.Name))}");
    }

    /// <summary>Loads a .tmx file; external .tsx tilesets resolve relative to it.</summary>
    public static TiledMap Load(string path)
    {
        var full = Path.GetFullPath(path);
        return Parse(File.ReadAllText(full), Path.GetDirectoryName(full));
    }

    /// <summary>
    /// Parses .tmx XML. Thin scope, all violations rejected with a clear
    /// message: orthogonal maps, square tiles, finite grid, exactly one
    /// tileset (inline or one external .tsx), layer data as CSV or base64
    /// (uncompressed, zlib or gzip). Tile flip flags parse into per-cell
    /// orientations (see <see cref="ToTileOrientations"/>); the rotated-hex
    /// flag is rejected.
    /// </summary>
    public static TiledMap Parse(string xml, string? baseDir = null)
    {
        var doc = XDocument.Parse(xml);
        var map = doc.Root ?? throw new InvalidDataException("tmx has no <map> root");
        if (map.Name.LocalName != "map")
            throw new InvalidDataException($"expected <map> root, found <{map.Name.LocalName}>");

        var orientation = Attr(map, "orientation");
        if (orientation != "orthogonal")
            throw new InvalidDataException(
                $"map orientation '{orientation}' is not supported; export orthogonal maps only");
        if (Attr(map, "infinite") == "1")
            throw new InvalidDataException("infinite Tiled maps are not supported; export a finite map");

        var width = IntAttr(map, "width", "map");
        var height = IntAttr(map, "height", "map");
        var tileWidth = IntAttr(map, "tilewidth", "map");
        var tileHeight = IntAttr(map, "tileheight", "map");
        if (tileWidth != tileHeight)
            throw new InvalidDataException(
                $"only square tiles are supported; map tiles are {tileWidth}x{tileHeight}");

        var tilesets = map.Elements("tileset").ToList();
        if (tilesets.Count == 0)
            throw new InvalidDataException("map has no <tileset>");
        if (tilesets.Count > 1)
            throw new InvalidDataException(
                $"map has {tilesets.Count} tilesets; thin scope supports exactly one");
        var tileset = ParseTileset(tilesets[0], baseDir, tileWidth);

        var layers = new List<TiledLayer>();
        foreach (var layer in map.Elements("layer"))
        {
            var name = Attr(layer, "name") ?? "";
            var layerWidth = IntAttr(layer, "width", "layer");
            var layerHeight = IntAttr(layer, "height", "layer");
            if (layerWidth != width || layerHeight != height)
                throw new InvalidDataException(
                    $"layer '{name}' is {layerWidth}x{layerHeight}, map is {width}x{height}");
            var data = layer.Element("data")
                ?? throw new InvalidDataException($"layer '{name}' has no <data>");
            var (gids, flags) = ParseLayerData(data, name, layerWidth * layerHeight);
            layers.Add(new TiledLayer
            {
                Name = name,
                Width = layerWidth,
                Height = layerHeight,
                Gids = gids,
                Flags = flags
            });
        }
        if (layers.Count == 0)
            throw new InvalidDataException("map has no <layer> tile layers");

        var objects = new List<TiledObject>();
        foreach (var group in map.Elements("objectgroup"))
        foreach (var obj in group.Elements("object"))
        {
            objects.Add(new TiledObject
            {
                Id = (int)LongAttr(obj, "id", "object"),
                Name = Attr(obj, "name") ?? "",
                Type = Attr(obj, "type") ?? Attr(obj, "class") ?? "",
                X = FloatAttr(obj, "x"),
                Y = FloatAttr(obj, "y"),
                Width = FloatAttr(obj, "width"),
                Height = FloatAttr(obj, "height")
            });
        }

        return new TiledMap
        {
            Width = width,
            Height = height,
            TileSize = tileWidth,
            Tileset = tileset,
            Layers = layers,
            Objects = objects
        };
    }

    private static TiledTileset ParseTileset(XElement element, string? baseDir, int mapTileSize)
    {
        var firstGid = IntAttr(element, "firstgid", "tileset");

        // External .tsx tilesets replace the element's own content.
        var source = Attr(element, "source");
        if (source is not null)
        {
            if (baseDir is null)
                throw new InvalidDataException(
                    $"external tileset '{source}' needs a base directory; use TiledMap.Load or pass baseDir");
            var tsxPath = Path.Combine(baseDir, source);
            var tsx = XDocument.Parse(File.ReadAllText(tsxPath)).Root
                ?? throw new InvalidDataException($"tileset file '{source}' has no root element");
            if (tsx.Name.LocalName != "tileset")
                throw new InvalidDataException($"tileset file '{source}' has no <tileset> root");
            element = tsx;
        }

        var tileWidth = IntAttr(element, "tilewidth", "tileset");
        var tileHeight = IntAttr(element, "tileheight", "tileset");
        if (tileWidth != tileHeight)
            throw new InvalidDataException(
                $"only square tiles are supported; tileset tiles are {tileWidth}x{tileHeight}");
        if (tileWidth != mapTileSize)
            throw new InvalidDataException(
                $"tileset tiles are {tileWidth}px but the map grid is {mapTileSize}px; " +
                "thin scope requires matching tile size");

        var image = element.Element("image")
            ?? throw new InvalidDataException("tileset has no <image>; image collection tilesets are not supported");
        var imageSource = Attr(image, "source")
            ?? throw new InvalidDataException("tileset <image> has no source attribute");
        var imageWidth = IntAttr(image, "width", "image");
        var imageHeight = IntAttr(image, "height", "image");

        var margin = OptionalIntAttr(element, "margin");
        var spacing = OptionalIntAttr(element, "spacing");
        var columns = OptionalIntAttr(element, "columns");
        if (columns <= 0)
            columns = (imageWidth - 2 * margin + spacing) / (tileWidth + spacing);
        if (columns <= 0)
            throw new InvalidDataException("tileset columns could not be determined from the image size");
        var tileCount = OptionalIntAttr(element, "tilecount");
        if (tileCount <= 0)
            tileCount = columns * ((imageHeight - 2 * margin + spacing) / (tileHeight + spacing));

        return new TiledTileset
        {
            Name = Attr(element, "name") ?? "",
            FirstGid = firstGid,
            Columns = columns,
            TileCount = tileCount,
            TileWidth = tileWidth,
            TileHeight = tileHeight,
            Margin = margin,
            Spacing = spacing,
            ImageSource = imageSource,
            ImageWidth = imageWidth,
            ImageHeight = imageHeight
        };
    }

    private static (int[] Gids, byte[] Flags) ParseLayerData(XElement data, string layerName, int expectedCells)
    {
        var encoding = Attr(data, "encoding");
        var content = data.Value;
        if (encoding is "csv" or null)
        {
            var cells = new List<uint>();
            foreach (var token in content.Split(','))
            {
                var trimmed = token.Trim();
                if (trimmed.Length == 0) continue;
                if (!uint.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var raw))
                    throw new InvalidDataException(
                        $"layer '{layerName}' has a non-numeric CSV cell '{trimmed}'");
                cells.Add(raw);
            }
            return FinishCells(cells, layerName, expectedCells);
        }

        if (encoding != "base64")
            throw new InvalidDataException(
                $"layer '{layerName}' encoding '{encoding}' is not supported; use csv or base64");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(
                new string(content.Where(c => !char.IsWhiteSpace(c)).ToArray()));
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"layer '{layerName}' has invalid base64 data: {exception.Message}");
        }

        var compression = Attr(data, "compression");
        bytes = compression switch
        {
            null => bytes,
            "zlib" => Decompress(bytes, zlib: true, layerName),
            "gzip" => Decompress(bytes, zlib: false, layerName),
            _ => throw new InvalidDataException(
                $"layer '{layerName}' compression '{compression}' is not supported; use zlib or gzip")
        };

        if (bytes.Length != expectedCells * 4)
            throw new InvalidDataException(
                $"layer '{layerName}' decoded to {bytes.Length} bytes, expected {expectedCells * 4}");

        var rawCells = new List<uint>(expectedCells);
        for (var i = 0; i < expectedCells; i++)
            rawCells.Add(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4, 4)));
        return FinishCells(rawCells, layerName, expectedCells);
    }

    private static (int[] Gids, byte[] Flags) FinishCells(List<uint> rawCells, string layerName, int expectedCells)
    {
        if (rawCells.Count != expectedCells)
            throw new InvalidDataException(
                $"layer '{layerName}' has {rawCells.Count} cells, expected {expectedCells}");

        var gids = new int[expectedCells];
        var flags = new byte[expectedCells];
        for (var i = 0; i < expectedCells; i++)
        {
            var raw = rawCells[i];
            if ((raw & 0x10000000u) != 0)
                throw new InvalidDataException(
                    $"layer '{layerName}' cell {i} carries the rotated-hexagonal tile flag " +
                    $"(raw gid {raw}); only hexagonal maps use it -- clear it in Tiled");
            // TMX flip flags: 0x80000000 horizontal, 0x40000000 vertical,
            // 0x20000000 diagonal. Packed here as H=1, V=2, D=4.
            flags[i] = (byte)(
                ((raw & 0x80000000u) != 0 ? 1 : 0) |
                ((raw & 0x40000000u) != 0 ? 2 : 0) |
                ((raw & 0x20000000u) != 0 ? 4 : 0));
            gids[i] = (int)(raw & 0x0FFFFFFFu);
        }
        return (gids, flags);
    }

    private static byte[] Decompress(byte[] bytes, bool zlib, string layerName)
    {
        try
        {
            using var input = new MemoryStream(bytes);
            using Stream decompressor = zlib
                ? new ZLibStream(input, CompressionMode.Decompress)
                : new GZipStream(input, CompressionMode.Decompress);
            var output = new MemoryStream();
            decompressor.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException(
                $"layer '{layerName}' {CompressionName(zlib)} data is corrupt: {exception.Message}");
        }
    }

    private static string CompressionName(bool zlib) => zlib ? "zlib" : "gzip";

    private static string? Attr(XElement element, string name) => element.Attribute(name)?.Value;

    private static int IntAttr(XElement element, string name, string owner)
    {
        var value = Attr(element, name);
        if (value is null || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            throw new InvalidDataException(
                $"<{owner}> is missing a valid '{name}' attribute (got '{value}')");
        return parsed;
    }

    private static long LongAttr(XElement element, string name, string owner)
    {
        var value = Attr(element, name);
        if (value is null || !long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            throw new InvalidDataException(
                $"<{owner}> is missing a valid '{name}' attribute (got '{value}')");
        return parsed;
    }

    private static float FloatAttr(XElement element, string name)
    {
        var value = Attr(element, name);
        return value is not null &&
               float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0f;
    }

    private static int OptionalIntAttr(XElement element, string name)
    {
        var value = Attr(element, name);
        return value is not null &&
               int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }
}
