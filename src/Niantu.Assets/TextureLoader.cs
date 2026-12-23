using Niantu.Abstractions;
using StbImageSharp;

namespace Niantu.Assets;

/// <summary>
/// Image decoding for texture assets. Formats are detected by content, not
/// extension: PNG (all bit depths, colour types and interlacing), JPEG, BMP,
/// TGA, GIF (first frame), PSD, HDR and PNM via StbImageSharp (stb_image),
/// plus compressed texture containers -- DDS (BC1/DXT1, BC2/DXT2-3,
/// BC3/DXT4-5 and uncompressed masks) and KTX 1 (uncompressed and ETC1).
/// Everything decodes to the engine's straight-alpha 0xRRGGBBAA words.
/// Decoding is deterministic for a fixed input and library version; textures
/// stay host content and never enter snapshots or hashes.
/// </summary>
public static class TextureLoader
{
    /// <summary>Decodes image bytes (format auto-detected) into a texture.</summary>
    public static TextureData Decode(byte[] data, string name)
    {
        if (data is null || data.Length == 0)
            throw new InvalidDataException($"{name}: image data is empty");

        if (DdsDecoder.IsDds(data))
            return DdsDecoder.Decode(data, name);
        if (KtxDecoder.IsKtx(data))
            return KtxDecoder.Decode(data, name);

        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(data, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"{name}: image data cannot be decoded ({exception.Message}); " +
                "supported formats: PNG, JPEG, BMP, TGA, GIF, PSD, HDR, PNM, DDS (BC1-BC3), KTX (uncompressed, ETC1)");
        }

        if (image.Width <= 0 || image.Height <= 0)
            throw new InvalidDataException($"{name}: decoded image has no pixels");

        var pixels = new uint[image.Width * image.Height];
        var bytes = image.Data;
        for (var i = 0; i < pixels.Length; i++)
        {
            var offset = i * 4;
            pixels[i] = ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
                        ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
        }

        return new TextureData(name, image.Width, image.Height, pixels);
    }

    /// <summary>Loads and decodes an image file; the texture name is the file name.</summary>
    public static TextureData LoadFile(string path, string? name = null)
    {
        var textureName = name ?? Path.GetFileNameWithoutExtension(path);
        return Decode(File.ReadAllBytes(path), textureName);
    }

    /// <summary>Recognised image file extensions (content decides the format; this is directory-scan hygiene).</summary>
    internal static readonly string[] ImageExtensions =
    {
        ".png", ".bmp", ".tga", ".jpg", ".jpeg", ".gif", ".psd", ".hdr", ".pnm", ".dds", ".ktx"
    };

    /// <summary>
    /// Loads every image in a directory as textures named after the file
    /// (file-name order, so registration is deterministic). A missing
    /// directory loads nothing and returns no names.
    /// </summary>
    public static List<string> LoadDir(string dir, TextureStore textures)
    {
        if (!Directory.Exists(dir)) return new List<string>();

        var loaded = new List<string>();
        foreach (var path in Directory.GetFiles(dir).OrderBy(path => path, StringComparer.Ordinal))
        {
            if (Array.IndexOf(ImageExtensions, Path.GetExtension(path).ToLowerInvariant()) < 0) continue;
            var texture = LoadFile(path);
            textures.Register(texture);
            loaded.Add(texture.Name);
        }

        return loaded;
    }
}
