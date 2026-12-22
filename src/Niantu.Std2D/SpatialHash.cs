using Niantu.Abstractions;

namespace Niantu.Std2D;

/// <summary>
/// Uniform-grid broad phase over axis-aligned bounds. Query results are
/// canonicalized (deduplicated, sorted ascending) so they never depend on
/// insertion order or on dictionary iteration order: the same set of shapes
/// always yields the same query output, on every platform.
/// </summary>
public sealed class SpatialHash
{
    private readonly float _cellSize;
    private readonly Dictionary<long, List<int>> _cells = new();
    private readonly Dictionary<int, RectF> _bounds = new();

    public SpatialHash(float cellSize)
    {
        if (float.IsNaN(cellSize) || cellSize <= 0f)
            throw new ArgumentOutOfRangeException(nameof(cellSize), "cell size must be > 0");
        _cellSize = cellSize;
    }

    public float CellSize => _cellSize;
    public int Count => _bounds.Count;

    /// <summary>Inserts or replaces one id.</summary>
    public void Insert(int id, in RectF bounds)
    {
        Remove(id);
        _bounds[id] = bounds;

        foreach (var (cellX, cellY) in CellsFor(bounds))
        {
            var key = CellKey(cellX, cellY);
            if (!_cells.TryGetValue(key, out var bucket))
            {
                bucket = new List<int>();
                _cells.Add(key, bucket);
            }
            bucket.Add(id);
        }
    }

    public bool Remove(int id)
    {
        if (!_bounds.Remove(id, out var bounds)) return false;

        foreach (var (cellX, cellY) in CellsFor(bounds))
        {
            var key = CellKey(cellX, cellY);
            if (!_cells.TryGetValue(key, out var bucket)) continue;
            bucket.Remove(id);
            if (bucket.Count == 0) _cells.Remove(key);
        }
        return true;
    }

    /// <summary>Ids whose bounds overlap the query rect, ascending.</summary>
    public IReadOnlyList<int> Query(in RectF bounds)
    {
        var hits = new List<int>();
        var seen = new HashSet<int>();
        foreach (var (cellX, cellY) in CellsFor(bounds))
        {
            if (!_cells.TryGetValue(CellKey(cellX, cellY), out var bucket)) continue;
            foreach (var id in bucket)
            {
                if (!seen.Add(id)) continue;
                if (_bounds[id].Intersects(bounds)) hits.Add(id);
            }
        }

        hits.Sort();
        return hits;
    }

    private IEnumerable<(int X, int Y)> CellsFor(RectF bounds)
    {
        var minX = (int)MathF.Floor(bounds.X / _cellSize);
        var minY = (int)MathF.Floor(bounds.Y / _cellSize);
        var maxX = (int)MathF.Floor((bounds.Right - 1e-6f) / _cellSize);
        var maxY = (int)MathF.Floor((bounds.Bottom - 1e-6f) / _cellSize);

        for (var cellY = minY; cellY <= maxY; cellY++)
        {
            for (var cellX = minX; cellX <= maxX; cellX++)
            {
                yield return (cellX, cellY);
            }
        }
    }

    private static long CellKey(int cellX, int cellY) => ((long)cellX << 32) ^ (uint)cellY;
}
