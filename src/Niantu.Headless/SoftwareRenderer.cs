using System.Buffers.Binary;
using System.IO.Compression;
using Niantu.Abstractions;

namespace Niantu.Headless;

/// <summary>
/// Deterministic CPU renderer for the same immutable DrawList the SDL3 renderer
/// consumes. It produces RGBA pixels and an entity-id buffer (for `what-at`).
/// </summary>
public sealed class SoftwareRenderer : IRenderer
{
    private const uint BackgroundColor = 0x0B1020FF;

    private int _width;
    private int _height;
    private readonly TextureStore? _textures;
    private uint[] _pixels = Array.Empty<uint>();
    private int[] _ids = Array.Empty<int>();
    private string?[] _names = Array.Empty<string?>();

    public SoftwareRenderer(int width = 320, int height = 180, TextureStore? textures = null)
    {
        Resize(width, height);
        _textures = textures;
    }

    public int Width => _width;
    public int Height => _height;
    public ReadOnlySpan<uint> Pixels => _pixels;
    public ReadOnlySpan<int> EntityIds => _ids;

    /// <summary>Diagnostics of the last Submit (timing is informational).</summary>
    public RenderStats LastStats { get; private set; }

    public readonly record struct PixelHit(int EntityId, string? EntityName);

    public void Submit(DrawList frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0)
            throw new ArgumentException("draw list dimensions must be positive", nameof(frame));

        if (frame.Width != _width || frame.Height != _height)
            Resize(frame.Width, frame.Height);

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        Clear();

        var textured = 0;
        var drawCalls = 0;
        foreach (var command in frame.Commands)
        {
            Rasterize(command);
            drawCalls++;
            if (command.Textured) textured++;
        }

        // Text labels expand through the shared bitmap font, so glyph pixels
        // are identical across renderers and hit-test like any other entity.
        var glyphRects = 0;
        foreach (var text in frame.Texts)
        {
            var rects = new List<RectF>();
            BitmapFont.FillRects(text.Text, text.Bounds.X, text.Bounds.Y, text.Scale, rects);
            glyphRects += rects.Count;
            drawCalls += rects.Count;
            foreach (var rect in rects)
            {
                Rasterize(new DrawCommand(text.EntityId, text.EntityName, 0, rect, text.Color, text.Alpha));
            }
        }

