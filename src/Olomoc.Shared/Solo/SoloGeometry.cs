using Olomoc.Online;

namespace Olomoc.Solo;

/// <summary>
/// Measures of the Block for the System (core rules, as the solo mode needs them): ranges from base edge
/// to base edge; engaged: in base contact or within the 1″ threat zone; an advance: a path of at most the
/// movement template's length (3″), neither on nor through terrain (zones aside) nor through another base,
/// turning round what is in the way; « directly toward »: ending where the distance to the target is the
/// smallest it can be (base contact if it can); a charge: an advance ending engaged with a target in
/// sight; the line of sight blocked by obstructing terrain.
/// </summary>
public static class SoloGeometry
{
    public const double Inch = TableManifest.MmPerInch;
    /// <summary>An advance: the movement template's length (75.4 mm, about 3″).</summary>
    public const double Advance = 75.4;
    /// <summary>The threat zone: engaged within 1″.</summary>
    public const double ThreatZone = Inch;
    /// <summary>A push: 1″ (the push template).</summary>
    public const double Push = Inch;
    /// <summary>Slack of the measures (mm): a base put in contact is not "overlapping".</summary>
    public const double Slack = 0.5;
    /// <summary>Step of the search for the furthest free position along a line (mm).</summary>
    private const double Step = 1;

    public static double EdgeDistance(BoardCog a, BoardCog b) => Point.Distance(a.At, b.At) - a.Radius - b.Radius;

    /// <summary>Base contact, or within the threat zone (1″).</summary>
    public static bool Engaged(BoardCog a, BoardCog b) => EdgeDistance(a, b) <= ThreatZone + Slack;

    public static bool Within(BoardCog a, BoardCog b, double inches) => EdgeDistance(a, b) <= inches * Inch + Slack;

    // ---- Line of sight ----

    /// <summary>
    /// <paramref name="from"/> sees <paramref name="to"/>: one of three lines between the bases (centre to
    /// centre, and both sides) crosses no terrain blocking the sight.
    /// </summary>
    public static bool InSight(SoloBoard board, BoardCog from, BoardCog to)
    {
        var blocking = board.Terrain.Where(t => t.BlocksSight).ToList();
        if (blocking.Count == 0) return true;
        var dir = (to.At - from.At).Unit;
        var side = new Point(-dir.Y, dir.X);
        var (rf, rt) = (from.Radius * 0.9, to.Radius * 0.9);
        (Point, Point)[] lines = [(from.At, to.At), (from.At + side * rf, to.At + side * rt), (from.At - side * rf, to.At - side * rt)];
        return lines.Any(l => blocking.All(t => !Crosses(l.Item1, l.Item2, t.Outline)));
    }

    // ---- Movement ----

    /// <summary>
    /// The base of <paramref name="mover"/> moved straight toward <paramref name="toward"/>, at most
    /// <paramref name="max"/> mm, stopping when its edge is <paramref name="stopAt"/> mm from the point
    /// (a target's radius: base contact; 0: the point itself): every free position along the way, the
    /// furthest first (nothing if it cannot move at all).
    /// </summary>
    public static IEnumerable<Point> Line(SoloBoard board, Point from, double radius, int pieceId, Point toward, double max, double stopAt)
    {
        var gap = Point.Distance(from, toward) - radius - stopAt;
        var dir = (toward - from).Unit;
        return Along(board, from, radius, pieceId, dir, Math.Min(max, gap));
    }

    /// <summary>Free positions of a base moved from <paramref name="from"/> in direction <paramref name="dir"/>, up to <paramref name="length"/> mm, the furthest first.</summary>
    public static IEnumerable<Point> Along(SoloBoard board, Point from, double radius, int pieceId, Point dir, double length)
    {
        if (length < Step / 2 || dir.Length < 0.5) yield break;
        // Positions from the furthest: a path blocked further on may be free closer.
        for (var d = length; d > 0; d -= Step)
        {
            var end = from + dir * d;
            if (Free(board, from, end, radius, pieceId)) yield return end;
        }
    }

    /// <summary>
    /// An advance (or any move of a System cog) directly toward a point: of the positions its path reaches
    /// (<see cref="Reach"/>), the closest to the point, not closer than <paramref name="stopAt"/> from it
    /// (a target's radius: base contact); within one quarter of the Block first when asked (Visites).
    /// Null: it cannot get closer.
    /// </summary>
    public static Point? MoveToward(SoloBoard board, BoardCog mover, Point toward, double stopAt, double max, bool quarter)
    {
        var start = Point.Distance(mover.At, toward);
        return Closest(board, mover, toward, stopAt, max, quarter,
            p => start - Point.Distance(p, toward) >= Step && Point.Distance(p, toward) - mover.Radius - stopAt >= -Slack);
    }

