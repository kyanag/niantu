using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>
/// Atlas font assets: `fonts/&lt;name&gt;.json` (canonical <see cref="FontAtlas"/>
/// metrics) plus a sibling image (`fonts/&lt;name&gt;.png` or any supported
/// format) carrying the glyph pixels. Loading registers the atlas under the
/// file name and the image under the JSON's "texture" name. Fonts are host
/// content like textures: they never enter snapshots or hashes.
/// </summary>
public static class FontLoader
{
    /// <summary>
    /// Loads every fonts/&lt;name&gt;.json in a directory (file-name order, so
    /// registration is deterministic) into the stores. Returns the loaded
    /// font names; a missing directory loads nothing.
    /// </summary>
    public static List<string> LoadDir(string dir, FontStore fonts, TextureStore textures)
    {
        if (!Directory.Exists(dir)) return new List<string>();

        var loaded = new List<string>();
        foreach (var jsonPath in Directory.GetFiles(dir, "*.json").OrderBy(path => path, StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(jsonPath);
            var atlas = FontAtlas.FromJson(File.ReadAllText(jsonPath), jsonPath);

            var imagePath = FindImage(dir, name);
            if (imagePath is null)
                throw new InvalidDataException(
                    $"{jsonPath}: font atlas image is missing; expected '{name}.png' (or another supported image) next to the metrics");

            textures.Register(TextureLoader.LoadFile(imagePath, atlas.Texture));
            fonts.Register(name, atlas);
            loaded.Add(name);
        }

        return loaded;
    }

    private static string? FindImage(string dir, string name)
    {
        foreach (var extension in TextureLoader.ImageExtensions)
        {
            var path = Path.Combine(dir, name + extension);
            if (File.Exists(path)) return path;
        }

        return null;
    }
}
