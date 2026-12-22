using Niantu.Abstractions;
using SdlApi = global::SDL.SDL3;
using SdlBlendMode = global::SDL.SDL_BlendMode;
using SdlFRect = global::SDL.SDL_FRect;
using SdlPixelFormat = global::SDL.SDL_PixelFormat;
using SdlRenderer = global::SDL.SDL_Renderer;
using SdlScaleMode = global::SDL.SDL_ScaleMode;
using SdlSurface = global::SDL.SDL_Surface;
using SdlTexture = global::SDL.SDL_Texture;
using SdlTextureAccess = global::SDL.SDL_TextureAccess;
using SdlLogicalPresentation = global::SDL.SDL_RendererLogicalPresentation;

namespace Niantu.Platform.SDL3;

public sealed class Sdl3RendererOptions
{
    /// <summary>Frame clear color, 0xRRGGBBAA. Keep in sync with SoftwareRenderer for parity.</summary>
    public uint Background { get; init; } = 0x0B1020FF;

    /// <summary>Texture assets for textured quads (missing textures fall back to flat colour).</summary>
    public TextureStore? Textures { get; init; }

    /// <summary>Scale the logical frame to the window by whole numbers only (no fractional blur).</summary>
    public bool IntegerScaling { get; init; }
}

/// <summary>
/// Draws one immutable <see cref="DrawList"/> through SDL3. Frames are
/// rasterized into an offscreen target at the logical resolution and presented
/// to the window with nearest-neighbour letterbox scaling.
///
/// Pixel rules mirror <c>Niantu.Headless.SoftwareRenderer</c> exactly (same
/// background, same floor/ceil pixel coverage, same alpha composition) so both
/// renderers can be asserted against each other frame by frame.
/// </summary>
public sealed unsafe class Sdl3Renderer : IRenderer, IDisposable
{
    private readonly SdlRenderer* _renderer;
    private readonly Sdl3RendererOptions _options;
    private readonly int _logicalWidth;
    private readonly int _logicalHeight;
    private readonly Dictionary<string, nint> _textureCache = new(StringComparer.Ordinal);
    private SdlTexture* _target;
    private int _width;
    private int _height;
    private bool _disposed;

    /// <summary>Diagnostics of the last Submit. The timing is CPU submit time;
    /// GPU work is not measured (no timer queries).</summary>
    public RenderStats LastStats { get; private set; }

    internal Sdl3Renderer(
        SdlRenderer* renderer,
        int logicalWidth,
        int logicalHeight,
        bool vsync,
        Sdl3RendererOptions options)
    {
        _renderer = renderer;
        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _options = options;

        if (!SdlApi.SDL_SetRenderVSync(_renderer, vsync ? 1 : 0))
            throw new InvalidOperationException($"SDL_SetRenderVSync failed: {SdlApi.SDL_GetError()}");

        EnsureTarget(logicalWidth, logicalHeight);
    }

    /// <summary>Name of the underlying SDL render driver, e.g. "direct3d11" or "software".</summary>
    public string Name => SdlApi.SDL_GetRendererName(_renderer) ?? "unknown";

    public int Width => _width;
    public int Height => _height;

    public void Submit(DrawList frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (frame.Width <= 0 || frame.Height <= 0)
            throw new ArgumentException("draw list dimensions must be positive", nameof(frame));

        if (frame.Width != _width || frame.Height != _height) EnsureTarget(frame.Width, frame.Height);

        // While the offscreen target is bound, draw in raw pixel coordinates.
        SetLogicalPresentation(disabled: true);
        SetTarget(_target);

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var background = _options.Background;
        ClearTo(background);

        var textured = 0;
        var drawCalls = 0;
        foreach (var command in frame.Commands)
        {
            Rasterize(command);
            drawCalls++;
            if (command.Textured) textured++;
        }

        // Text labels expand through the shared bitmap font: identical glyph
        // pixels to the software reference renderer.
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
            drawCalls,
            MeasureGpuDrain());