    /// <summary>
    /// A charge of <paramref name="mover"/> on <paramref name="target"/>: in sight, an advance directly
    /// toward it ending engaged, in base contact if it can. Null: impossible.
    /// </summary>
    public static Point? ChargeEnd(SoloBoard board, BoardCog mover, BoardCog target, bool quarter)
    {
        if (!InSight(board, mover, target)) return null;
        return Closest(board, mover, target.At, target.Radius, Advance, quarter,
            p => Point.Distance(p, mover.At) >= Step && Point.Distance(p, target.At) - mover.Radius - target.Radius <= ThreatZone + Slack);
    }

    /// <summary>
    /// A base pushed directly toward a point by <paramref name="length"/> mm at most (Influence putride),
    /// ending as close as it can, in base contact (<paramref name="stopAt"/>: the radius there) if it can.
    /// </summary>
    public static Point? PushToward(SoloBoard board, BoardCog pushed, Point toward, double stopAt, double length) =>
        MoveToward(board, pushed, toward, stopAt, length, false);

    /// <summary>
    /// A base placed straight toward a point by <paramref name="length"/> mm (Faille quantique), stopping in
    /// base contact (<paramref name="stopAt"/>: the radius there) or at an obstacle.
    /// </summary>
    public static Point? StraightToward(SoloBoard board, BoardCog pushed, Point toward, double stopAt, double length) =>
        Line(board, pushed.At, pushed.Radius, pushed.PieceId, toward, length, stopAt).Cast<Point?>().FirstOrDefault();

    /// <summary>A position fully within one quarter of the Block (its base not crossing the median lines).</summary>
    public static bool InQuarter(SoloBoard board, Point p, double radius) =>
        Math.Abs(p.X - board.Size / 2) >= radius && Math.Abs(p.Y - board.Size / 2) >= radius;

    /// <summary>Side of the grid of <see cref="Reach"/> (mm).</summary>
    private const double Cell = 2;

    /// <summary>
    /// Every position a base can reach by a path of at most <paramref name="max"/> mm, neither on nor through
    /// terrain nor through another base, turning round them, with the length of its path: an any-angle
    /// search (Theta*) on a grid of 2 mm. Each cell knows its clearance (how far the base's edge is from
    /// the nearest obstacle or the Block's edge); a straight path is free when every point of it, 1 mm
    /// apart at most, has room by the clearance of its cell less its distance to it (a distance cannot
    /// change faster than the point moves). Measured once per board.
    /// </summary>
    public static IReadOnlyList<Reached> Reach(SoloBoard board, BoardCog mover, double max)
    {
        if (board.Reachable.TryGetValue((mover.PieceId, max), out var known)) return known;
        var (start, radius) = (mover.At, mover.Radius);
        // What the base can meet on its way (a base it already overlaps: it may move away from it).
        var bases = board.Bases.Where(b => b.PieceId != mover.PieceId
            && Point.Distance(start, b.At) <= max + radius + b.Radius + Cell
            && Point.Distance(start, b.At) >= radius + b.Radius - Slack).ToList();
        // The terrain, each piece in a circle: far from it, the distance to the circle is enough (it is less).
        var terrain = board.Terrain.Where(t => SegmentPolygon(start, start, t.Outline) <= max + radius + Cell)
            .Select(t =>
            {
                var centre = new Point((t.Outline.Min(p => p.X) + t.Outline.Max(p => p.X)) / 2, (t.Outline.Min(p => p.Y) + t.Outline.Max(p => p.Y)) / 2);
                return (t.Outline, Centre: centre, Around: t.Outline.Max(p => Point.Distance(p, centre)));
            }).ToList();

        var n = (int)Math.Ceiling(max / Cell) + 1;
        var size = 2 * n + 1;
        Point At(int i, int j) => start + new Point((i - n) * Cell, (j - n) * Cell);
        // The clearance of a cell, measured the first time it is needed.
        var room = new double[size, size];
        for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++) room[i, j] = double.NaN;
        double Room(int i, int j)
        {
            if (!double.IsNaN(room[i, j])) return room[i, j];
            var p = At(i, j);
            var r = Math.Min(Math.Min(p.X, p.Y), Math.Min(board.Size - p.X, board.Size - p.Y)) - radius;
            foreach (var b in bases) r = Math.Min(r, Point.Distance(p, b.At) - b.Radius - radius);
            foreach (var (outline, centre, around) in terrain)
            {
                var far = Point.Distance(p, centre) - around - radius;
                r = Math.Min(r, far > 2 * Cell ? far : PointPolygon(p, outline) - radius);
            }
            return room[i, j] = r;
        }

