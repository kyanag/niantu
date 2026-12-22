using Niantu.Abstractions;

namespace Niantu.Headless;

/// <summary>Renderer stub that keeps frames for tests and inspection.</summary>
public sealed class RecordingRenderer : IRenderer
{
    public DrawList? LastFrame { get; private set; }
    public List<DrawList> Frames { get; } = new();
    public bool KeepAllFrames { get; set; }

    public void Submit(DrawList frame)
    {
        LastFrame = frame;
        if (KeepAllFrames) Frames.Add(frame);
    }
}
