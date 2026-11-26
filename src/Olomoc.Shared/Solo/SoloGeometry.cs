using Olomoc.Online;

namespace Olomoc.Solo;

/// <summary>
/// Measures of the Block for the System (core rules, as the solo mode needs them): ranges from base edge
/// to base edge; engaged: in base contact or within the 1″ threat zone; an advance: the length of the
/// movement template (3″), straight, neither base nor template on or through terrain (zones aside), nor
/// through another base, stopping in base contact; a charge: an advance ending engaged with a target in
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
    /// An advance (or any straight move of a System cog) toward a point: directly if it gets closer, else
    /// the least turned direction (15° steps) that does; positions within one quarter of the Block first
    /// when asked (Visites). Null: it cannot get closer.
    /// </summary>
    public static Point? MoveToward(SoloBoard board, BoardCog mover, Point toward, double stopAt, double max, bool quarter)
    {
        var start = Point.Distance(mover.At, toward);
        var straight = Pick(board, Line(board, mover.At, mover.Radius, mover.PieceId, toward, max, stopAt), mover.Radius, quarter);
        if (straight is { } s && start - Point.Distance(s, toward) >= Step) return s;
        // Blocked: turn a little, as little as possible, to get round the obstacle.
        var dir = (toward - mover.At).Unit;
        foreach (var angle in new[] { 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90 })
        {
            var turned = dir.Rotate(angle);
            var gap = Math.Min(max, start - mover.Radius - stopAt);
            var best = Pick(board, Along(board, mover.At, mover.Radius, mover.PieceId, turned, gap)
                .Where(p => Point.Distance(p, toward) - mover.Radius - stopAt >= -Slack), mover.Radius, quarter);
            if (best is { } b && start - Point.Distance(b, toward) >= Step) return b;
        }
        return straight;
    }

    /// <summary>
    /// A charge of <paramref name="mover"/> on <paramref name="target"/>: in sight, an advance (straight,
    /// toward it) ending engaged, in base contact if it can. Null: impossible.
    /// </summary>
    public static Point? ChargeEnd(SoloBoard board, BoardCog mover, BoardCog target, bool quarter)
    {
        if (!InSight(board, mover, target)) return null;
        var ends = Line(board, mover.At, mover.Radius, mover.PieceId, target.At, Advance, target.Radius)
            .Where(p => Point.Distance(p, target.At) - mover.Radius - target.Radius <= ThreatZone + Slack);
        return Pick(board, ends, mover.Radius, quarter);
    }

    /// <summary>
    /// A base pushed or placed straight toward a point by <paramref name="length"/> mm (Influence putride,
    /// Faille quantique), stopping in base contact (<paramref name="stopAt"/>: the radius there) or at an obstacle.
    /// </summary>
    public static Point? PushToward(SoloBoard board, BoardCog pushed, Point toward, double stopAt, double length) =>
        Line(board, pushed.At, pushed.Radius, pushed.PieceId, toward, length, stopAt).Cast<Point?>().FirstOrDefault();

    /// <summary>A position fully within one quarter of the Block (its base not crossing the median lines).</summary>
    public static bool InQuarter(SoloBoard board, Point p, double radius) =>
        Math.Abs(p.X - board.Size / 2) >= radius && Math.Abs(p.Y - board.Size / 2) >= radius;

    // The furthest position, or the furthest within a quarter if there is one and it is asked.
    private static Point? Pick(SoloBoard board, IEnumerable<Point> positions, double radius, bool quarter)
    {
        var list = positions.ToList();
        if (list.Count == 0) return null;
        return quarter && list.Where(p => InQuarter(board, p, radius)).Cast<Point?>().FirstOrDefault() is { } q ? q : list[0];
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

    public static double SegmentPoint(Point a, Point b, Point p)
    {
        var ab = b - a;
        var len = ab.Dot(ab);
        var t = len < 1e-9 ? 0 : Math.Clamp((p - a).Dot(ab) / len, 0, 1);
        return Point.Distance(a + ab * t, p);
    }

    public static double SegmentSegment(Point a, Point b, Point c, Point d) =>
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

    /// <summary>The segment crosses the polygon (or touches it).</summary>
    public static bool Crosses(Point a, Point b, IReadOnlyList<Point> polygon) => SegmentPolygon(a, b, polygon) <= 0;

    public static bool Inside(Point p, IReadOnlyList<Point> polygon)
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