        // The base can go straight from a to b: each point of the way has room enough. From a point, the
        // room it has (its cell's less its distance to it) is free all round: the next point to look at is
        // that far on (1 mm at least).
        bool Clear(Point a, Point b)
        {
            var length = Point.Distance(a, b);
            var dir = length < 1e-9 ? new Point(0, 0) : (b - a) * (1 / length);
            for (var t = 0.0; ; )
            {
                var p = a + dir * Math.Min(t, length);
                var (i, j) = ((int)Math.Round((p.X - start.X) / Cell) + n, (int)Math.Round((p.Y - start.Y) / Cell) + n);
                if (i < 0 || j < 0 || i >= size || j >= size) return false;
                var free = Room(i, j) - Point.Distance(p, At(i, j)) + Slack;
                if (free < 0) return false;
                if (t >= length) return true;
                t += Math.Max(free, Cell / 2);
            }
        }

        // Lazy Theta*: a cell is reached straight from the parent of the one before (any angle), and that
        // straight line is checked once, when the cell is taken; blocked, it comes from its best neighbour.
        var cost = new double[size, size];
        var parent = new (int I, int J)[size, size];
        var done = new bool[size, size];
        for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++) cost[i, j] = double.PositiveInfinity;
        var queue = new PriorityQueue<(int I, int J), double>();
        var reached = new List<Reached>();
        cost[n, n] = 0;
        parent[n, n] = (n, n);
        queue.Enqueue((n, n), 0);
        while (queue.TryDequeue(out var c, out var d))
        {
            if (done[c.I, c.J] || d > cost[c.I, c.J] + 1e-9) continue;
            var from = At(c.I, c.J);
            var up = parent[c.I, c.J];
            if (up != c && !Clear(At(up.I, up.J), from))
            {
                var (best, via) = (double.PositiveInfinity, c);
                for (var di = -1; di <= 1; di++)
                    for (var dj = -1; dj <= 1; dj++)
                    {
                        var (i, j) = (c.I + di, c.J + dj);
                        if (i < 0 || j < 0 || i >= size || j >= size || !done[i, j]) continue;
                        var length = cost[i, j] + Point.Distance(At(i, j), from);
                        if (length < best && Clear(At(i, j), from)) (best, via) = (length, (i, j));
                    }
                cost[c.I, c.J] = best;
                if (best > max) continue;
                parent[c.I, c.J] = up = via;
            }
            done[c.I, c.J] = true;
            reached.Add(new(from, cost[c.I, c.J]));
            var origin = At(up.I, up.J);
            for (var di = -1; di <= 1; di++)
                for (var dj = -1; dj <= 1; dj++)
                {
                    var (i, j) = (c.I + di, c.J + dj);
                    if ((di, dj) == (0, 0) || i < 0 || j < 0 || i >= size || j >= size || done[i, j]) continue;
                    var to = At(i, j);
                    var length = cost[up.I, up.J] + Point.Distance(origin, to);
                    // The step to the neighbour must be clear (its cell's clearance among them).
                    if (length > max || length >= cost[i, j] - 1e-9 || !Clear(from, to)) continue;
                    cost[i, j] = length;
                    parent[i, j] = up;
                    queue.Enqueue((i, j), length);
                }
        }
        return board.Reachable[(mover.PieceId, max)] = reached;
    }

    /// <summary>
    /// The position closest to <paramref name="toward"/> among those the base reaches (<see cref="Reach"/>,
    /// and straight toward it exactly) that <paramref name="keep"/> accepts: within one quarter of the Block
    /// first if asked and there is one; the closest finished straight toward the point (base contact exactly);
    /// exactly as close: the shortest path. Null: none.
    /// </summary>
    private static Point? Closest(SoloBoard board, BoardCog mover, Point toward, double stopAt, double max, bool quarter, Func<Point, bool> keep)
    {
        // Base contact and the slack of the measures inside it are as close: the shortest path decides.
        double To(Point p) => Math.Max(Point.Distance(p, toward), mover.Radius + stopAt);
        var straight = Line(board, mover.At, mover.Radius, mover.PieceId, toward, max, stopAt).Select(p => new Reached(p, Point.Distance(p, mover.At))).ToList();
        // Nothing in the way all along: no path gets closer than the straight line (unless a quarter is asked).
        var full = Math.Min(max, Point.Distance(mover.At, toward) - mover.Radius - stopAt);
        if (full < Step) return null;                                             // in contact already
        if (straight.Count > 0 && straight[0].Travelled >= full - Step / 2 && (!quarter || InQuarter(board, straight[0].At, mover.Radius)))
            return keep(straight[0].At) ? straight[0].At : null;
        var ends = Reach(board, mover, max).Concat(straight).Where(e => keep(e.At)).ToList();
        var inQuarter = quarter && ends.Any(e => InQuarter(board, e.At, mover.Radius));
        if (inQuarter) ends = ends.Where(e => InQuarter(board, e.At, mover.Radius)).ToList();
        if (ends.Count == 0) return null;
        // The grid is 2 mm wide: the closest ones finished straight toward the point, with what is left of the move.
        var best = ends.Min(e => To(e.At));
        var finished = ends.Where(e => To(e.At) <= best + 2 * Cell).ToList()
            .SelectMany(e => Line(board, e.At, mover.Radius, mover.PieceId, toward, max - e.Travelled, stopAt).Take(1)
                .Select(p => new Reached(p, e.Travelled + Point.Distance(e.At, p))))
            .Where(e => keep(e.At) && (!inQuarter || InQuarter(board, e.At, mover.Radius)));
        ends.AddRange(finished);
        best = ends.Min(e => To(e.At));
        return ends.Where(e => To(e.At) <= best + 1e-6).MinBy(e => e.Travelled).At;
    }

    /// <summary>
    /// A base can go from <paramref name="from"/> to <paramref name="to"/>: on the mat at the end, its path
    /// neither on nor through terrain, nor through another base.
    /// </summary>
    public static bool Free(SoloBoard board, Point from, Point to, double radius, int pieceId)
    {
        if (to.X < radius - Slack || to.Y < radius - Slack || to.X > board.Size - radius + Slack || to.Y > board.Size - radius + Slack) return false;
        foreach (var b in board.Bases)
            if (b.PieceId != pieceId && SegmentPoint(from, to, b.At) < radius + b.Radius - Slack
                && Point.Distance(from, b.At) >= radius + b.Radius - Slack)      // already touching at the start: may move away
                return false;
        foreach (var t in board.Terrain)
            if (SegmentPolygon(from, to, t.Outline) < radius - Slack) return false;
        return true;
    }

    // ---- Primitives ----

    private static double SegmentPoint(Point a, Point b, Point p)
    {
        var ab = b - a;
        var len = ab.Dot(ab);
        var t = len < 1e-9 ? 0 : Math.Clamp((p - a).Dot(ab) / len, 0, 1);
        return Point.Distance(a + ab * t, p);
    }

    private static double SegmentSegment(Point a, Point b, Point c, Point d) =>
        Intersect(a, b, c, d) ? 0 : Math.Min(Math.Min(SegmentPoint(a, b, c), SegmentPoint(a, b, d)), Math.Min(SegmentPoint(c, d, a), SegmentPoint(c, d, b)));

    /// <summary>Distance from a segment to a polygon (0 if it crosses it or lies inside).</summary>
    public static double SegmentPolygon(Point a, Point b, IReadOnlyList<Point> polygon)
    {
        if (Inside(a, polygon) || Inside(b, polygon)) return 0;
        var min = double.MaxValue;
        for (var i = 0; i < polygon.Count; i++)
            min = Math.Min(min, SegmentSegment(a, b, polygon[i], polygon[(i + 1) % polygon.Count]));
        return min;
    }

    /// <summary>Distance from a point to a polygon (0 inside it).</summary>
    private static double PointPolygon(Point p, IReadOnlyList<Point> polygon)
    {
        if (Inside(p, polygon)) return 0;
        var min = double.MaxValue;
        for (var i = 0; i < polygon.Count; i++)
            min = Math.Min(min, SegmentPoint(polygon[i], polygon[(i + 1) % polygon.Count], p));
        return min;
    }

    /// <summary>The segment crosses the polygon (or touches it).</summary>
    private static bool Crosses(Point a, Point b, IReadOnlyList<Point> polygon) => SegmentPolygon(a, b, polygon) <= 0;

    private static bool Inside(Point p, IReadOnlyList<Point> polygon)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var (pi, pj) = (polygon[i], polygon[j]);
            if (pi.Y > p.Y != pj.Y > p.Y && p.X < (pj.X - pi.X) * (p.Y - pi.Y) / (pj.Y - pi.Y) + pi.X) inside = !inside;
        }
        return inside;
    }

    private static bool Intersect(Point a, Point b, Point c, Point d)
    {
        double O(Point p, Point q, Point r) => (q - p).Cross(r - p);
        var (d1, d2, d3, d4) = (O(c, d, a), O(c, d, b), O(a, b, c), O(a, b, d));
        return (d1 > 0 && d2 < 0 || d1 < 0 && d2 > 0) && (d3 > 0 && d4 < 0 || d3 < 0 && d4 > 0);
    }
}
