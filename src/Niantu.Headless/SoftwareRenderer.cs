using System.Buffers.Binary;
using System.IO.Compression;
using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Headless;

/// <summary>
/// Deterministic CPU renderer for the same immutable DrawList the SDL3 renderer
/// consumes. It produces RGBA pixels and an entity-id buffer (for `what-at`).
/// The SDL3 renderer rasterizes through this class and only uploads/presents
/// the result, so rotated and axis-aligned quads share one pixel rule and both
/// renderers are identical by construction.
/// </summary>
public sealed class SoftwareRenderer : IRenderer
{
    /// <summary>Default frame clear colour, 0xRRGGBBAA.</summary>
    public const uint DefaultBackground = 0x0B1020FF;

    private int _width;
    private int _height;
    private readonly TextureStore? _textures;
    private readonly uint _background;
    private uint[] _pixels = Array.Empty<uint>();
    private int[] _ids = Array.Empty<int>();
    private string?[] _names = Array.Empty<string?>();

    public SoftwareRenderer(
        int width = 320, int height = 180, TextureStore? textures = null,
        uint background = DefaultBackground)
    {
        Resize(width, height);
        _textures = textures;
        _background = background;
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
        // Atlas text (pre-laid-out glyphs) samples the font texture as an
        // alpha mask filled with the text colour -- the tinted-text rule.
        var glyphRects = 0;
        foreach (var text in frame.Texts)
        {
            if (text.Glyphs is not null)
            {
                var atlas = text.Texture is null ? null : _textures?.TryGet(text.Texture);
                foreach (var glyph in text.Glyphs)
                {
                    glyphRects++;
                    drawCalls++;
                    if (atlas is null || glyph.Source.Width <= 0f)
                        RasterizeTofu(text, glyph);
                    else
                        RasterizeGlyph(text, glyph, atlas);
                }

                continue;
            }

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
        Array.Fill(_pixels, _background);
        Array.Clear(_ids);
        Array.Clear(_names);
    }

    private void Rasterize(DrawCommand command)
    {
        if (command.Alpha <= 0f) return;

        // Zero (or any full turn) keeps the exact axis-aligned fast path;
        // everything else goes through the rotated rasterizer.
        if (command.Rotation % 360f != 0f)
        {
            RasterizeRotated(command);
            return;
        }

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
                    // Flips mirror the sample position within the snapped
                    // target rect before the shared nearest rule.
                    var sampleX = command.FlipX ? minX + maxX - 1 - x : x;
                    var sampleY = command.FlipY ? minY + maxY - 1 - y : y;

                    // Nearest-neighbour at the dest pixel centre of the
                    // snapped target rect: the same rule the SDL renderer
                    // uses, so textured frames stay pixel identical.
                    var texel = SampleNearest(texture, command, sampleX, sampleY, minX, minY, maxX - minX, maxY - minY);
                    var texelAlpha = (int)(texel & 0xFF);
                    pixelAlpha = (int)MathF.Round(command.Alpha * texelAlpha);
                    if (pixelAlpha <= 0) continue;
                    srcR = (int)((texel >> 24) & 0xFF);
                    srcG = (int)((texel >> 16) & 0xFF);
                    srcB = (int)((texel >> 8) & 0xFF);
                }

                BlendPixel(row + x, srcR, srcG, srcB, pixelAlpha, command.EntityId, command.EntityName);
            }
        }
    }

    /// <summary>
    /// One atlas glyph: the glyph box sampled into the snapped dest rect as
    /// an alpha mask and filled with the text colour (the tinted-text rule;
    /// sprite quads keep their flat-colour-fallback contract). Sampling uses
    /// the sprite nearest-at-pixel-centre rule over the unclipped dest rect,
    /// so viewport clipping never shifts glyph pixels.
    /// </summary>
    private void RasterizeGlyph(in TextCommand text, in GlyphQuad glyph, TextureData texture)
    {
        var left = (int)MathF.Floor(glyph.Dest.X);
        var top = (int)MathF.Floor(glyph.Dest.Y);
        var width = Math.Max(1, (int)MathF.Ceiling(glyph.Dest.Right) - left);
        var height = Math.Max(1, (int)MathF.Ceiling(glyph.Dest.Bottom) - top);

        var minX = Math.Max(0, left);
        var minY = Math.Max(0, top);
        var maxX = Math.Min(_width, left + width);
        var maxY = Math.Min(_height, top + height);
        if (minX >= maxX || minY >= maxY) return;

        var source = text.Color;
        var srcR = (int)((source >> 24) & 0xFF);
        var srcG = (int)((source >> 16) & 0xFF);
        var srcB = (int)((source >> 8) & 0xFF);
        var srcA = (int)(source & 0xFF);

        var sample = new DrawCommand(
            text.EntityId, text.EntityName, 0, glyph.Dest, text.Color, text.Alpha, text.Texture, glyph.Source);
        for (var y = minY; y < maxY; y++)
        {
            var row = y * _width;
            for (var x = minX; x < maxX; x++)
            {
                var texel = SampleNearest(texture, sample, x, y, left, top, width, height);
                var texelAlpha = (int)(texel & 0xFF);
                var pixelAlpha = (int)MathF.Round(text.Alpha * srcA * texelAlpha / 255f);
                if (pixelAlpha <= 0) continue;
                BlendPixel(row + x, srcR, srcG, srcB, pixelAlpha, text.EntityId, text.EntityName);
            }
        }
    }

    /// <summary>Tofu box for glyphs the atlas lacks (empty Source): a hollow rectangle in the text colour.</summary>
    private void RasterizeTofu(in TextCommand text, in GlyphQuad glyph)
    {
        var left = Math.Max(0, (int)MathF.Floor(glyph.Dest.X));
        var top = Math.Max(0, (int)MathF.Floor(glyph.Dest.Y));
        var right = Math.Min(_width, (int)MathF.Ceiling(glyph.Dest.Right));
        var bottom = Math.Min(_height, (int)MathF.Ceiling(glyph.Dest.Bottom));
        if (left >= right || top >= bottom) return;

        var source = text.Color;
        var srcR = (int)((source >> 24) & 0xFF);
        var srcG = (int)((source >> 16) & 0xFF);
        var srcB = (int)((source >> 8) & 0xFF);
        var srcA = (int)(source & 0xFF);
        var alpha = (int)MathF.Round(text.Alpha * srcA);
        if (alpha <= 0) return;

        var border = Math.Max(1, text.Scale);
        for (var y = top; y < bottom; y++)
        {
            var row = y * _width;
            for (var x = left; x < right; x++)
            {
                if (x >= left + border && x < right - border && y >= top + border && y < bottom - border)
                    continue;
                BlendPixel(row + x, srcR, srcG, srcB, alpha, text.EntityId, text.EntityName);
            }
        }
    }

    /// <summary>
    /// Rotated quads: SAT pixel coverage over the rotated corner AABB, then the
    /// same flat/nearest sampling and blend rules as the fast path. Positive
    /// rotation turns the quad clockwise on screen (Y-down).
    /// </summary>
    private void RasterizeRotated(in DrawCommand command)
    {
        var bounds = command.Bounds;
        if (bounds.Width <= 0f || bounds.Height <= 0f) return;

        var sin = SimMath.SinDegrees(command.Rotation);
        var cos = SimMath.CosDegrees(command.Rotation);
        var px = bounds.X + bounds.Width * 0.5f + command.PivotX;
        var py = bounds.Y + bounds.Height * 0.5f + command.PivotY;

        // Forward-transformed corners: scan their AABB, cover per pixel.
        Span<float> qx = stackalloc float[4];
        Span<float> qy = stackalloc float[4];
        Span<float> cx = stackalloc float[4] { bounds.X, bounds.Right, bounds.Right, bounds.X };
        Span<float> cy = stackalloc float[4] { bounds.Y, bounds.Y, bounds.Bottom, bounds.Bottom };
        var aabbMinX = float.MaxValue;
        var aabbMinY = float.MaxValue;
        var aabbMaxX = float.MinValue;
        var aabbMaxY = float.MinValue;
        for (var i = 0; i < 4; i++)
        {
            var dx = cx[i] - px;
            var dy = cy[i] - py;
            qx[i] = px + dx * cos - dy * sin;
            qy[i] = py + dx * sin + dy * cos;
            if (qx[i] < aabbMinX) aabbMinX = qx[i];
            if (qx[i] > aabbMaxX) aabbMaxX = qx[i];
            if (qy[i] < aabbMinY) aabbMinY = qy[i];
            if (qy[i] > aabbMaxY) aabbMaxY = qy[i];
        }

        var minX = Math.Max(0, (int)MathF.Floor(aabbMinX));
        var minY = Math.Max(0, (int)MathF.Floor(aabbMinY));
        var maxX = Math.Min(_width, (int)MathF.Ceiling(aabbMaxX));
        var maxY = Math.Min(_height, (int)MathF.Ceiling(aabbMaxY));
        if (minX >= maxX || minY >= maxY) return;

        var color = command.Color;
        var srcR = (int)((color >> 24) & 0xFF);
        var srcG = (int)((color >> 16) & 0xFF);
        var srcB = (int)((color >> 8) & 0xFF);
        var srcA = (int)(color & 0xFF);

        var alpha = (int)MathF.Round(command.Alpha * srcA);
        if (alpha <= 0 && !command.Textured) return;
        if (alpha > 255) alpha = 255;

        var texture = command.Textured ? _textures?.TryGet(command.Texture!) : null;

        for (var y = minY; y < maxY; y++)
        {
            var row = y * _width;
            for (var x = minX; x < maxX; x++)
            {
                if (!QuadIntersectsPixel(qx, qy, x, y)) continue;

                var pixelAlpha = alpha;
                if (texture is not null)
                {
                    // Inverse-rotate the pixel centre into the unrotated quad,
                    // un-mirror the flips (they happen before rotation), and
                    // sample with the same nearest rule as the fast path.
                    var dx = x + 0.5f - px;
                    var dy = y + 0.5f - py;
                    var localX = px + dx * cos + dy * sin;
                    var localY = py - dx * sin + dy * cos;
                    if (command.FlipX) localX = bounds.X + bounds.Right - localX;
                    if (command.FlipY) localY = bounds.Y + bounds.Bottom - localY;

                    var source = command.Source;
                    if (source.Width <= 0f || source.Height <= 0f)
                        source = new RectF(0f, 0f, texture.Width, texture.Height);

                    var u = (localX - bounds.X) / bounds.Width;
                    var v = (localY - bounds.Y) / bounds.Height;
                    if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                    if (v < 0f) v = 0f; else if (v > 1f) v = 1f;

                    var sx = (int)MathF.Floor(source.X + u * source.Width);
                    var sy = (int)MathF.Floor(source.Y + v * source.Height);
                    sx = Math.Clamp(sx, (int)MathF.Floor(source.X), (int)MathF.Ceiling(source.Right) - 1);
                    sy = Math.Clamp(sy, (int)MathF.Floor(source.Y), (int)MathF.Ceiling(source.Bottom) - 1);

                    var texel = texture.Pixel(
                        Math.Clamp(sx, 0, texture.Width - 1),
                        Math.Clamp(sy, 0, texture.Height - 1));
                    var texelAlpha = (int)(texel & 0xFF);
                    pixelAlpha = (int)MathF.Round(command.Alpha * texelAlpha);
                    if (pixelAlpha <= 0) continue;
                    srcR = (int)((texel >> 24) & 0xFF);
                    srcG = (int)((texel >> 16) & 0xFF);
                    srcB = (int)((texel >> 8) & 0xFF);
                }

                BlendPixel(row + x, srcR, srcG, srcB, pixelAlpha, command.EntityId, command.EntityName);
            }
        }
    }

    /// <summary>
    /// Rotated-quad pixel coverage: the pixel square [x,x+1]×[y,y+1] touches
    /// the quad when all four separating axes (pixel edges and quad edges) show
    /// strictly positive overlap. At zero rotation this is exactly the
    /// floor/ceil rect rule of the fast path -- touching edges do not count.
    /// </summary>
    private static bool QuadIntersectsPixel(Span<float> qx, Span<float> qy, int x, int y)
    {
        Span<float> ax = stackalloc float[4];
        Span<float> ay = stackalloc float[4];
        ax[0] = 1f; ay[0] = 0f;
        ax[1] = 0f; ay[1] = 1f;
        ax[2] = qx[1] - qx[0]; ay[2] = qy[1] - qy[0];
        ax[3] = qx[3] - qx[0]; ay[3] = qy[3] - qy[0];

        var centreX = x + 0.5f;
        var centreY = y + 0.5f;
        for (var axis = 0; axis < 4; axis++)
        {
            var a = ax[axis];
            var b = ay[axis];

            var quadMin = float.MaxValue;
            var quadMax = float.MinValue;
            for (var i = 0; i < 4; i++)
            {
                var projection = qx[i] * a + qy[i] * b;
                if (projection < quadMin) quadMin = projection;
                if (projection > quadMax) quadMax = projection;
            }

            var centre = centreX * a + centreY * b;
            var extent = 0.5f * (MathF.Abs(a) + MathF.Abs(b));
            var overlap = MathF.Min(quadMax, centre + extent) - MathF.Max(quadMin, centre - extent);
            if (overlap <= 0f) return false;
        }
        return true;
    }

    /// <summary>Blends one source pixel over the buffer and records the hit.</summary>
    private void BlendPixel(int index, int srcR, int srcG, int srcB, int pixelAlpha, int entityId, string entityName)
    {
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
        _ids[index] = entityId;
        _names[index] = entityName;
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
