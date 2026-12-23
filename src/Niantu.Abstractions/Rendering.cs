namespace Niantu.Abstractions;

/// <summary>Rectangle in logical pixels. Y grows downward.</summary>
public readonly record struct RectF(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;

    public bool Intersects(in RectF other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;
}

/// <summary>
/// One sprite/quad to draw. Color is 0xRRGGBBAA.
/// The renderer never reads the world; it only consumes this description.
/// Textured quads carry a texture name and a source rect (sprite sheets);
/// a zero-sized Source means the whole texture. Color is the flat fallback
/// when the texture is missing at render time.
/// Rotation spins the quad clockwise (Y-down) around its centre plus the
/// (PivotX, PivotY) pixel offset; zero rotation keeps the axis-aligned path.
/// Flips mirror the quad first (about its centre), then rotation applies --
/// the pair (Rotation, FlipX) already spans every orientation; FlipY is a
/// convenience for straight axis mirrors.
/// SortKey is the per-command draw-order key inside Layer (see YSort); the
/// draw list is ordered by (Layer, SortKey, EntityId).
/// </summary>
public readonly record struct DrawCommand(
    int EntityId,
    string EntityName,
    int Layer,
    RectF Bounds,
    uint Color,
    float Alpha,
    string? Texture = null,
    RectF Source = default,
    float Rotation = 0f,
    float PivotX = 0f,
    float PivotY = 0f,
    bool FlipX = false,
    bool FlipY = false,
    float SortKey = 0f)
{
    public bool Textured => Texture is not null;
}

/// <summary>
/// Diagnostics for one Submit pass. Counts are deterministic (they derive from
/// the draw list); the timing is not and is excluded from any frozen output.
/// "DrawCalls" counts the primitive fill/blit operations actually issued,
/// including per-glyph pixel runs. "GpuMilliseconds" is a drain proxy: a
/// one-pixel readback forces the queued frame through the GPU (SDL's 2D
/// renderer exposes no timer query), so it includes sync overhead.
/// </summary>
public readonly record struct RenderStats(
    double SubmitMilliseconds,
    int Commands,
    int TexturedQuads,
    int TextRuns,
    int GlyphRects,
    int DrawCalls,
    double GpuMilliseconds = 0);

/// <summary>Why an entity was not put into the draw list. This powers `why-not-visible`.</summary>
public readonly record struct NotDrawn(
    int EntityId,
    string EntityName,
    string Code,
    string Message);

/// <summary>
/// One laid-out atlas glyph: the texture region <see cref="Source"/> drawn at
/// the pixel rect <see cref="Dest"/>. An empty Source is a tofu box (the
/// renderer draws it hollow in the text colour).
/// </summary>
public readonly record struct GlyphQuad(RectF Dest, RectF Source);

/// <summary>
/// One text label to draw. The built-in bitmap font path is single line and
/// expands through <see cref="BitmapFont.FillRects"/>; atlas text carries
/// pre-laid-out <see cref="Glyphs"/> sampled from <see cref="Texture"/> (an
/// alpha mask filled with <see cref="Color"/>, the tinted-text rule).
/// Bounds hold the label extent for offscreen checks.
/// </summary>
public readonly record struct TextCommand(
    int EntityId,
    string EntityName,
    string Text,
    RectF Bounds,
    uint Color,
    float Alpha,
    int Scale,
    string? Texture = null,
    IReadOnlyList<GlyphQuad>? Glyphs = null);

/// <summary>A complete, immutable description of one frame.</summary>
public sealed class DrawList
{
    public DrawList(
        int width,
        int height,
        IReadOnlyList<DrawCommand> commands,
        IReadOnlyList<NotDrawn> notDrawn,
        IReadOnlyList<TextCommand>? texts = null)
    {
        Width = width;
        Height = height;
        Commands = commands;
        NotDrawn = notDrawn;
        Texts = texts ?? Array.Empty<TextCommand>();
    }

    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<DrawCommand> Commands { get; }
    public IReadOnlyList<NotDrawn> NotDrawn { get; }
    /// <summary>Labels drawn after the quads (on top), in entity id order.</summary>
    public IReadOnlyList<TextCommand> Texts { get; }

    public static DrawList Empty(int width, int height) =>
        new(width, height, Array.Empty<DrawCommand>(), Array.Empty<NotDrawn>());
}
