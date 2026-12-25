using Niantu.Abstractions;
using NLayer;

namespace Niantu.Assets;

/// <summary>
/// Streaming MPEG audio decoder (docs/audio-gaps-plan.md slice 3) on NLayer
/// (MIT, pure managed): Layer I/II/III (MP3 included) frames decode on demand,
/// so long tracks never sit in memory whole. Output is interleaved S16LE like
/// every other source; <see cref="Rewind"/> seeks back to the first sample
/// (NLayer resets its end-of-stream state on seek) for seamless looping. The
/// stream is owned and disposed with the decoder.
/// </summary>
internal sealed class Mp3PcmStream : IPcmStream
{
    private readonly Stream _stream;
    private readonly MpegFile _file;
    private readonly int _channels;
    private float[] _scratch = Array.Empty<float>();
    private bool _disposed;

    private Mp3PcmStream(Stream stream, MpegFile file)
    {
        _stream = stream;
        _file = file;
        _channels = file.Channels;
    }

    public int SampleRate => _file.SampleRate;

    public int Channels => _channels;

    /// <summary>True when the head bytes look like MPEG audio (ID3 tag or frame sync).</summary>
    public static bool IsMp3(ReadOnlySpan<byte> head) =>
        head.Length >= 3 &&
        (head[..3].SequenceEqual("ID3"u8) ||
         (head[0] == 0xFF && (head[1] & 0xE0) == 0xE0));

    /// <summary>Opens an MPEG audio stream; fails cleanly on corrupt payloads.</summary>
    public static Mp3PcmStream Open(Stream stream, string name)
    {
        MpegFile file;
        try
        {
            file = new MpegFile(stream);
        }
        catch (Exception exception)
        {
            stream.Dispose();
            throw new InvalidDataException(
                $"{name}: MP3 data cannot be decoded ({exception.Message}); expected MPEG audio", exception);
        }

        if (file.Channels <= 0 || file.SampleRate <= 0)
        {
            file.Dispose();
            stream.Dispose();
            throw new InvalidDataException($"{name}: MP3 stream reports no playable audio");
        }
        return new Mp3PcmStream(stream, file);
    }

    public int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frameBytes = 2 * _channels;
        if (buffer.Length < frameBytes)
            throw new ArgumentException($"buffer must hold at least one {_channels}-channel frame", nameof(buffer));

        var frames = buffer.Length / frameBytes;
        var samples = frames * _channels;
        if (_scratch.Length < samples) _scratch = new float[samples];
        var read = _file.ReadSamples(_scratch, 0, samples);
        if (read <= 0) return 0;

        // Trim any partial frame so the S16LE output stays frame-aligned.
        read -= read % _channels;
        if (read <= 0) return 0;
        PcmConvert.FloatsToS16(_scratch.AsSpan(0, read), buffer[..(read * 2)]);
        return read * 2;
    }

    public void Rewind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _file.Position = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _file.Dispose(); // constructed over an external stream: leaves it open
        _stream.Dispose();
    }
}
