using System.Buffers.Binary;
using Niantu.Abstractions;

namespace Niantu.Assets;

/// <summary>
/// Streaming RIFF/WAVE decoder (docs/audio-gaps-plan.md slice 1): PCM unsigned
/// 8-bit and signed 16/24/32-bit plus IEEE float 32-bit, any channel count,
/// normalized frame-by-frame to interleaved S16LE. Unknown chunks (LIST, fact,
/// ...) are skipped and the data chunk may appear before fmt; malformed files
/// fail with a name-tagged <see cref="InvalidDataException"/>. The stream is
/// owned and disposed with the decoder; <see cref="Rewind"/> replays from the
/// first frame for seamless looping.
/// </summary>
internal sealed class WavPcmStream : IPcmStream
{
    private const ushort FormatPcm = 1;
    private const ushort FormatIeeeFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    private readonly Stream _stream;
    private readonly string _name;
    private readonly long _dataOffset;
    private readonly int _totalFrames;
    private readonly int _inFrameBytes;
    private readonly int _outFrameBytes;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly int _bytesPerSample;
    private readonly bool _float;
    private int _framesRead;
    private byte[] _scratch = Array.Empty<byte>();
    private bool _disposed;

    private WavPcmStream(
        Stream stream,
        string name,
        long dataOffset,
        int totalFrames,
        int inFrameBytes,
        int outFrameBytes,
        int channels,
        int sampleRate,
        int bytesPerSample,
        bool isFloat)
    {
        _stream = stream;
        _name = name;
        _dataOffset = dataOffset;
        _totalFrames = totalFrames;
        _inFrameBytes = inFrameBytes;
        _outFrameBytes = outFrameBytes;
        _channels = channels;
        _sampleRate = sampleRate;
        _bytesPerSample = bytesPerSample;
        _float = isFloat;
    }

    public int SampleRate => _sampleRate;

    public int Channels => _channels;

    /// <summary>True when the head bytes are a RIFF/WAVE container.</summary>
    public static bool IsWav(ReadOnlySpan<byte> head) =>
        head.Length >= 12 &&
        head[..4].SequenceEqual("RIFF"u8) &&
        head.Slice(8, 4).SequenceEqual("WAVE"u8);

