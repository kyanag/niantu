using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// Ordered stack of tile layers held as a world resource (multi-layer
/// composition, docs/engine-gaps-plan.md slice 1). Every layer is a
/// <see cref="TilemapData"/> grid (0 = empty, otherwise local tile id + 1)
/// with its own collision toggle: the composite collision answer is the OR of
/// the layers that collide. One layer with collision on reproduces
/// <see cref="TilemapData"/> semantics exactly. The whole stack is snapshot
/// state: mutations (doors, destructibles) replay deterministically.
/// </summary>
public sealed class TilemapLayers
{
    private readonly TilemapData[] _layers;
    private readonly bool[] _collides;

    /// <summary>Empty stack of <paramref name="layerCount"/> layers; collision starts on per layer.</summary>
    public TilemapLayers(int width, int height, float tileSize, int layerCount)
    {
        if (layerCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(layerCount), "layer count must be positive");

        _layers = new TilemapData[layerCount];
        for (var i = 0; i < layerCount; i++)
            _layers[i] = new TilemapData(width, height, tileSize);
        _collides = new bool[layerCount];
        Array.Fill(_collides, true);
    }

    /// <summary>
    /// Stack over existing same-shaped grids (copied, not aliased). The
    /// optional collision flags default to on per layer.
    /// </summary>
    public TilemapLayers(IReadOnlyList<TilemapData> layers, IReadOnlyList<bool>? collides = null)
    {
        if (layers is null || layers.Count == 0)
            throw new ArgumentException("at least one layer is required", nameof(layers));
        if (collides is not null && collides.Count != layers.Count)
            throw new ArgumentException($"collides must have {layers.Count} entries", nameof(collides));

        var width = layers[0].Width;
        var height = layers[0].Height;
        var tileSize = layers[0].TileSize;
        _layers = new TilemapData[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (layer.Width != width || layer.Height != height || layer.TileSize != tileSize)
                throw new ArgumentException(
                    $"layer {i} is {layer.Width}x{layer.Height}@{layer.TileSize}, expected {width}x{height}@{tileSize}",
                    nameof(layers));
            _layers[i] = new TilemapData(width, height, tileSize, layer.ToArray());
        }

        _collides = new bool[layers.Count];
        for (var i = 0; i < layers.Count; i++)
            _collides[i] = collides is null || collides[i];
    }

    public int Width => _layers[0].Width;
    public int Height => _layers[0].Height;
    public float TileSize => _layers[0].TileSize;
    public int LayerCount => _layers.Length;

    /// <summary>The live grid of one layer (same mutation semantics as <see cref="TilemapData"/>).</summary>
    public TilemapData Layer(int layer) => _layers[LayerIndex(layer)];

    private int LayerIndex(int layer)
    {
        if (layer < 0 || layer >= _layers.Length)
            throw new ArgumentOutOfRangeException(nameof(layer), $"layer {layer} is outside 0..{_layers.Length - 1}");
        return layer;
    }

    /// <summary>Whether this layer contributes to the composite collision answer.</summary>
    public bool UsesCollision(int layer) => _collides[LayerIndex(layer)];

    public void SetCollision(int layer, bool enabled) => _collides[LayerIndex(layer)] = enabled;

    public byte TileAt(int layer, int x, int y) => Layer(layer).TileAt(x, y);

    public void SetTile(int layer, int x, int y, byte value) => Layer(layer).SetTile(x, y, value);

    /// <summary>Composite solid: any colliding layer has a non-zero tile here.</summary>
    public bool SolidAt(int x, int y)
    {
        for (var i = 0; i < _layers.Length; i++)
        {
            if (_collides[i] && _layers[i].SolidAt(x, y)) return true;
        }
        return false;
    }

    public bool SolidAtWorld(float x, float y)
    {
        var tileSize = TileSize;
        return SolidAt((int)MathF.Floor(x / tileSize), (int)MathF.Floor(y / tileSize));
    }

    public RectF TileRect(int x, int y) => _layers[0].TileRect(x, y);

    /// <summary>Every tile coordinate the rect touches (geometry is shared by all layers).</summary>
    public IEnumerable<(int X, int Y)> OverlappingTiles(RectF bounds) => _layers[0].OverlappingTiles(bounds);

    public static TilemapLayersCodec Codec { get; } = new();
}

/// <summary>Canonical JSON codec for the multi-layer tilemap resource.</summary>
public sealed class TilemapLayersCodec : IResourceCodec<TilemapLayers>
{
    public void Write(Utf8JsonWriter writer, TilemapLayers value)
    {
        writer.WriteStartObject();
        writer.WriteNumber("Width", value.Width);
        writer.WriteNumber("Height", value.Height);
        writer.WriteNumber("TileSize", value.TileSize);
        writer.WritePropertyName("Layers");
        writer.WriteStartArray();
        for (var layer = 0; layer < value.LayerCount; layer++)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Tiles");
            writer.WriteStartArray();
            foreach (var tile in value.Layer(layer).ToArray()) writer.WriteNumberValue(tile);
            writer.WriteEndArray();
            writer.WriteBoolean("Collision", value.UsesCollision(layer));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public TilemapLayers Read(JsonElement element)
    {
        var width = element.GetProperty("Width").GetInt32();
        var height = element.GetProperty("Height").GetInt32();
        var tileSize = element.GetProperty("TileSize").GetSingle();
        var layerElements = element.GetProperty("Layers").EnumerateArray().ToList();
        if (layerElements.Count == 0)
            throw new InvalidDataException("tilemap stack needs at least one layer");

        var layers = new List<TilemapData>(layerElements.Count);
        var collides = new List<bool>(layerElements.Count);
        foreach (var layerElement in layerElements)
        {
            var tiles = new byte[width * height];
            var index = 0;
            foreach (var tile in layerElement.GetProperty("Tiles").EnumerateArray())
            {
                tiles[index++] = tile.GetByte();
            }
            layers.Add(new TilemapData(width, height, tileSize, tiles));
            collides.Add(layerElement.GetProperty("Collision").GetBoolean());
        }
        return new TilemapLayers(layers, collides);
    }
}
