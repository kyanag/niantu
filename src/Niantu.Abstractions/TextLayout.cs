using System;
using System.Collections.Generic;

namespace Niantu.Abstractions;

/// <summary>
/// Deterministic text layout over a <see cref="FontAtlas"/>: measuring,
/// wrapping (CJK line-break rules with basic kinsoku, ASCII word breaks),
/// alignment and glyph placement. All metrics are integers, so the same text
/// lays out byte-identical on every platform. Positions are unscaled pixels
/// multiplied by the integer scale, matching the 8x8 path's scale contract.
/// </summary>
public static class TextLayout
{
    // Kinsoku: a line must not start with closing punctuation and must not end
    // with opening punctuation. Small fixed sets keep the rule deterministic
    // and cheap; extend as sample games need more.
    private const string NoLineStart = "，。、！？；：）】」』”’…—·";
    private const string NoLineEnd = "（【「『“‘";

    /// <summary>Laid-out text extent in pixels (scale applied).</summary>
    public static (float Width, float Height) Measure(
        string text, FontAtlas font, int scale, float wrapWidth, float lineSpacing)
    {
        if (scale < 1) scale = 1;
        var lines = Wrap(text, font, scale, wrapWidth);
        var widest = 0;
        foreach (var line in lines)
            widest = Math.Max(widest, LineWidth(line, font));
        var height = lines.Count == 0
            ? 0
            : lines.Count * font.LineHeight + (lines.Count - 1) * lineSpacing;
        return (widest * scale, height * scale);
    }

    /// <summary>
    /// Places every glyph of the wrapped text with its top-left at (x, y);
    /// alignment offsets each line horizontally inside the wrap width (or the
    /// widest line when not wrapping). Missing codepoints use the atlas tofu
    /// glyph (codepoint 0) or an empty-source box the renderer draws hollow.
    /// </summary>
    public static void Place(
        string text,
        FontAtlas font,
        int scale,
        float wrapWidth,
        byte align,
        float lineSpacing,
        float x,
        float y,
        ICollection<GlyphQuad> output)
    {
        if (scale < 1) scale = 1;
        var lines = Wrap(text, font, scale, wrapWidth);
        var widest = 0;
        foreach (var line in lines)
            widest = Math.Max(widest, LineWidth(line, font));

        var boxWidth = wrapWidth > 0 ? (int)wrapWidth : widest;
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var lineWidth = LineWidth(line, font);
            var offsetX = align switch
            {
                1 => (boxWidth - lineWidth) / 2,
                2 => boxWidth - lineWidth,
                _ => 0
            };
            if (offsetX < 0) offsetX = 0;

            var lineY = y + lineIndex * (font.LineHeight + lineSpacing) * scale;
            var penX = x + offsetX * scale;
            foreach (var codepoint in line)
            {
                var glyph = font.Find(codepoint) ?? font.Find(0);
                if (glyph is null)
                {
                    // Tofu box: an empty source draws a hollow rectangle.
                    var advance = font.DefaultAdvance;
                    output.Add(new GlyphQuad(
                        new RectF(penX, lineY, Math.Max(1, advance - 1) * scale, (font.LineHeight - 2) * scale),
                        default));
                }
                else
                {
                    var box = glyph.Value;
                    output.Add(new GlyphQuad(
                        new RectF(
                            penX + box.OffsetX * scale,
                            lineY + box.OffsetY * scale,
                            box.W * scale,
                            box.H * scale),
                        new RectF(box.X, box.Y, box.W, box.H)));
                }

                penX += (glyph?.Advance ?? font.DefaultAdvance) * scale;
            }
        }
    }

    /// <summary>
    /// Greedy wrap into visual lines of codepoints. Break opportunities: after
    /// ASCII spaces, between CJK characters (with kinsoku restrictions) and at
    /// explicit '\n'. An overlong word with no break opportunity hard-breaks.
    /// </summary>
    private static List<List<int>> Wrap(string text, FontAtlas font, int scale, float wrapWidth)
    {
        var lines = new List<List<int>>();
        var current = new List<int>();
        var width = 0;
        var limit = wrapWidth > 0 ? (int)wrapWidth : int.MaxValue;

        void NewLine()
        {
            lines.Add(current);
            current = new List<int>();
            width = 0;
        }

        for (var index = 0; index < text.Length; index++)
        {
            var codepoint = text[index];
            if (codepoint == '\n')
            {
                NewLine();
                continue;
            }

            var advance = (font.Find(codepoint)?.Advance ?? font.DefaultAdvance) * scale;
            if (width + advance > limit && current.Count > 0)
            {
                var breakAt = BreakPoint(current);
                var carry = current.GetRange(breakAt, current.Count - breakAt);
                current.RemoveRange(breakAt, current.Count - breakAt);
                width = LineWidth(current, font) * scale;
                lines.Add(current);
                current = carry;
                width = LineWidth(current, font) * scale;
            }

            current.Add(codepoint);
            width += advance;
        }

        lines.Add(current);
        return lines;
    }

    /// <summary>
    /// Where to split the overlong line: after the last space, or before the
    /// last character that may start a line (CJK), skipping kinsoku-forbidden
    /// positions. Returns the split index (chars before it stay on the line).
    /// </summary>
    private static int BreakPoint(List<int> line)
    {
        for (var i = line.Count - 1; i > 0; i--)
        {
            var here = line[i];
            var before = line[i - 1];
            if (before == ' ') return i;                       // after a space
            if (IsCjk(before) && IsCjk(here) && CanStartLine(here) && !EndsLine(before))
                return i;
        }

        return line.Count; // no break opportunity: hard-break after the line
    }

    /// <summary>Trailing spaces do not count toward the aligned line width.</summary>
    private static int LineWidth(List<int> line, FontAtlas font)
    {
        var width = 0;
        var end = line.Count;
        while (end > 0 && line[end - 1] == ' ') end--;
        for (var i = 0; i < end; i++)
            width += font.Find(line[i])?.Advance ?? font.DefaultAdvance;
        return width;
    }

    private static bool CanStartLine(int codepoint) =>
        NoLineStart.IndexOf((char)codepoint) < 0;

    private static bool EndsLine(int codepoint) =>
        NoLineEnd.IndexOf((char)codepoint) >= 0;

    private static bool IsCjk(int codepoint) =>
        codepoint >= 0x2E80 && codepoint <= 0x9FFF   // radicals, kana, CJK unified
        || codepoint >= 0xF900 && codepoint <= 0xFAFF // compatibility ideographs
        || codepoint >= 0xFF00 && codepoint <= 0xFF65 // fullwidth forms
        || codepoint >= 0x3000 && codepoint <= 0x303F; // CJK punctuation
}