        SetTarget(null);
    }

    /// <summary>
    /// GPU drain proxy (SDL's 2D renderer has no timer query): read back one
    /// pixel so the queued frame must finish on the GPU before the readback
    /// returns. Includes readback/sync overhead; good for before/after
    /// comparisons, not absolute GPU occupancy.
    /// </summary>
    private double MeasureGpuDrain()
    {
        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        SetTarget(_target);
        var probe = SdlApi.SDL_RenderReadPixels(_renderer, null);
        SetTarget(null);
        if (probe is not null) SdlApi.SDL_DestroySurface(probe);
        return System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
    }

    /// <summary>Blits the last submitted frame into the window (letterboxed) and presents it.</summary>
    public void Present()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        SetTarget(null);
        SetLogicalPresentation(disabled: false);

        ColorBytes black = 0x000000FFu;
        SdlApi.SDL_SetRenderDrawColor(_renderer, black.R, black.G, black.B, black.A);
        SdlApi.SDL_RenderClear(_renderer);
        SdlApi.SDL_RenderTexture(_renderer, _target, null, null);
        SdlApi.SDL_RenderPresent(_renderer);
    }

    /// <summary>
    /// Reads back the last submitted frame as 0xRRGGBBAA words (same layout as
    /// SoftwareRenderer.Pixels), for frame-level assertions.
    /// </summary>
    public uint[] ReadbackRgba8888()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        SetTarget(_target);
        var surface = SdlApi.SDL_RenderReadPixels(_renderer, null);
        SetTarget(null);

        if (surface is null)
            throw new InvalidOperationException($"SDL_RenderReadPixels failed: {SdlApi.SDL_GetError()}");

        SdlSurface* owned = null;
        try
        {
            var source = surface;
            if (surface->format != SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888)
            {
                owned = SdlApi.SDL_ConvertSurface(surface, SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888);
                if (owned is null)
                    throw new InvalidOperationException($"SDL_ConvertSurface failed: {SdlApi.SDL_GetError()}");
                source = owned;
            }

            var pixels = new uint[_width * _height];
            var row = (uint*)source->pixels;
            var stride = source->pitch / sizeof(uint);
            for (var y = 0; y < _height; y++)
            {
                var line = row + y * stride;
                for (var x = 0; x < _width; x++) pixels[y * _width + x] = line[x];
            }
            return pixels;
        }
        finally
        {
            if (owned is not null) SdlApi.SDL_DestroySurface(owned);
            SdlApi.SDL_DestroySurface(surface);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var texture in _textureCache.Values) SdlApi.SDL_DestroyTexture((SdlTexture*)texture);
        _textureCache.Clear();
        if (_target is not null) SdlApi.SDL_DestroyTexture(_target);
        SdlApi.SDL_DestroyRenderer(_renderer);
    }

    private void Rasterize(DrawCommand command)
    {
        if (command.Alpha <= 0f) return;

        // Same pixel coverage as SoftwareRenderer: pixels touched by the rect.
        var minX = Math.Max(0, (int)MathF.Floor(command.Bounds.X));
        var minY = Math.Max(0, (int)MathF.Floor(command.Bounds.Y));
        var maxX = Math.Min(_width, (int)MathF.Ceiling(command.Bounds.Right));
        var maxY = Math.Min(_height, (int)MathF.Ceiling(command.Bounds.Bottom));
        if (minX >= maxX || minY >= maxY) return;

        // Textured quads blit through NEAREST sampling over the snapped rect;
        // missing textures fall back to the flat colour.
        if (command.Textured)
        {
            var texture = GetTexture(command.Texture!);
            if (texture is not null)
            {
                Blit(texture, command, minX, minY, maxX - minX, maxY - minY);
                return;
            }
        }

        var source = command.Color;
        var sourceAlpha = (int)(source & 0xFF);
        var alpha = (int)MathF.Round(command.Alpha * sourceAlpha);
        if (alpha <= 0) return;
        if (alpha > 255) alpha = 255;

        ColorBytes color = source;
        SdlApi.SDL_SetRenderDrawBlendMode(
            _renderer,
            alpha >= 255 ? SdlBlendMode.SDL_BLENDMODE_NONE : SdlBlendMode.SDL_BLENDMODE_BLEND);
        SdlApi.SDL_SetRenderDrawColor(_renderer, color.R, color.G, color.B, (byte)alpha);

        SdlFRect rect = new() { x = minX, y = minY, w = maxX - minX, h = maxY - minY };
        SdlApi.SDL_RenderFillRect(_renderer, &rect);
    }

    private void Blit(SdlTexture* texture, in DrawCommand command, int x, int y, int width, int height)
    {
        SdlFRect source;
        SdlFRect* sourcePtr = null;
        if (command.Source.Width > 0f && command.Source.Height > 0f)
        {
            source = new SdlFRect
            {
                x = command.Source.X,
                y = command.Source.Y,
                w = command.Source.Width,
                h = command.Source.Height
            };
            sourcePtr = &source;
        }

        SdlFRect destination = new() { x = x, y = y, w = width, h = height };
        var alphaByte = (byte)Math.Clamp((int)MathF.Round(command.Alpha * 255f), 0, 255);
        SdlApi.SDL_SetTextureScaleMode(texture, SdlScaleMode.SDL_SCALEMODE_NEAREST);
        SdlApi.SDL_SetTextureBlendMode(texture, SdlBlendMode.SDL_BLENDMODE_BLEND);
        SdlApi.SDL_SetTextureAlphaMod(texture, alphaByte);
        SdlApi.SDL_RenderTexture(_renderer, texture, sourcePtr, &destination);
    }

    private SdlTexture* GetTexture(string name)
    {
        if (_textureCache.TryGetValue(name, out var cached)) return (SdlTexture*)cached;

        var data = _options.Textures?.TryGet(name);
        if (data is null) return null;

        var texture = SdlApi.SDL_CreateTexture(
            _renderer,
            SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888,
            SdlTextureAccess.SDL_TEXTUREACCESS_STATIC,
            data.Width,
            data.Height);
        if (texture is null) return null;

        var buffer = new uint[data.Width * data.Height];
        data.CopyTo(buffer);
        fixed (uint* pixels = buffer)
        {
            SdlApi.SDL_UpdateTexture(texture, null, (IntPtr)pixels, data.Width * sizeof(uint));
        }

        SdlApi.SDL_SetTextureScaleMode(texture, SdlScaleMode.SDL_SCALEMODE_NEAREST);
        _textureCache[name] = (nint)texture;
        return texture;
    }

    private void EnsureTarget(int width, int height)
    {
        if (_target is not null)
        {
            SdlApi.SDL_DestroyTexture(_target);
            _target = null;
        }

        _target = SdlApi.SDL_CreateTexture(
            _renderer,
            SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888,
            SdlTextureAccess.SDL_TEXTUREACCESS_TARGET,
            width,
            height);
        if (_target is null)
            throw new InvalidOperationException($"SDL_CreateTexture failed: {SdlApi.SDL_GetError()}");

        SdlApi.SDL_SetTextureScaleMode(_target, SdlScaleMode.SDL_SCALEMODE_NEAREST);
        _width = width;
        _height = height;
    }

    private void ClearTo(uint color)
    {
        ColorBytes bytes = color;
        SdlApi.SDL_SetRenderDrawColor(_renderer, bytes.R, bytes.G, bytes.B, bytes.A);
        SdlApi.SDL_RenderClear(_renderer);
    }

    private void SetTarget(SdlTexture* texture)
    {
        if (!SdlApi.SDL_SetRenderTarget(_renderer, texture))
            throw new InvalidOperationException($"SDL_SetRenderTarget failed: {SdlApi.SDL_GetError()}");
    }

    private void SetLogicalPresentation(bool disabled)
    {
        var mode = disabled
            ? SdlLogicalPresentation.SDL_LOGICAL_PRESENTATION_DISABLED
            : _options.IntegerScaling
                ? SdlLogicalPresentation.SDL_LOGICAL_PRESENTATION_INTEGER_SCALE
                : SdlLogicalPresentation.SDL_LOGICAL_PRESENTATION_LETTERBOX;
        if (!SdlApi.SDL_SetRenderLogicalPresentation(_renderer, _logicalWidth, _logicalHeight, mode))
            throw new InvalidOperationException($"SDL_SetRenderLogicalPresentation failed: {SdlApi.SDL_GetError()}");
    }

    private readonly record struct ColorBytes(byte R, byte G, byte B, byte A)
    {
        public static implicit operator ColorBytes(uint rgba) => new(
            (byte)((rgba >> 24) & 0xFF),
            (byte)((rgba >> 16) & 0xFF),
            (byte)((rgba >> 8) & 0xFF),
            (byte)(rgba & 0xFF));
    }
}