        LastStats = new RenderStats(
            System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            frame.Commands.Count,
            textured,
            frame.Texts.Count,
            glyphRects,
            drawCalls);
    }

    public PixelHit HitAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= _width || y >= _height) return new PixelHit(0, null);
        var index = y * _width + x;
        return new PixelHit(_ids[index], _names[index]);
    }

    public byte[] EncodePng() => PngWriter.Encode(_width, _height, _pixels);

    /// <summary>Encodes already-rendered pixels as PNG (observation output).</summary>
    public static byte[] EncodeFrame(int width, int height, uint[] pixels) =>
        PngWriter.Encode(width, height, pixels);

    /// <summary>
    /// Writes a sprite sheet: captured frames laid out left to right, top to
    /// bottom. Observation only -- the frames come from already-rendered
    /// buffers and never touch simulation state.
    /// </summary>
    public static void WriteSpriteSheet(
        string path,
        int frameWidth,
        int frameHeight,
        IReadOnlyList<uint[]> frames,
        int columns = 8)
    {
        if (frames.Count == 0)
            throw new ArgumentException("no frames to write", nameof(frames));

        var cols = Math.Clamp(columns, 1, frames.Count);
        var rows = (frames.Count + cols - 1) / cols;
        var canvas = new uint[cols * frameWidth * rows * frameHeight];
        for (var i = 0; i < frames.Count; i++)
        {
            var offsetX = (i % cols) * frameWidth;
            var offsetY = (i / cols) * frameHeight;
            for (var y = 0; y < frameHeight; y++)
            {
                Array.Copy(
                    frames[i],
                    y * frameWidth,
                    canvas,
                    (offsetY + y) * cols * frameWidth + offsetX,
                    frameWidth);
            }
        }

        File.WriteAllBytes(path, PngWriter.Encode(cols * frameWidth, rows * frameHeight, canvas));
    }

    /// <summary>16-hex frame hash of the current pixels (for golden frame checks).</summary>
    public string ComputeFrameHash() => global::Niantu.Abstractions.FrameHash.Compute(_pixels);

    /// <summary>
    /// Encodes the frame upscaled by an integer factor (nearest neighbour):
    /// pixel-perfect "integer scaling" for `--shot-scale`.
    /// </summary>
    public byte[] EncodePngScaled(int scale)
    {
        if (scale < 1 || scale > 16)
            throw new ArgumentOutOfRangeException(nameof(scale), "scale must be 1..16");
        if (scale == 1) return EncodePng();

        var width = _width * scale;
        var height = _height * scale;
        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            var sourceRow = (y / scale) * _width;
            var targetRow = y * width;
            for (var x = 0; x < width; x++)
            {
                pixels[targetRow + x] = _pixels[sourceRow + x / scale];
            }
        }

        return PngWriter.Encode(width, height, pixels);
    }

    /// <summary>Encodes arbitrary RGBA pixels (asset tooling and tests).</summary>
    public static byte[] EncodePng(int width, int height, ReadOnlySpan<uint> pixels) =>
        PngWriter.Encode(width, height, pixels);

    public void WritePng(string path, int scale = 1)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllBytes(fullPath, EncodePngScaled(scale));
    }

    private void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "renderer dimensions must be positive");
        _width = width;
        _height = height;
        _pixels = new uint[width * height];
        _ids = new int[width * height];
        _names = new string?[width * height];
    }

    private void Clear()
    {
        Array.Fill(_pixels, BackgroundColor);
        Array.Clear(_ids);
        Array.Clear(_names);
    }

    private void Rasterize(DrawCommand command)
    {
        if (command.Alpha <= 0f) return;

        var minX = Math.Max(0, (int)MathF.Floor(command.Bounds.X));
        var minY = Math.Max(0, (int)MathF.Floor(command.Bounds.Y));
        var maxX = Math.Min(_width, (int)MathF.Ceiling(command.Bounds.Right));
        var maxY = Math.Min(_height, (int)MathF.Ceiling(command.Bounds.Bottom));
        if (minX >= maxX || minY >= maxY) return;

        var source = command.Color;
        var srcR = (int)((source >> 24) & 0xFF);
        var srcG = (int)((source >> 16) & 0xFF);
        var srcB = (int)((source >> 8) & 0xFF);
        var srcA = (int)(source & 0xFF);

        var alpha = (int)MathF.Round(command.Alpha * srcA);
        if (alpha <= 0 && !command.Textured) return;
        if (alpha > 255) alpha = 255;

        var texture = command.Textured ? _textures?.TryGet(command.Texture!) : null;

        for (var y = minY; y < maxY; y++)
        {
            var row = y * _width;
            for (var x = minX; x < maxX; x++)
            {
                var pixelAlpha = alpha;
                if (texture is not null)
                {
                    // Nearest-neighbour at the dest pixel centre of the
                    // snapped target rect: the same rule the SDL renderer
                    // uses, so textured frames stay pixel identical.
                    var texel = SampleNearest(texture, command, x, y, minX, minY, maxX - minX, maxY - minY);
                    var texelAlpha = (int)(texel & 0xFF);
                    pixelAlpha = (int)MathF.Round(command.Alpha * texelAlpha);
                    if (pixelAlpha <= 0) continue;
                    srcR = (int)((texel >> 24) & 0xFF);
                    srcG = (int)((texel >> 16) & 0xFF);
                    srcB = (int)((texel >> 8) & 0xFF);
                }

                var index = row + x;
                int outR;
                int outG;
                int outB;

                if (pixelAlpha >= 255)
                {
                    outR = srcR;
                    outG = srcG;
                    outB = srcB;
                }
                else
                {
                    var dst = _pixels[index];
                    var dstR = (int)((dst >> 24) & 0xFF);
                    var dstG = (int)((dst >> 16) & 0xFF);
                    var dstB = (int)((dst >> 8) & 0xFF);
                    var inv = 255 - pixelAlpha;
                    outR = (srcR * pixelAlpha + dstR * inv + 127) / 255;
                    outG = (srcG * pixelAlpha + dstG * inv + 127) / 255;
                    outB = (srcB * pixelAlpha + dstB * inv + 127) / 255;
                }

                _pixels[index] = ((uint)outR << 24) | ((uint)outG << 16) | ((uint)outB << 8) | 0xFFu;
                _ids[index] = command.EntityId;
                _names[index] = command.EntityName;
            }
        }
    }

    /// <summary>
    /// Nearest-neighbour texture sampling at the destination pixel centre of
    /// the snapped target rect. An empty source rect means the whole texture;
    /// sampling clamps to the texture bounds. This rule is shared with the
    /// SDL renderer.
    /// </summary>
    internal static uint SampleNearest(
        TextureData texture,
        in DrawCommand command,
        int pixelX,
        int pixelY,
        int dstX,
        int dstY,
        int dstWidth,
        int dstHeight)
    {
        var source = command.Source;
        if (source.Width <= 0f || source.Height <= 0f)
            source = new RectF(0f, 0f, texture.Width, texture.Height);

        var u = (pixelX + 0.5f - dstX) / dstWidth;
        var v = (pixelY + 0.5f - dstY) / dstHeight;
        var x = (int)MathF.Floor(source.X + u * source.Width);
        var y = (int)MathF.Floor(source.Y + v * source.Height);
        return texture.Pixel(
            Math.Clamp(x, 0, texture.Width - 1),
            Math.Clamp(y, 0, texture.Height - 1));
    }
}

internal static class PngWriter
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(int width, int height, ReadOnlySpan<uint> pixels)
    {
        var stride = width * 4 + 1;
        var raw = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var dst = y * stride;
            raw[dst++] = 0; // filter type: none
            for (var x = 0; x < width; x++)
            {
                var pixel = pixels[y * width + x];
                raw[dst++] = (byte)(pixel >> 24);
                raw[dst++] = (byte)(pixel >> 16);
                raw[dst++] = (byte)(pixel >> 8);
                raw[dst++] = (byte)pixel;
            }
        }

        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw);
            }
            compressed = buffer.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(4, 4), height);
        header[8] = 8;  // bit depth
        header[9] = 6;  // color type: RGBA
        header[10] = 0; // compression
        header[11] = 0; // filter
        header[12] = 0; // interlace

        WriteChunk(png, "IHDR"u8, header);
        WriteChunk(png, "IDAT"u8, compressed);
        WriteChunk(png, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        output.Write(type);
        output.Write(data);

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        crc = ~crc;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < table.Length; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
