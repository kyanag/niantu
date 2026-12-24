using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// Deterministic UI layout helpers: stack rows/columns, uniform grids and
/// anchored rects, then optionally write the result into entity
/// Position/Size. Pure float math on the inputs -- same rects in, same rects
/// out -- and layout is presentation: it enters snapshots only through the
/// Position/Size the game writes. Overflow past the area is never clipped or
/// wrapped (the caller decides); align is 0 = start, 1 = centre, 2 = end on
/// the cross axis.
/// </summary>
public static class UiLayout
{
    /// <summary>Lays out items left to right inside the area (cross axis: vertical).</summary>
    public static List<RectF> Row(in RectF area, float spacing, float padding, IReadOnlyList<Size> sizes, byte align = 0) =>
        Stack(area, spacing, padding, sizes, align, vertical: false);

    /// <summary>Lays out items top to bottom inside the area (cross axis: horizontal).</summary>
    public static List<RectF> Column(in RectF area, float spacing, float padding, IReadOnlyList<Size> sizes, byte align = 0) =>
        Stack(area, spacing, padding, sizes, align, vertical: true);

    /// <summary>
    /// Uniform grid inside the area: cells are the largest item's size, items
    /// place row-major at cell origins.
    /// </summary>
    public static List<RectF> Grid(
        in RectF area, int columns, float spacingX, float spacingY, IReadOnlyList<Size> sizes)
    {
        if (columns < 1)
            throw new GameQueryException($"ui layout: grid columns must be >= 1, got {columns}");

        var cellW = 0f;
        var cellH = 0f;
        foreach (var size in sizes)
        {
            if (size.W > cellW) cellW = size.W;
            if (size.H > cellH) cellH = size.H;
        }

        var rects = new List<RectF>(sizes.Count);
        for (var i = 0; i < sizes.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            rects.Add(new RectF(
                area.X + col * (cellW + spacingX),
                area.Y + row * (cellH + spacingY),
                sizes[i].W,
                sizes[i].H));
        }

        return rects;
    }

    /// <summary>Places a rect inside an area by per-axis alignment (0 = start, 1 = centre, 2 = end).</summary>
    public static RectF Anchor(in RectF area, in RectF rect, byte alignX, byte alignY)
    {
        var x = alignX == 1 ? area.X + (area.Width - rect.Width) / 2f
            : alignX == 2 ? area.Right - rect.Width
            : area.X;
        var y = alignY == 1 ? area.Y + (area.Height - rect.Height) / 2f
            : alignY == 2 ? area.Bottom - rect.Height
            : area.Y;
        return new RectF(x, y, rect.Width, rect.Height);
    }

    /// <summary>Writes placed rects into the entities' Position and Size.</summary>
    public static void Apply(World world, IReadOnlyList<Entity> entities, IReadOnlyList<RectF> rects)
    {
        if (entities.Count != rects.Count)
            throw new GameQueryException($"ui layout: {rects.Count} rects for {entities.Count} entities");

        for (var i = 0; i < entities.Count; i++)
        {
            world.Set(entities[i], new Position { X = rects[i].X, Y = rects[i].Y });
            world.Set(entities[i], new Size { W = rects[i].Width, H = rects[i].Height });
        }
    }

    private static List<RectF> Stack(
        in RectF area, float spacing, float padding, IReadOnlyList<Size> sizes, byte align, bool vertical)
    {
        var cursor = (vertical ? area.Y : area.X) + padding;
        var crossStart = (vertical ? area.X : area.Y) + padding;
        var crossAvail = (vertical ? area.Width : area.Height) - 2f * padding;

        var rects = new List<RectF>(sizes.Count);
        foreach (var size in sizes)
        {
            var crossSize = vertical ? size.W : size.H;
            var offset = align == 1 ? (crossAvail - crossSize) / 2f
                : align == 2 ? crossAvail - crossSize
                : 0f;

            rects.Add(vertical
                ? new RectF(crossStart + offset, cursor, size.W, size.H)
                : new RectF(cursor, crossStart + offset, size.W, size.H));
            cursor += (vertical ? size.H : size.W) + spacing;
        }

        return rects;
    }
}
