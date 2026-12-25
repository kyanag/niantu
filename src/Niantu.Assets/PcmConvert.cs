using System.Buffers.Binary;

namespace Niantu.Assets;

/// <summary>
/// Sample-format normalization shared by the audio decoders: every container
/// (WAV, OGG, MP3) reduces to interleaved S16LE through here, so playback sees
/// one shape and one rounding rule (docs/audio-gaps-plan.md).
/// </summary>
internal static class PcmConvert
{
    /// <summary>
    /// Clamps a float sample to [-1, 1] and scales it to signed 16-bit
    /// (scale 32768, clamped: 1.0 maps to 32767, -1.0 to -32768).
    /// </summary>
    public static short FloatToS16(float sample)
    {
        if (sample > 1f) sample = 1f;
        else if (sample < -1f) sample = -1f;
        var scaled = (int)(sample * 32768f);
        if (scaled > 32767) scaled = 32767;
        else if (scaled < -32768) scaled = -32768;
        return (short)scaled;
    }

    /// <summary>Writes interleaved float samples as S16LE.</summary>
    public static void FloatsToS16(ReadOnlySpan<float> samples, Span<byte> destination)
    {
        if (destination.Length < samples.Length * 2)
            throw new ArgumentException("destination is too small", nameof(destination));
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(i * 2, 2), FloatToS16(samples[i]));
    }
}
