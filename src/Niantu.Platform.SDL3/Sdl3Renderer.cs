using Niantu.Abstractions;
using Niantu.Headless;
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
    /// <summary>Frame clear color, 0xRRGGBBAA, filled by the shared software rasterizer (see SoftwareRenderer.DefaultBackground).</summary>
    public uint Background { get; init; } = 0x0B1020FF;

    /// <summary>Texture assets for textured quads (missing textures fall back to flat colour).</summary>
    public TextureStore? Textures { get; init; }

    /// <summary>Scale the logical frame to the window by whole numbers only (no fractional blur).</summary>
    public bool IntegerScaling { get; init; }
}

/// <summary>
/// Draws one immutable <see cref="DrawList"/> through SDL3. Frames are
/// rasterized by the shared CPU reference (<c>Niantu.Headless.SoftwareRenderer</c>)
/// and uploaded to an offscreen target at the logical resolution, then
/// presented to the window with nearest-neighbour letterbox scaling.
///
/// Because rasterization is delegated, the pixels are identical to the
/// reference renderer by construction -- axis-aligned and rotated quads alike --
/// and the frame-level readback assertions verify the upload/present path.
/// </summary>
public sealed unsafe class Sdl3Renderer : IRenderer, IDisposable
{
    private readonly SdlRenderer* _renderer;
    private readonly Sdl3RendererOptions _options;
    private readonly int _logicalWidth;
    private readonly int _logicalHeight;
    private readonly SoftwareRenderer _software;
    private SdlTexture* _target;
    private SdlTexture* _frame;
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
        _software = new SoftwareRenderer(logicalWidth, logicalHeight, options.Textures, options.Background);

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

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        // Rasterize through the shared CPU reference renderer: the pixels are
        // identical to SoftwareRenderer by construction (rotated quads included).
        _software.Submit(frame);

        // While the offscreen target is bound, upload and composite in raw
        // pixel coordinates.
        SetLogicalPresentation(disabled: true);
        UploadFrame();

        var stats = _software.LastStats;
        LastStats = new RenderStats(
            System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
            stats.Commands,
            stats.TexturedQuads,
            stats.TextRuns,
            stats.GlyphRects,
            stats.DrawCalls,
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
        if (_frame is not null) SdlApi.SDL_DestroyTexture(_frame);
        if (_target is not null) SdlApi.SDL_DestroyTexture(_target);
        SdlApi.SDL_DestroyRenderer(_renderer);
    }

    /// <summary>Uploads the shared rasterizer's pixels and composites them into the offscreen target.</summary>
    private void UploadFrame()
    {
        var pixels = _software.Pixels;
        fixed (uint* source = pixels)
        {
            if (!SdlApi.SDL_UpdateTexture(_frame, null, (IntPtr)source, _width * sizeof(uint)))
                throw new InvalidOperationException($"SDL_UpdateTexture failed: {SdlApi.SDL_GetError()}");
        }

        SetTarget(_target);
        SdlApi.SDL_RenderTexture(_renderer, _frame, null, null);
    }

    private void EnsureTarget(int width, int height)
    {
        if (_target is not null)
        {
            SdlApi.SDL_DestroyTexture(_target);
            _target = null;
        }
        if (_frame is not null)
        {
            SdlApi.SDL_DestroyTexture(_frame);
            _frame = null;
        }

        _target = SdlApi.SDL_CreateTexture(
            _renderer,
            SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888,
            SdlTextureAccess.SDL_TEXTUREACCESS_TARGET,
            width,
            height);
        if (_target is null)
            throw new InvalidOperationException($"SDL_CreateTexture failed: {SdlApi.SDL_GetError()}");

        _frame = SdlApi.SDL_CreateTexture(
            _renderer,
            SdlPixelFormat.SDL_PIXELFORMAT_RGBA8888,
            SdlTextureAccess.SDL_TEXTUREACCESS_STATIC,
            width,
            height);
        if (_frame is null)
            throw new InvalidOperationException($"SDL_CreateTexture failed: {SdlApi.SDL_GetError()}");

        SdlApi.SDL_SetTextureScaleMode(_target, SdlScaleMode.SDL_SCALEMODE_NEAREST);
        SdlApi.SDL_SetTextureScaleMode(_frame, SdlScaleMode.SDL_SCALEMODE_NEAREST);
        SdlApi.SDL_SetTextureBlendMode(_frame, SdlBlendMode.SDL_BLENDMODE_NONE);
        _width = width;
        _height = height;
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
