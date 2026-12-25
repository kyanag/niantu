using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>
/// Audio decoding for sound and music assets. Formats are detected by content,
/// not extension: RIFF/WAVE (PCM 8/16/24/32-bit, IEEE float), OGG Vorbis and
/// MPEG audio (MP3) (docs/audio-gaps-plan.md). Everything decodes to the
/// engine's interleaved S16LE PCM. Two shapes: <see cref="Decode"/> for short
/// cues (whole clip) and <see cref="OpenStream"/> for music (streamed, bounded
/// memory). Decoding is deterministic for a fixed input and library version;
/// audio stays host content and never enters snapshots or the state hash.
/// </summary>
public static class AudioLoader
{
    /// <summary>Recognised audio file extensions in resolution order (content decides the format; this is directory-scan hygiene).</summary>
    public static readonly string[] AudioExtensions =
    {
        ".wav", ".ogg", ".mp3"
    };

    /// <summary>Decodes whole audio bytes (format auto-detected) into an S16LE clip.</summary>
    public static PcmAudio Decode(byte[] data, string name)
    {
        if (data is null || data.Length == 0)
            throw new InvalidDataException($"{name}: audio data is empty");

        using var stream = OpenStream(data, name);
        var frameBytes = 2 * stream.Channels;
        var chunks = new List<byte[]>();
        var buffer = new byte[16 * 1024 / frameBytes * frameBytes];
        int read;
        var total = 0;
        while ((read = stream.Read(buffer)) > 0)
        {
            var chunk = new byte[read];
            buffer.AsSpan(0, read).CopyTo(chunk);
            chunks.Add(chunk);
            total += read;
        }

        var samples = new byte[total];
        var offset = 0;
        foreach (var chunk in chunks)
        {
            chunk.CopyTo(samples, offset);
            offset += chunk.Length;
        }

        if (total == 0)
            throw new InvalidDataException($"{name}: no audio samples decoded");

        return new PcmAudio(name, stream.SampleRate, stream.Channels, samples);
    }

    /// <summary>Loads and decodes an audio file; the clip name is the file name.</summary>
    public static PcmAudio LoadFile(string path, string? name = null)
    {
        var clipName = name ?? Path.GetFileNameWithoutExtension(path);
        return Decode(File.ReadAllBytes(path), clipName);
    }

    /// <summary>
    /// Opens a streaming S16LE source over in-memory bytes (format auto-detected).
    /// The source owns its buffers only; the input array is not mutated.
    /// </summary>
    public static IPcmStream OpenStream(byte[] data, string name)
    {
        if (data is null || data.Length == 0)
            throw new InvalidDataException($"{name}: audio data is empty");
        return Open(new MemoryStream(data, writable: false), name);
    }

    /// <summary>Opens a streaming S16LE source over a file (format auto-detected).</summary>
    public static IPcmStream OpenFile(string path, string? name = null)
    {
        var clipName = name ?? Path.GetFileNameWithoutExtension(path);
        return Open(File.OpenRead(path), clipName);
    }

    /// <summary>Opens a streaming S16LE source over any seekable stream (ownership passes to the source).</summary>
    public static IPcmStream Open(Stream stream, string name)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("audio streams must be readable and seekable", nameof(stream));

        var head = new byte[Math.Min(64, (int)Math.Min(stream.Length, 64))];
        var read = stream.Read(head, 0, head.Length);
        stream.Seek(0, SeekOrigin.Begin);
        var sniff = head.AsSpan(0, read);

        if (WavPcmStream.IsWav(sniff))
            return WavPcmStream.Open(stream, name);
        if (OggPcmStream.IsOgg(sniff))
            return OggPcmStream.Open(stream, name);
        if (Mp3PcmStream.IsMp3(sniff))
            return Mp3PcmStream.Open(stream, name);

        stream.Dispose();
        throw new InvalidDataException(
            $"{name}: audio data cannot be decoded ({read} bytes); " +
            "supported formats: WAV (PCM 8/16/24/32-bit, IEEE float), OGG Vorbis, MP3");
    }
}
