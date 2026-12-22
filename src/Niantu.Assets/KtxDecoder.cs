using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>
/// KTX 1 container decoding: uncompressed RGB/RGBA/BGR/BGRA payloads and the
/// mobile block compression ETC1_RGB8, decoded to 0xRRGGBBAA words. Only 2D
/// textures and the top mip level are decoded. Endianness is detected from
/// the width field (both byte orders occur in the wild). ETC2/ASTC payloads
/// are rejected with a clear error instead of guessing.
/// </summary>
public static class KtxDecoder
{
    private const uint GlRgb = 0x1907;
    private const uint GlRgba = 0x1908;
    private const uint GlBgr = 0x80E0;
    private const uint GlBgra = 0x80E1;
    private const uint GlUnsignedByte = 0x1401;
    private const uint GlEtc1Rgb8 = 0x8D64;

    private static readonly byte[] Identifier =
        { 0xAB, 0x4B, 0x54, 0x58, 0x20, 0x31, 0x31, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool IsKtx(ReadOnlySpan<byte> data)
    {
        if (data.Length < Identifier.Length) return false;
        for (var i = 0; i < Identifier.Length; i++)
            if (data[i] != Identifier[i]) return false;
        return true;
    }

    public static TextureData Decode(byte[] data, string name)
    {
        if (!IsKtx(data))
            throw new InvalidDataException($"{name}: not a KTX 1 file");
        if (data.Length < 12 + 12 * 4)
            throw new InvalidDataException($"{name}: KTX header is truncated");

        // Header fields follow the writer's byte order; a sane width exists in
        // exactly one of the two readings for any dimension we accept.
        var littleWidth = ReadUInt32(data, 12 + 5 * 4, littleEndian: true);
        var bigWidth = ReadUInt32(data, 12 + 5 * 4, littleEndian: false);
        var littleEndian = littleWidth is > 0 and <= 16384;
        var bigEndian = bigWidth is > 0 and <= 16384;
        if (littleEndian == bigEndian)
            throw new InvalidDataException($"{name}: KTX endianness cannot be determined");

        uint Field(int index) => ReadUInt32(data, 12 + index * 4, littleEndian);

        var glType = Field(0);
        var glFormat = Field(2);
        var glInternalFormat = Field(3);
        var width = (int)Field(5);
        var height = (int)Field(6);
        var depth = Field(7);
        var arrayElements = Field(8);
        var faces = Field(9);
        var keyValueBytes = (int)Field(11);

        if (height == 0 || width > 16384 || height > 16384)
            throw new InvalidDataException($"{name}: KTX dimensions {width}x{height} are out of range");
        if (depth != 0)
            throw new InvalidDataException($"{name}: KTX 3D textures are not supported");
        if (arrayElements != 0)
            throw new InvalidDataException($"{name}: KTX array textures are not supported");
        if (faces != 1)
            throw new InvalidDataException($"{name}: KTX cubemaps are not supported");

        var dataOffset = 12 + 12 * 4 + keyValueBytes;
        if (dataOffset + 4 > data.Length)
            throw new InvalidDataException($"{name}: KTX key/value section is truncated");
        var imageSize = (int)ReadUInt32(data, dataOffset, littleEndian);
        dataOffset += 4;
        if (imageSize <= 0 || dataOffset + imageSize > data.Length)
            throw new InvalidDataException($"{name}: KTX image data is truncated");

        var pixels = new uint[width * height];
        if (glType == GlUnsignedByte)
        {
            var channels = glFormat switch
            {
                GlRgb => 3,
                GlBgr => 3,
                GlRgba => 4,
                GlBgra => 4,
                _ => throw new InvalidDataException(
                    $"{name}: KTX format 0x{glFormat:X} is not supported (RGB, RGBA, BGR, BGRA)")
            };
            DecodeUncompressed(data, dataOffset, width, height, channels,
                glFormat is GlBgr or GlBgra, pixels);
        }
        else if (glType == 0 && glInternalFormat == GlEtc1Rgb8)
        {
            DecodeEtc1(data, dataOffset, imageSize, width, height, pixels);
        }
        else
        {
            throw new InvalidDataException(
                $"{name}: KTX payload (glType 0x{glType:X}, internalFormat 0x{glInternalFormat:X}) is not " +
                "supported (uncompressed or ETC1_RGB8)");
        }

        return new TextureData(name, width, height, pixels);
    }

    private static void DecodeUncompressed(
        byte[] data, int offset, int width, int height, int channels, bool bgr, uint[] pixels)
    {
        var needed = offset + width * height * channels;
        if (data.Length < needed)
            throw new InvalidDataException($"KTX pixel data is truncated (needs {needed} bytes, has {data.Length})");

        for (var i = 0; i < width * height; i++)
        {
            var p = offset + i * channels;
            var r = bgr ? data[p + 2] : data[p];
            var g = data[p + 1];
            var b = bgr ? data[p] : data[p + 2];
            uint a = channels == 4 ? data[p + 3] : 0xFFu;
            pixels[i] = ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | a;
        }
    }

    private static void DecodeEtc1(byte[] data, int offset, int imageSize, int width, int height, uint[] pixels)
    {
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        if (imageSize < blocksX * blocksY * 8)
            throw new InvalidDataException($"KTX ETC1 data is truncated ({imageSize} bytes)");

        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var blockOffset = offset + (by * blocksX + bx) * 8;
                DecodeEtc1Block(data.AsSpan(blockOffset, 8), pixels, width, height, bx, by);
            }
        }
    }

    // Modifier tables from the ETC1 specification (index 2/3 are negative).
    private static readonly int[][] Modifiers =
    {
        new[] { 2, 8, -2, -8 }, new[] { 5, 17, -5, -17 }, new[] { 9, 29, -9, -29 },
        new[] { 13, 42, -13, -42 }, new[] { 18, 60, -18, -60 }, new[] { 24, 80, -24, -80 },
        new[] { 33, 106, -33, -106 }, new[] { 47, 183, -47, -183 }
    };

    private static void DecodeEtc1Block(ReadOnlySpan<byte> block, uint[] pixels, int width, int height, int bx, int by)
    {
        ulong bits = 0;
        for (var i = 0; i < 8; i++) bits = (bits << 8) | block[i];
        var high = bits;
        var low = bits & 0xFFFFFFFF;

        var diff = ((high >> 33) & 1) != 0;
        var flip = ((high >> 32) & 1) != 0;

        int r1, g1, b1, r2, g2, b2;
        if (diff)
        {
            r1 = (int)((high >> 59) & 0x1F);
            g1 = (int)((high >> 51) & 0x1F);
            b1 = (int)((high >> 43) & 0x1F);
            r2 = r1 + SignExtend3((int)((high >> 56) & 0x7));
            g2 = g1 + SignExtend3((int)((high >> 48) & 0x7));
            b2 = b1 + SignExtend3((int)((high >> 40) & 0x7));
            r2 = Clamp(r2, 0, 31);
            g2 = Clamp(g2, 0, 31);
            b2 = Clamp(b2, 0, 31);
            r1 = Expand5((uint)r1); g1 = Expand5((uint)g1); b1 = Expand5((uint)b1);
            r2 = Expand5((uint)r2); g2 = Expand5((uint)g2); b2 = Expand5((uint)b2);
        }
        else
        {
            r1 = Expand4((int)((high >> 60) & 0xF));
            r2 = Expand4((int)((high >> 56) & 0xF));
            g1 = Expand4((int)((high >> 52) & 0xF));
            g2 = Expand4((int)((high >> 48) & 0xF));
            b1 = Expand4((int)((high >> 44) & 0xF));
            b2 = Expand4((int)((high >> 40) & 0xF));
        }

        var table1 = (int)((high >> 37) & 0x7);
        var table2 = (int)((high >> 34) & 0x7);

        for (var y = 0; y < 4; y++)
        {
            var py = by * 4 + y;
            if (py >= height) break;
            for (var x = 0; x < 4; x++)
            {
                var px = bx * 4 + x;
                if (px >= width) break;

                // Subblock split: flip=0 vertical (left/right), flip=1 horizontal (top/bottom).
                var first = flip ? y < 2 : x < 2;
                var table = first ? table1 : table2;
                var baseR = first ? r1 : r2;
                var baseG = first ? g1 : g2;
                var baseB = first ? b1 : b2;

                var index = (int)((low >> (30 - (x * 4 + y) * 2)) & 0x3);
                var modifier = Modifiers[table][index];
                pixels[py * width + px] =
                    ((uint)Clamp(baseR + modifier, 0, 255) << 24) |
                    ((uint)Clamp(baseG + modifier, 0, 255) << 16) |
                    ((uint)Clamp(baseB + modifier, 0, 255) << 8) |
                    0xFFu;
            }
        }
    }

    private static int SignExtend3(int value) => (value & 0x4) != 0 ? value - 8 : value;
    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    private static int Expand5(uint value) => (int)((value << 3) | (value >> 2));
    private static int Expand4(int value) => (value << 4) | value;

    private static uint ReadUInt32(byte[] data, int offset, bool littleEndian)
    {
        if (littleEndian)
            return (uint)data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
        return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
    }
}