    /// <summary>Parses the WAVE chunk table and leaves the stream at the data.</summary>
    public static WavPcmStream Open(Stream stream, string name)
    {
        var header = new byte[12];
        ReadExact(stream, header, name, "RIFF header");
        if (!IsWav(header))
            throw new InvalidDataException($"{name}: not a RIFF/WAVE file");

        ushort formatTag = 0, channels = 0, bitsPerSample = 0, subFormat = 0;
        int sampleRate = 0;
        long dataOffset = -1, dataSize = -1;

        var chunkHeader = new byte[8];
        while (stream.Position + 8 <= stream.Length)
        {
            ReadExact(stream, chunkHeader, name, "chunk header");
            var id = chunkHeader.AsSpan(0, 4);
            var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4));
            var body = stream.Position;

            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16)
                    throw new InvalidDataException($"{name}: fmt chunk is smaller than 16 bytes");
                var fmt = new byte[Math.Min(size, 40)];
                ReadExact(stream, fmt, name, "fmt chunk");
                formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(0));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt.AsSpan(4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14));
                if (formatTag == FormatExtensible)
                {
                    if (size < 40)
                        throw new InvalidDataException($"{name}: extensible fmt chunk is smaller than 40 bytes");
                    subFormat = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(24));
                }
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataOffset = body;
                dataSize = size;
            }

            // Chunks are word-aligned: odd sizes carry one pad byte.
            stream.Seek(body + size + (size & 1), SeekOrigin.Begin);
        }

        if (formatTag == 0)
            throw new InvalidDataException($"{name}: no fmt chunk");
        if (dataOffset < 0 || dataSize < 0)
            throw new InvalidDataException($"{name}: no data chunk");

        var effectiveTag = formatTag == FormatExtensible ? subFormat : formatTag;
        if (effectiveTag != FormatPcm && effectiveTag != FormatIeeeFloat)
            throw new InvalidDataException(
                $"{name}: unsupported WAV format tag {effectiveTag}; supported: PCM (1) and IEEE float (3)");

        var isFloat = effectiveTag == FormatIeeeFloat;
        int bytesPerSample;
        if (isFloat)
        {
            if (bitsPerSample != 32)
                throw new InvalidDataException(
                    $"{name}: unsupported WAV bit depth {bitsPerSample} for float; supported: 32");
            bytesPerSample = 4;
        }
        else
        {
            bytesPerSample = bitsPerSample switch
            {
                8 => 1,
                16 => 2,
                24 => 3,
                32 => 4,
                _ => throw new InvalidDataException(
                    $"{name}: unsupported WAV bit depth {bitsPerSample}; supported: 8, 16, 24, 32")
            };
        }

        if (channels == 0)
            throw new InvalidDataException($"{name}: WAV channel count is zero");
        if (sampleRate <= 0)
            throw new InvalidDataException($"{name}: WAV sample rate is not positive");

        var inFrameBytes = channels * bytesPerSample;
        if (dataSize % inFrameBytes != 0)
            throw new InvalidDataException($"{name}: data chunk is not a whole number of frames");
        if (dataOffset + dataSize > stream.Length)
            throw new InvalidDataException($"{name}: data chunk is truncated");

        stream.Seek(dataOffset, SeekOrigin.Begin);
        return new WavPcmStream(
            stream, name, dataOffset,
            (int)(dataSize / inFrameBytes), inFrameBytes, 2 * channels,
            channels, sampleRate, bytesPerSample, isFloat);
    }

    public int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.Length < _outFrameBytes)
            throw new ArgumentException($"buffer must hold at least one {_channels}-channel frame", nameof(buffer));

        var frames = Math.Min(buffer.Length / _outFrameBytes, _totalFrames - _framesRead);
        if (frames <= 0) return 0;

        var inputBytes = frames * _inFrameBytes;
        if (_scratch.Length < inputBytes) _scratch = new byte[inputBytes];
        var raw = _scratch.AsSpan(0, inputBytes);
        ReadExact(_stream, raw, _name, "data chunk");
        _framesRead += frames;

        var output = buffer[..(frames * _outFrameBytes)];
        Convert(raw, output);
        return output.Length;
    }

    public void Rewind()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _stream.Seek(_dataOffset, SeekOrigin.Begin);
        _framesRead = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
    }

    private void Convert(ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (_bytesPerSample == 2 && !_float)
        {
            input.CopyTo(output); // S16LE passes through unchanged.
            return;
        }

        var samples = input.Length / _bytesPerSample;
        switch (_bytesPerSample)
        {
            case 1: // unsigned 8-bit PCM
                for (var i = 0; i < samples; i++)
                    BinaryPrimitives.WriteInt16LittleEndian(
                        output.Slice(i * 2, 2), (short)((input[i] - 128) << 8));
                break;
            case 2: // signed 16-bit PCM (float never has 2 bytes)
                for (var i = 0; i < samples; i++)
                    BinaryPrimitives.WriteInt16LittleEndian(
                        output.Slice(i * 2, 2),
                        BinaryPrimitives.ReadInt16LittleEndian(input.Slice(i * 2, 2)));
                break;
            case 3: // signed 24-bit PCM: keep the top 16 bits
                for (var i = 0; i < samples; i++)
                {
                    var value = input[i * 3] | (input[i * 3 + 1] << 8) | (input[i * 3 + 2] << 16);
                    if ((value & 0x800000) != 0) value |= unchecked((int)0xFF000000);
                    BinaryPrimitives.WriteInt16LittleEndian(output.Slice(i * 2, 2), (short)(value >> 8));
                }
                break;
            default: // 4 bytes: signed 32-bit PCM or IEEE float
                for (var i = 0; i < samples; i++)
                {
                    var bits = BinaryPrimitives.ReadInt32LittleEndian(input.Slice(i * 4, 4));
                    var sample = _float
                        ? PcmConvert.FloatToS16(BitConverter.Int32BitsToSingle(bits))
                        : (short)(bits >> 16);
                    BinaryPrimitives.WriteInt16LittleEndian(output.Slice(i * 2, 2), sample);
                }
                break;
        }
    }

    private static void ReadExact(Stream stream, Span<byte> buffer, string name, string what)
    {
        try
        {
            stream.ReadExactly(buffer);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException($"{name}: {what} is truncated", exception);
        }
    }
}
