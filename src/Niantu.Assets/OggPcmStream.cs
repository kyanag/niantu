using Niantu.Abstractions;
using NVorbis;

namespace Niantu.Assets;

/// <summary>
/// Streaming OGG Vorbis decoder (docs/audio-gaps-plan.md slice 2) on NVorbis
/// (MIT, pure managed): compressed frames are decoded on demand instead of
/// loading the whole track, so music memory stays bounded. Output is
/// interleaved S16LE like every other source; <see cref="Rewind"/> restarts by
/// rebuilding the reader at the container start, which replays byte-identical
/// audio for seamless looping. The stream is owned and disposed with the
/// decoder.
/// </summary>
internal sealed class OggPcmStream : IPcmStream
{
    private readonly Stream _stream;
    private readonly long _origin;
    private readonly string _name;
    private VorbisReader _reader;
    private float[] _scratch = Array.Empty<float>();
    private bool _disposed;

    private OggPcmStream(Stream stream, long origin, string name, VorbisReader reader)
    {
        _stream = stream;
        _origin = origin;
        _name = name;
        _reader = reader;
    }

    public int SampleRate => _reader.SampleRate;

    public int Channels => _reader.Channels;

    /// <summary>True when the head bytes are an Ogg container.</summary>
    public static bool IsOgg(ReadOnlySpan<byte> head) =>
        head.Length >= 4 && head[..4].SequenceEqual("OggS"u8);

    /// <summary>Opens a Vorbis stream; fails cleanly on non-Vorbis Ogg payloads.</summary>
    public static OggPcmStream Open(Stream stream, string name)
    {
        var origin = stream.Position;
        VorbisReader reader;
        try
        {
            reader = OpenReader(stream, name);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        return new OggPcmStream(stream, origin, name, reader);
    }

    public int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frameBytes = 2 * _reader.Channels;
        if (buffer.Length < frameBytes)
            throw new ArgumentException($"buffer must hold at least one {_reader.Channels}-channel frame", nameof(buffer));

        var frames = buffer.Length / frameBytes;
        var samples = frames * _reader.Channels;
        if (_scratch.Length < samples) _scratch = new float[samples];
        var read = _reader.ReadSamples(_scratch, 0, samples);
        if (read <= 0) return 0;

        // Trim any partial frame so the S16LE output stays frame-aligned.
        read -= read % _reader.Channels;
        if (read <= 0) return 0;
        PcmConvert.FloatsToS16(_scratch.AsSpan(0, read), buffer[..(read * 2)]);
        return read * 2;
    }

    public void Rewind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _reader.Dispose();
        _stream.Seek(_origin, SeekOrigin.Begin);
        _reader = OpenReader(_stream, _name);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _reader.Dispose();
        _stream.Dispose(); // the reader leaves the stream open; we own it
    }

    private static VorbisReader OpenReader(Stream stream, string name)
    {
        try
        {
            return new VorbisReader(stream, closeOnDispose: false);
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"{name}: OGG data cannot be decoded ({exception.Message}); expected OGG Vorbis", exception);
        }
    }
}
