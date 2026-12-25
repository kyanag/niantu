namespace Niantu.Abstractions;

/// <summary>
/// One decoded PCM audio clip: interleaved S16LE frames (little-endian signed
/// 16-bit, channel-interleaved) plus the source sample rate and channel count.
/// Audio is host content like textures: it never enters snapshots or the state
/// hash. Decoders from every supported container (WAV, OGG, MP3) normalize to
/// this one shape so playback paths never branch on format.
/// </summary>
public sealed class PcmAudio
{
    private readonly byte[] _samples;

    /// <param name="name">Clip name (asset/cue name), used in error messages.</param>
    /// <param name="sampleRate">Frames per second (positive).</param>
    /// <param name="channels">Channel count (positive); frames are interleaved.</param>
    /// <param name="samples">Interleaved S16LE bytes; a whole number of frames.</param>
    public PcmAudio(string name, int sampleRate, int channels, byte[] samples)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("clip name is required", nameof(name));
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "sample rate must be positive");
        if (channels <= 0)
            throw new ArgumentOutOfRangeException(nameof(channels), "channel count must be positive");
        if (samples is null || samples.Length % (2 * channels) != 0)
            throw new ArgumentException($"samples must be a whole number of {channels}-channel S16LE frames", nameof(samples));

        Name = name;
        SampleRate = sampleRate;
        Channels = channels;
        _samples = samples;
    }

    public string Name { get; }

    /// <summary>Frames per second of the decoded audio.</summary>
    public int SampleRate { get; }

    /// <summary>Interleaved channel count.</summary>
    public int Channels { get; }

    /// <summary>Number of sample frames (one frame = one sample per channel).</summary>
    public int FrameCount => _samples.Length / (2 * Channels);

    /// <summary>Interleaved S16LE sample bytes.</summary>
    public ReadOnlySpan<byte> Samples => _samples;

    /// <summary>Copies the sample data (for playback APIs).</summary>
    public void CopyTo(Span<byte> destination) => _samples.CopyTo(destination);
}

/// <summary>
/// A streaming interleaved S16LE PCM source, for playing long tracks without
/// decoding them whole into memory (docs/audio-gaps-plan.md). Readers pull
/// frame-aligned chunks until <see cref="Read"/> returns 0; <see cref="Rewind"/>
/// restarts at the first frame for seamless looping.
/// </summary>
public interface IPcmStream : IDisposable
{
    /// <summary>Frames per second of the audio.</summary>
    int SampleRate { get; }

    /// <summary>Interleaved channel count.</summary>
    int Channels { get; }

    /// <summary>
    /// Fills <paramref name="buffer"/> with as many whole frames as fit and are
    /// available (S16LE interleaved, same layout as <see cref="PcmAudio.Samples"/>).
    /// Returns the number of bytes written; 0 means end of stream. The buffer
    /// must hold at least one frame.
    /// </summary>
    int Read(Span<byte> buffer);

    /// <summary>Restarts at the first frame. Idempotent at end of stream.</summary>
    void Rewind();
}

/// <summary>
/// Music playback policy over an <see cref="IPcmStream"/>: a looping source
/// rewinds transparently at end of stream so a host can keep pulling chunks
/// forever (seamless BGM), while a one-shot source reports end once and stops
/// (docs/audio-gaps-plan.md). <see cref="Finished"/> tells the host when a
/// one-shot is exhausted or a looping source is empty.
/// </summary>
public sealed class LoopingPcmStream : IPcmStream
{
    private readonly IPcmStream _source;
    private readonly bool _loop;

    public LoopingPcmStream(IPcmStream source, bool loop)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _loop = loop;
    }

    public int SampleRate => _source.SampleRate;

    public int Channels => _source.Channels;

    /// <summary>True once a one-shot source is exhausted (or a looping source is empty).</summary>
    public bool Finished { get; private set; }

    public int Read(Span<byte> buffer)
    {
        if (Finished) return 0;
        var read = _source.Read(buffer);
        if (read > 0) return read;
        if (!_loop)
        {
            Finished = true;
            return 0;
        }

        _source.Rewind();
        var replayed = _source.Read(buffer);
        if (replayed <= 0)
        {
            Finished = true; // empty source: never spin on rewind
            return 0;
        }
        return replayed;
    }

    public void Rewind()
    {
        _source.Rewind();
        Finished = false;
    }

    public void Dispose() => _source.Dispose();
}
