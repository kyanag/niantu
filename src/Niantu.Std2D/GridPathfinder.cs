namespace Niantu.Std2D;

/// <summary>Options for <see cref="GridPathfinder"/> searches.
/// Defaults: 4-connected, unlimited expansion budget.</summary>
public readonly record struct GridPathOptions(bool AllowDiagonal = false, int MaxExpansions = 0);

/// <summary>
/// Deterministic grid A* (docs/engine-gaps-plan.md slice 5): a pure function
/// over a walkable grid -- the same grid and endpoints always produce the
/// same path, on every platform, and nothing here is snapshot state. Integer
/// costs only (10 straight, 14 diagonal), no floating point anywhere in the
/// search. Open-set ties resolve by f, then h, then y, then x, then insertion
/// order -- a strict total order, so the result never depends on heap
/// internals. Diagonal steps never cut corners (both adjacent orthogonal
/// cells must be walkable). The path list is cleared first and filled with
/// start..goal inclusive; "no path" (unwalkable or out-of-bounds endpoint,
/// disconnected goal, blown budget) returns false and leaves the list empty.
/// </summary>
public static class GridPathfinder
{
    private const int StraightCost = 10;
    private const int DiagonalCost = 14;

    private static readonly (int X, int Y)[] StraightDirs = { (0, -1), (1, 0), (0, 1), (-1, 0) };
    private static readonly (int X, int Y)[] DiagonalDirs = { (1, -1), (1, 1), (-1, 1), (-1, -1) };

    /// <summary>
    /// A* over a multi-layer tile stack: a cell is walkable when no
    /// collision-enabled layer has a tile there (the same composite the
    /// collision solver uses).
    /// </summary>
    public static bool FindPath(
        TilemapLayers tiles, int startX, int startY, int goalX, int goalY,
        List<(int X, int Y)> path, GridPathOptions options = default)
    {
        if (tiles is null) throw new ArgumentNullException(nameof(tiles));
        var walkable = new bool[tiles.Width * tiles.Height];
        for (var y = 0; y < tiles.Height; y++)
        for (var x = 0; x < tiles.Width; x++)
            walkable[y * tiles.Width + x] = !tiles.SolidAt(x, y);
        return FindPath(walkable, tiles.Width, tiles.Height, startX, startY, goalX, goalY, path, options);
    }

    /// <summary>
    /// A* over a row-major walkable grid (index = y * width + x).
    /// </summary>
    public static bool FindPath(
        bool[] walkable, int width, int height, int startX, int startY, int goalX, int goalY,
        List<(int X, int Y)> path, GridPathOptions options = default)
    {
        if (walkable is null) throw new ArgumentNullException(nameof(walkable));
        if (path is null) throw new ArgumentNullException(nameof(path));
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "grid dimensions must be positive");
        if (walkable.Length != width * height)
            throw new ArgumentException($"walkable array must have {width * height} entries", nameof(walkable));

        path.Clear();
        if (!InBounds(startX, startY, width, height) || !InBounds(goalX, goalY, width, height)) return false;
        if (!walkable[startY * width + startX] || !walkable[goalY * width + goalX]) return false;

        if (startX == goalX && startY == goalY)
        {
            path.Add((startX, startY));
            return true;
        }

        var gScore = new int[width * height];
        Array.Fill(gScore, int.MaxValue);
        var parent = new int[width * height];
        Array.Fill(parent, -1);
        var closed = new bool[width * height];

        long sequence = 0;
        var open = new PriorityQueue<(int X, int Y), PathPriority>();
        var startIndex = startY * width + startX;
        gScore[startIndex] = 0;
        open.Enqueue((startX, startY), Priority(0, startX, startY, goalX, goalY, options.AllowDiagonal, sequence++));

        var expansions = 0;
        while (open.TryDequeue(out var node, out _))
        {
            var index = node.Y * width + node.X;
            if (closed[index]) continue;
            closed[index] = true;

            expansions++;
            if (options.MaxExpansions > 0 && expansions > options.MaxExpansions) return false;

            if (node.X == goalX && node.Y == goalY)
            {
                for (var at = index; at != -1; at = parent[at])
                    path.Add((at % width, at / width));
                path.Reverse();
                return true;
            }

            var baseCost = gScore[index];
            for (var pass = 0; pass < 2; pass++)
            {
                if (pass == 1 && !options.AllowDiagonal) break;
                var dirs = pass == 0 ? StraightDirs : DiagonalDirs;
                var stepCost = pass == 0 ? StraightCost : DiagonalCost;
                foreach (var (dx, dy) in dirs)
                {
                    var nextX = node.X + dx;
                    var nextY = node.Y + dy;
                    if (!InBounds(nextX, nextY, width, height)) continue;
                    if (!walkable[nextY * width + nextX]) continue;

                    // Diagonal steps never cut corners: both orthogonal
                    // neighbours of the corner must be walkable.
                    if (dx != 0 && dy != 0 &&
                        (!walkable[node.Y * width + node.X + dx] || !walkable[(node.Y + dy) * width + node.X]))
                        continue;

                    var nextIndex = nextY * width + nextX;
                    if (closed[nextIndex]) continue;
                    var tentative = baseCost + stepCost;
                    if (tentative >= gScore[nextIndex]) continue;

                    gScore[nextIndex] = tentative;
                    parent[nextIndex] = index;
                    open.Enqueue((nextX, nextY), Priority(tentative, nextX, nextY, goalX, goalY, options.AllowDiagonal, sequence++));
                }
            }
        }
        return false;
    }

    private static bool InBounds(int x, int y, int width, int height) =>
        x >= 0 && y >= 0 && x < width && y < height;

    /// <summary>Octile distance (8-connected) or Manhattan (4-connected), scaled by the step costs.</summary>
    private static int Heuristic(int x, int y, int goalX, int goalY, bool diagonal)
    {
        var dx = Math.Abs(goalX - x);
        var dy = Math.Abs(goalY - y);
        if (!diagonal) return StraightCost * (dx + dy);
        var min = Math.Min(dx, dy);
        var max = Math.Max(dx, dy);
        return DiagonalCost * min + StraightCost * (max - min);
    }

    /// <summary>Open-set priority for a node reached with cost <paramref name="g"/>: f = g + h.</summary>
    private static PathPriority Priority(
        int g, int x, int y, int goalX, int goalY, bool diagonal, long sequence)
    {
        var h = Heuristic(x, y, goalX, goalY, diagonal);
        return new PathPriority(g + h, h, y, x, sequence);
    }

    /// <summary>
    /// Strict total order for the open set: f, then h, then y, then x, then
    /// insertion sequence (deterministic regardless of heap internals).
    /// </summary>
    private readonly struct PathPriority : IComparable<PathPriority>
    {
        private readonly int _f;
        private readonly int _h;
        private readonly int _y;
        private readonly int _x;
        private readonly long _sequence;

        public PathPriority(int f, int h, int y, int x, long sequence)
        {
            _f = f;
            _h = h;
            _y = y;
            _x = x;
            _sequence = sequence;
        }

        public int CompareTo(PathPriority other)
        {
            var byF = _f.CompareTo(other._f);
            if (byF != 0) return byF;
            var byH = _h.CompareTo(other._h);
            if (byH != 0) return byH;
            var byY = _y.CompareTo(other._y);
            if (byY != 0) return byY;
            var byX = _x.CompareTo(other._x);
            if (byX != 0) return byX;
            return _sequence.CompareTo(other._sequence);
        }
    }
}
