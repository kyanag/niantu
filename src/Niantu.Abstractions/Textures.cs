namespace Niantu.Abstractions;

/// <summary>
/// One RGBA texture asset (0xRRGGBBAA words, row-major). Textures are host
/// content like draw lists: they never enter snapshots or the state hash.
/// </summary>
public sealed class TextureData
{
    private readonly uint[] _pixels;

    public TextureData(string name, int width, int height, uint[] pixels)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("texture name is required", nameof(name));
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "texture dimensions must be positive");
        if (pixels is null || pixels.Length != width * height)
            throw new ArgumentException($"pixels must have {width * height} entries", nameof(pixels));

        Name = name;
        Width = width;
        Height = height;
        _pixels = pixels;
    }

    public string Name { get; }
    public int Width { get; }
    public int Height { get; }

    public uint Pixel(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height ? 0u : _pixels[y * Width + x];

    public ReadOnlySpan<uint> Pixels => _pixels;

    /// <summary>Copies the pixel data (for GPU upload paths).</summary>
    public void CopyTo(Span<uint> destination) => _pixels.CopyTo(destination);
}

/// <summary>
/// Loaded texture assets by name. Both renderers sample through the same
/// nearest-neighbor rule (pixel centres), so textured frames stay pixel
/// identical across backends for integer-aligned geometry.
/// </summary>
public sealed class TextureStore
{
    private readonly Dictionary<string, TextureData> _textures = new(StringComparer.Ordinal);

    public void Register(TextureData texture)
    {
        if (texture is null) throw new ArgumentNullException(nameof(texture));
        _textures[texture.Name] = texture;
    }

    public bool Contains(string name) => _textures.ContainsKey(name);

    public TextureData? TryGet(string name) =>
        _textures.TryGetValue(name, out var texture) ? texture : null;

    public IReadOnlyCollection<string> Names => _textures.Keys;

}
