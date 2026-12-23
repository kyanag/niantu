using System.Text;

namespace Niantu.Cli;

/// <summary>
/// Text-art frame composer for the observation panel: downsamples rendered
/// pixels onto a character grid (luminance ramp, optional ANSI truecolor).
/// Observation only -- it consumes already-rendered pixels and never touches
/// simulation state.
/// </summary>
public static class TextFrame
{
    private const string Ramp = " .:-=+*#%@";

    /// <summary>
    /// Composes one frame as text. Characters are about twice as tall as they
    /// are wide, so cells sample 1:2 pixel blocks to keep the aspect ratio.
    /// </summary>
    public static string Compose(uint[] pixels, int width, int height, int columns, bool ansi)
    {
        var cols = Math.Clamp(columns, 16, width);
        var cellWidth = Math.Max(1, width / cols);
        var cellHeight = cellWidth * 2;
        var rows = Math.Max(1, height / cellHeight);
        var builder = new StringBuilder();

        for (var row = 0; row < rows; row++)
        {
            for (var col = 0; col < cols; col++)
            {
                long sumR = 0, sumG = 0, sumB = 0;
                var count = 0;
                var yEnd = Math.Min((row + 1) * cellHeight, height);
                var xEnd = Math.Min((col + 1) * cellWidth, width);
                for (var y = row * cellHeight; y < yEnd; y++)
                {
                    for (var x = col * cellWidth; x < xEnd; x++)
                    {
                        var pixel = pixels[y * width + x];
                        sumR += (pixel >> 24) & 0xFF;
                        sumG += (pixel >> 16) & 0xFF;
                        sumB += (pixel >> 8) & 0xFF;
                        count++;
                    }
                }

                if (count == 0)
                {
                    builder.Append(' ');
                    continue;
                }

                var r = (int)(sumR / count);
                var g = (int)(sumG / count);
                var b = (int)(sumB / count);
                var luminance = (r * 299 + g * 587 + b * 114) / 1000;
                var ch = Ramp[Math.Min(Ramp.Length - 1, luminance * Ramp.Length / 256)];

                if (ansi)
                    builder.Append("\x1b[38;2;").Append(r).Append(';').Append(g).Append(';').Append(b).Append('m');
                builder.Append(ch);
            }

            if (ansi) builder.Append("\x1b[0m");
            builder.Append('\n');
        }

        return builder.ToString();
    }
}
