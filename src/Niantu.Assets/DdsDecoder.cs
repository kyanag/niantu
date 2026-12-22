using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>
/// DDS container decoding: uncompressed RGB/RGBA with arbitrary channel
/// masks plus the classic block compressions BC1 (DXT1), BC2 (DXT2/DXT3) and
/// BC3 (DXT4/DXT5), all decoded to 0xRRGGBBAA words. Only the top mip level
/// is decoded. DX10 extended headers and BC4-BC7 are rejected with a clear
/// error instead of guessing.
/// </summary>
public static class DdsDecoder
{
    private const uint DdpfAlphaPixels = 0x1;
    private const uint DdpfFourCc = 0x4;
    private const uint DdpfRgb = 0x40;

    public static bool IsDds(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == 'D' && data[1] == 'D' && data[2] == 'S' && data[3] == ' ';

    public static TextureData Decode(byte[] data, string name)
    {
        if (data.Length < 128)
            throw new InvalidDataException($"{name}: DDS file is too short ({data.Length} bytes)");

        var height = ReadUInt32(data, 12);
        var width = ReadUInt32(data, 16);
        if (width == 0 || height == 0 || width > 16384 || height > 16384)
            throw new InvalidDataException($"{name}: DDS dimensions {width}x{height} are out of range");

        var pixelFlags = ReadUInt32(data, 80);
        var pixels = new uint[width * height];

        if ((pixelFlags & DdpfFourCc) != 0)
        {
            var fourCc = ReadUInt32(data, 84);
            var format = fourCc switch
            {
                0x31545844 => BlockFormat.Bc1, // "DXT1"
                0x32545844 => BlockFormat.Bc2, // "DXT2" (premultiplied alpha variant)
                0x33545844 => BlockFormat.Bc2, // "DXT3"
                0x34545844 => BlockFormat.Bc3, // "DXT4" (premultiplied alpha variant)
                0x35545844 => BlockFormat.Bc3, // "DXT5"
                _ => throw new InvalidDataException(
                    $"{name}: DDS compression '{FourCcText(data, 84)}' is not supported " +
                    "(BC1/DXT1, BC2/DXT2-3, BC3/DXT4-5)")
            };
            DecodeBlocks(data, 128, (int)width, (int)height, format, pixels);
        }
        else if ((pixelFlags & DdpfRgb) != 0)
        {
            var bitCount = ReadUInt32(data, 88);
            if (bitCount is not (24 or 32))
                throw new InvalidDataException($"{name}: DDS RGB bit count {bitCount} is not supported (24 or 32)");
            var hasAlpha = (pixelFlags & DdpfAlphaPixels) != 0 && ReadUInt32(data, 104) != 0;
            DecodeMasked(data, 128, (int)width, (int)height, (int)bitCount / 8,
                ReadUInt32(data, 92), ReadUInt32(data, 96), ReadUInt32(data, 100),
                hasAlpha ? ReadUInt32(data, 104) : 0,
                pixels);
        }
        else
        {
            throw new InvalidDataException($"{name}: DDS pixel format flags 0x{pixelFlags:X} are not supported");
        }

        return new TextureData(name, (int)width, (int)height, pixels);
    }

    private enum BlockFormat
    {
        Bc1,
        Bc2,
        Bc3
    }

    private static void DecodeBlocks(byte[] data, int offset, int width, int height, BlockFormat format, uint[] pixels)
    {
        var blockBytes = format == BlockFormat.Bc1 ? 8 : 16;
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var needed = offset + blocksX * blocksY * blockBytes;
        if (data.Length < needed)
            throw new InvalidDataException($"DDS block data is truncated (needs {needed} bytes, has {data.Length})");

        Span<byte> block = stackalloc byte[16];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var blockOffset = offset + (by * blocksX + bx) * blockBytes;
                for (var i = 0; i < blockBytes; i++) block[i] = data[blockOffset + i];

                if (format == BlockFormat.Bc1)
                {
                    DecodeColorBlock(block.Slice(0, 8), allowTransparent: true, out var colors);
                    BlitBlock(pixels, width, height, bx, by, colors, null);
                }
                else
                {
                    byte[] alpha = format == BlockFormat.Bc2
                        ? DecodeBc2Alpha(block)
                        : DecodeBc3Alpha(block);
                    DecodeColorBlock(block.Slice(8, 8), allowTransparent: false, out var colors);
                    BlitBlock(pixels, width, height, bx, by, colors, alpha);
                }
            }
        }
    }

    private static void BlitBlock(
        uint[] pixels, int width, int height, int bx, int by, uint[] colors, byte[]? alpha)
    {
        for (var py = 0; py < 4; py++)
        {
            var y = by * 4 + py;
            if (y >= height) break;
            for (var px = 0; px < 4; px++)
            {
                var x = bx * 4 + px;
                if (x >= width) break;
                var color = colors[py * 4 + px];
                pixels[y * width + x] = alpha is null ? color : (color & 0xFFFFFF00u) | alpha[py * 4 + px];
            }
        }
    }

    /// <summary>One BC1/BC3 colour block: two 565 endpoints + 16 two-bit indices.</summary>
    private static void DecodeColorBlock(ReadOnlySpan<byte> block, bool allowTransparent, out uint[] colors)
    {
        colors = new uint[16];
        var c0 = (uint)block[0] | ((uint)block[1] << 8);
        var c1 = (uint)block[2] | ((uint)block[3] << 8);
        var c0R = Expand5(c0 >> 11);
        var c0G = Expand6((c0 >> 5) & 0x3F);
        var c0B = Expand5(c0 & 0x1F);
        var c1R = Expand5(c1 >> 11);
        var c1G = Expand6((c1 >> 5) & 0x3F);
        var c1B = Expand5(c1 & 0x1F);

        var palette = new uint[4];
        palette[0] = (c0R << 24) | (c0G << 16) | (c0B << 8) | 0xFF;
        palette[1] = (c1R << 24) | (c1G << 16) | (c1B << 8) | 0xFF;
        if (c0 > c1 || !allowTransparent)
        {
            palette[2] = (Interpolate(c0R, c1R, 2, 1, 3) << 24) | (Interpolate(c0G, c1G, 2, 1, 3) << 16) |
                         (Interpolate(c0B, c1B, 2, 1, 3) << 8) | 0xFF;
            palette[3] = (Interpolate(c0R, c1R, 1, 2, 3) << 24) | (Interpolate(c0G, c1G, 1, 2, 3) << 16) |
                         (Interpolate(c0B, c1B, 1, 2, 3) << 8) | 0xFF;
        }
        else
        {
            palette[2] = (Interpolate(c0R, c1R, 1, 1, 2) << 24) | (Interpolate(c0G, c1G, 1, 1, 2) << 16) |
                         (Interpolate(c0B, c1B, 1, 1, 2) << 8) | 0xFF;
            palette[3] = 0;
        }

        var indices = (uint)block[4] | ((uint)block[5] << 8) | ((uint)block[6] << 16) | ((uint)block[7] << 24);
        for (var i = 0; i < 16; i++)
            colors[i] = palette[(int)((indices >> (i * 2)) & 0x3)];
    }

    private static byte[] DecodeBc2Alpha(ReadOnlySpan<byte> block)
    {
        var alpha = new byte[16];
        for (var i = 0; i < 16; i++)
        {
            var nibble = (block[i / 2] >> ((i % 2) * 4)) & 0xF;
            alpha[i] = (byte)(nibble * 17);
        }
        return alpha;
    }

    private static byte[] DecodeBc3Alpha(ReadOnlySpan<byte> block)
    {
        var alpha = new byte[16];
        var a0 = block[0];
        var a1 = block[1];
        Span<byte> palette = stackalloc byte[8];
        palette[0] = a0;
        palette[1] = a1;
        if (a0 > a1)
        {
            for (var i = 1; i <= 6; i++)
                palette[1 + i] = (byte)(((7 - i) * a0 + i * a1) / 7);
        }
        else
        {
            for (var i = 1; i <= 4; i++)
                palette[1 + i] = (byte)(((5 - i) * a0 + i * a1) / 5);
            palette[6] = 0;
            palette[7] = 0xFF;
        }

        ulong bits = 0;
        for (var i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (i * 8);
        for (var i = 0; i < 16; i++)
            alpha[i] = palette[(int)((bits >> (i * 3)) & 0x7)];
        return alpha;
    }

    private static void DecodeMasked(
        byte[] data, int offset, int width, int height, int bytesPerPixel,
        uint redMask, uint greenMask, uint blueMask, uint alphaMask, uint[] pixels)
    {
        var needed = offset + width * height * bytesPerPixel;
        if (data.Length < needed)
            throw new InvalidDataException($"DDS pixel data is truncated (needs {needed} bytes, has {data.Length})");

        for (var i = 0; i < width * height; i++)
        {
            var pixelOffset = offset + i * bytesPerPixel;
            uint raw = 0;
            for (var b = 0; b < bytesPerPixel; b++) raw |= (uint)data[pixelOffset + b] << (b * 8);
            var red = ApplyMask(raw, redMask);
            var green = ApplyMask(raw, greenMask);
            var blue = ApplyMask(raw, blueMask);
            var alpha = alphaMask != 0 ? ApplyMask(raw, alphaMask) : 0xFF;
            pixels[i] = (red << 24) | (green << 16) | (blue << 8) | alpha;
        }
    }

    private static uint ApplyMask(uint raw, uint mask)
    {
        if (mask == 0) return 0;
        var shift = 0;
        while (((mask >> shift) & 1) == 0) shift++;
        var bits = 0;
        for (var i = 0; i < 32; i++)
            if (((mask >> i) & 1) != 0) bits++;
        var value = (raw & mask) >> shift;
        return bits >= 8 ? value >> (bits - 8) : value * 255 / ((1u << bits) - 1);
    }

    private static uint Expand5(uint value) => (value << 3) | (value >> 2);
    private static uint Expand6(uint value) => (value << 2) | (value >> 4);

    private static uint Interpolate(uint a, uint b, int wa, int wb, int divisor) =>
        (uint)((wa * (int)a + wb * (int)b) / divisor);

    private static uint ReadUInt32(byte[] data, int offset) =>
        (uint)data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);

    private static string FourCcText(byte[] data, int offset) =>
        string.Concat(Enumerable.Range(0, 4).Select(i => (char)data[offset + i]));
}
