using OggVorbisEncoder;

namespace Niantu.Tests;

/// <summary>
/// Test-only OGG Vorbis fixture generator (OggVorbisEncoder, MIT): encodes a
/// deterministic sine clip at run time so audio decode tests need no binary
/// fixtures checked in and no ffmpeg. The Ogg serial is fixed, so the
/// container bytes are reproducible for a fixed input.
/// </summary>
internal static class OggFixture
{
    private const int WriteBufferSize = 512;

    public static byte[] Sine(int sampleRate, int channels, float frequency, float durationSeconds, float volume = 0.2f)
    {
        var frames = (int)(durationSeconds * sampleRate);
        var samples = new float[channels][];
        for (var channel = 0; channel < channels; channel++)
            samples[channel] = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var sample = volume * MathF.Sin((float)i / sampleRate * MathF.PI * 2f * frequency);
            for (var channel = 0; channel < channels; channel++)
                samples[channel][i] = sample;
        }

        return Encode(samples, sampleRate, channels);
    }

    private static byte[] Encode(float[][] samples, int sampleRate, int channels)
    {
        using var output = new MemoryStream();
        var info = VorbisInfo.InitVariableBitRate(channels, sampleRate, 0.5f);
        var oggStream = new OggStream(42); // fixed serial: reproducible bytes

        var comments = new Comments();
        comments.AddTag("ARTIST", "NIANTU");

        oggStream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        oggStream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(comments));
        oggStream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        FlushPages(oggStream, output, force: true);

        var processingState = ProcessingState.Create(info);
        for (var readIndex = 0; readIndex < samples[0].Length; readIndex += WriteBufferSize)
        {
            var length = Math.Min(WriteBufferSize, samples[0].Length - readIndex);
            processingState.WriteData(samples, length, readIndex);
            while (!oggStream.Finished && processingState.PacketOut(out var packet))
            {
                oggStream.PacketIn(packet);
                FlushPages(oggStream, output, force: false);
            }
        }

        processingState.WriteEndOfStream();
        while (!oggStream.Finished && processingState.PacketOut(out var packet))
        {
            oggStream.PacketIn(packet);
            FlushPages(oggStream, output, force: false);
        }
        FlushPages(oggStream, output, force: true);
        return output.ToArray();
    }

    private static void FlushPages(OggStream oggStream, Stream output, bool force)
    {
        while (oggStream.PageOut(out var page, force))
        {
            output.Write(page.Header, 0, page.Header.Length);
            output.Write(page.Body, 0, page.Body.Length);
        }
    }
}
