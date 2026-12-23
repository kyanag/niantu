using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Niantu.Abstractions;

/// <summary>
/// Atlas font metrics: per-codepoint glyph boxes into an atlas texture plus
/// line metrics. The data is pure integers, so layout maths stays
/// platform-independent and deterministic. The pixels live in the
/// <see cref="TextureStore"/> under <see cref="Texture"/>; the atlas JSON is
/// the machine-readable face (generated offline by tooling -- the runtime
/// never rasterizes fonts).
/// </summary>
public sealed class FontAtlas
{
    /// <summary>One glyph's atlas box, its pen advance and draw offset (all in unscaled pixels).</summary>
    /// <param name="X">Atlas pixel x of the glyph box.</param>
    /// <param name="Y">Atlas pixel y of the glyph box.</param>
    /// <param name="W">Glyph box width in pixels.</param>
    /// <param name="H">Glyph box height in pixels.</param>
    /// <param name="Advance">Pen advance after drawing the glyph.</param>
    /// <param name="OffsetX">Draw offset from the pen x.</param>
    /// <param name="OffsetY">Draw offset from the line top.</param>
    public readonly record struct Glyph(int X, int Y, int W, int H, int Advance, int OffsetX, int OffsetY);

    private readonly Dictionary<int, Glyph> _glyphs;

    public FontAtlas(string texture, int lineHeight, int baseline, IReadOnlyDictionary<int, Glyph> glyphs)
    {
        if (string.IsNullOrWhiteSpace(texture))
            throw new ArgumentException("font atlas texture name must not be empty", nameof(texture));
        if (lineHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(lineHeight), "line height must be positive");
        Texture = texture;
        LineHeight = lineHeight;
        Baseline = baseline;
        _glyphs = new Dictionary<int, Glyph>();
        foreach (var pair in glyphs) _glyphs[pair.Key] = pair.Value;
    }

    /// <summary>TextureStore name carrying the glyph pixels.</summary>
    public string Texture { get; }

    /// <summary>Unscaled line height in pixels.</summary>
    public int LineHeight { get; }

    /// <summary>Unscaled baseline offset from the line top.</summary>
    public int Baseline { get; }

    /// <summary>Advance used for codepoints the atlas does not define (and has no tofu glyph for).</summary>
    public int DefaultAdvance => Math.Max(1, LineHeight / 2);

    /// <summary>Lookup one glyph; null when the atlas has no box for the codepoint.</summary>
    public Glyph? Find(int codepoint) =>
        _glyphs.TryGetValue(codepoint, out var glyph) ? glyph : null;

    /// <summary>Canonical form: {"texture","lineHeight","baseline","glyphs":[{cp,x,y,w,h,advance,ox,oy},...]}.</summary>
    public static FontAtlas FromJson(string json, string source = "<memory>")
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: invalid font atlas JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{source}: font atlas must be a JSON object");
            if (!root.TryGetProperty("texture", out var texture))
                throw new InvalidDataException($"{source}: font atlas needs a \"texture\" name");
            if (!root.TryGetProperty("lineHeight", out var lineHeight))
                throw new InvalidDataException($"{source}: font atlas needs \"lineHeight\"");

            var baseline = root.TryGetProperty("baseline", out var b) ? b.GetInt32() : 0;
            var glyphs = new Dictionary<int, Glyph>();
            if (root.TryGetProperty("glyphs", out var glyphArray))
            {
                if (glyphArray.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"{source}: \"glyphs\" must be an array");
                foreach (var entry in glyphArray.EnumerateArray())
                {
                    var codepoint = entry.GetProperty("cp").GetInt32();
                    glyphs[codepoint] = new Glyph(
                        entry.GetProperty("x").GetInt32(),
                        entry.GetProperty("y").GetInt32(),
                        entry.GetProperty("w").GetInt32(),
                        entry.GetProperty("h").GetInt32(),
                        entry.GetProperty("advance").GetInt32(),
                        entry.TryGetProperty("ox", out var ox) ? ox.GetInt32() : 0,
                        entry.TryGetProperty("oy", out var oy) ? oy.GetInt32() : 0);
                }
            }

            return new FontAtlas(texture.GetString()!, lineHeight.GetInt32(), baseline, glyphs);
        }
    }
}

/// <summary>Loaded atlas fonts by name (the text counterpart of <see cref="TextureStore"/>).</summary>
public sealed class FontStore
{
    private readonly Dictionary<string, FontAtlas> _fonts = new(StringComparer.Ordinal);

    public void Register(string name, FontAtlas atlas)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("font name must not be empty", nameof(name));
        _fonts[name] = atlas ?? throw new ArgumentNullException(nameof(atlas));
    }

    public bool Contains(string name) => _fonts.ContainsKey(name);

    public FontAtlas? TryGet(string name) => _fonts.TryGetValue(name, out var atlas) ? atlas : null;

    public IReadOnlyCollection<string> Names => _fonts.Keys;
}
