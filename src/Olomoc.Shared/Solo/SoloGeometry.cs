using Olomoc.Online;

namespace Olomoc.Solo;

/// <summary>
/// Measures of the Block for the System (core rules, as the solo mode needs them): ranges from base edge
/// to base edge; engaged: in base contact or within the 1″ threat zone; a move (rulebook p.7): the
/// movement template laid against the base, flat on the Block and on no base, marker nor terrain (zones
/// aside), the base put anywhere touching it (at most the template's length and the base's size), or the
/// push template the same way, or a move of at most the base's size; a push: with the push template;
/// « directly toward »: ending where the distance to the target is the smallest it can be (base contact
/// if it can); a charge: a move ending engaged with a target in sight; the line of sight blocked by
/// obstructing terrain.
/// </summary>
public static class SoloGeometry
{
    public const double Inch = TableManifest.MmPerInch;
    /// <summary>The threat zone: engaged within 1″.</summary>
    public const double ThreatZone = Inch;
    /// <summary>Slack of the measures (mm): a base put in contact is not "overlapping".</summary>
    public const double Slack = 0.5;
    /// <summary>Step of the search for the furthest free position along a line (mm).</summary>
    private const double Step = 1;

    /// <summary>A movement template: a capsule of <paramref name="Length"/> × <paramref name="Width"/> mm (a disc: both the same).</summary>
    public readonly record struct Template(double Length, double Width)
    {
        /// <summary>Radius of its rounded ends.</summary>
        public double Half => Width / 2;
        /// <summary>From the centre of one end to the other's.</summary>
        public double Axis => Length - Width;
    }

    /// <summary>The movement template (olomoc-table.json, "move"): a stadium of 75.4 × 31.3 mm.</summary>
    public static readonly Template MoveTemplate = new(75.4, 31.3);
    /// <summary>The push template ("push"): a disc of 25 mm.</summary>
    public static readonly Template PushTemplate = new(25, 25);

    /// <summary>A template laid on the Block: the centres of its two ends (a disc: the same point), their radius.</summary>
    public readonly record struct Laid(Point A, Point B, double Half);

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
    /// A move (an advance, or any move of a System cog) directly toward a point: with the movement template,
    /// the push template or by the base's size at most, ending as close to the point as it can, not closer
    /// than <paramref name="stopAt"/> from it (a target's radius: base contact); within one quarter of the
    /// Block first when asked (Visites). Null: it cannot get closer.
    /// </summary>
    public static Point? MoveToward(SoloBoard board, BoardCog mover, Point toward, double stopAt, bool quarter)
    {
        var start = Point.Distance(mover.At, toward);
        return Closest(board, mover, toward, stopAt, [MoveTemplate, PushTemplate], small: true, quarter,
            p => start - Point.Distance(p, toward) >= Step && Point.Distance(p, toward) - mover.Radius - stopAt >= -Slack);
    }

    /// <summary>
    /// A charge of <paramref name="mover"/> on <paramref name="target"/>: in sight, a move directly toward
    /// it ending engaged, in base contact if it can. Null: impossible.
    /// </summary>
    public static Point? ChargeEnd(SoloBoard board, BoardCog mover, BoardCog target, bool quarter)
    {
        if (!InSight(board, mover, target)) return null;
        return Closest(board, mover, target.At, target.Radius, [MoveTemplate, PushTemplate], small: true, quarter,
            p => Point.Distance(p, mover.At) >= Step && Point.Distance(p, target.At) - mover.Radius - target.Radius <= ThreatZone + Slack);
    }

    /// <summary>
    /// A base pushed directly toward a point (Influence putride): with the push template, ending as close
    /// as it can, in base contact (<paramref name="stopAt"/>: the radius there) if it can.
    /// </summary>
    public static Point? PushToward(SoloBoard board, BoardCog pushed, Point toward, double stopAt)
    {
        var start = Point.Distance(pushed.At, toward);
        return Closest(board, pushed, toward, stopAt, [PushTemplate], small: false, false,
            p => start - Point.Distance(p, toward) >= Step && Point.Distance(p, toward) - pushed.Radius - stopAt >= -Slack);
    }

    /// <summary>
    /// A base placed straight toward a point by <paramref name="length"/> mm (Faille quantique), stopping in
    /// base contact (<paramref name="stopAt"/>: the radius there) or at an obstacle.
    /// </summary>
    public static Point? StraightToward(SoloBoard board, BoardCog pushed, Point toward, double stopAt, double length) =>
        Line(board, pushed.At, pushed.Radius, pushed.PieceId, toward, length, stopAt).Cast<Point?>().FirstOrDefault();

    /// <summary>A position fully within one quarter of the Block (its base not crossing the median lines).</summary>
    public static bool InQuarter(SoloBoard board, Point p, double radius) =>
        Math.Abs(p.X - board.Size / 2) >= radius && Math.Abs(p.Y - board.Size / 2) >= radius;

    // Angles in degrees: the template's axis every 5°; where the base touches its near end, every 15° of
    // that end's outer half; the positions round its far end, every 30° (the closest to a target is
    // measured exactly: these are for when it is taken, or out of the quarter asked).
    private const int AxisStep = 5, ContactStep = 15, OutlineStep = 30;

    /// <summary>
    /// The ways a template can be laid against the base of <paramref name="mover"/>: its axis every 5°, the
    /// base touching its near end (a capsule: anywhere on that end's outer half, every 15°); entirely on
    /// the Block, over no base, objective nor solid terrain (zones aside).
    /// </summary>
    public static IReadOnlyList<Laid> Lay(SoloBoard board, BoardCog mover, Template template) => Layout(board, mover, template).Laid;

    /// <summary>
    /// The positions a base reaches with a template (<see cref="Lay"/>), the distance moved with each: around
    /// each way of laying it (its far end every 30°, its sides), free. Measured once per board.
    /// </summary>
    public static IReadOnlyList<Reached> Reach(SoloBoard board, BoardCog mover, Template template) => Layout(board, mover, template).Ends;

    private static SoloBoard.Layout Layout(SoloBoard board, BoardCog mover, Template template)
    {
        if (board.Layouts.TryGetValue((mover.PieceId, template), out var known)) return known;
        var reach = mover.Radius + template.Half;
        var laid = new List<Laid>();
        var (from, to) = template.Axis > 0 ? (-90, 90) : (0, 0);
        for (var angle = 0; angle < 360; angle += AxisStep)
        {
            var axis = new Point(1, 0).Rotate(angle);
            for (var contact = from; contact <= to; contact += ContactStep)
            {
                var a = mover.At + axis.Rotate(contact) * reach;
                var l = new Laid(a, a + axis * template.Axis, template.Half);
                if (CanLay(board, l, mover.PieceId)) laid.Add(l);
            }
        }
        var ends = laid.SelectMany(l => Around(l, mover.Radius))
            .Where(p => FreeAt(board, p, mover.Radius, mover.PieceId))
            .Select(p => new Reached(p, Point.Distance(mover.At, p))).ToList();
        return board.Layouts[(mover.PieceId, template)] = new(laid, ends);
    }

    /// <summary>
    /// The position closest to <paramref name="toward"/> among those the base reaches (with each template
    /// given: round each way of laying it, and the closest to the point there exactly; with
    /// <paramref name="small"/>, straight toward it by the base's size at most) that <paramref name="keep"/>
    /// accepts: within one quarter of the Block first if asked and there is one; exactly as close (base
    /// contact): the shortest move. Null: none.
    /// </summary>
    private static Point? Closest(SoloBoard board, BoardCog mover, Point toward, double stopAt, Template[] templates, bool small, bool quarter, Func<Point, bool> keep)
    {
        var apart = mover.Radius + stopAt;
        Reached To(Point p) => new(p, Point.Distance(mover.At, p));
        var ends = new List<Reached>();
        foreach (var template in templates)
        {
            ends.AddRange(Reach(board, mover, template));
            ends.AddRange(Lay(board, mover, template).SelectMany(l => Nearest(l, mover.Radius, toward, apart))
                .Where(p => FreeAt(board, p, mover.Radius, mover.PieceId)).Select(To));
        }
        if (small) ends.AddRange(Line(board, mover.At, mover.Radius, mover.PieceId, toward, 2 * mover.Radius, stopAt).Take(1).Select(To));
        ends = ends.Where(e => keep(e.At)).ToList();
        if (quarter && ends.Any(e => InQuarter(board, e.At, mover.Radius))) ends = ends.Where(e => InQuarter(board, e.At, mover.Radius)).ToList();
        if (ends.Count == 0) return null;
        // Base contact and the slack of the measures inside it are as close: the shortest move decides.
        double Gap(Point p) => Math.Max(Point.Distance(p, toward), apart);
        var best = ends.Min(e => Gap(e.At));
        return ends.Where(e => Gap(e.At) <= best + 1e-6).MinBy(e => e.Travelled).At;
    }

    // A template laid flat, entirely on the Block, over no base nor objective (the mover's own aside) nor solid terrain.
    private static bool CanLay(SoloBoard board, Laid l, int pieceId)
    {
        double low = l.Half - Slack, high = board.Size - l.Half + Slack;
        if (Math.Min(Math.Min(l.A.X, l.A.Y), Math.Min(l.B.X, l.B.Y)) < low || Math.Max(Math.Max(l.A.X, l.A.Y), Math.Max(l.B.X, l.B.Y)) > high) return false;
        foreach (var b in board.Bases)
            if (b.PieceId != pieceId && SegmentPoint(l.A, l.B, b.At) < b.Radius + l.Half - Slack) return false;
        foreach (var t in board.Terrain)
            if (SegmentPoint(l.A, l.B, t.Centre) - t.Around < l.Half && Near(l.A, l.B, t.Outline, l.Half - Slack)) return false;
        return true;
    }

    // Where a base touches a laid template, beyond where it stands: round its far end every 30° and at the
    // middle of its sides (a disc: all round it).
    private static IEnumerable<Point> Around(Laid l, double radius)
    {
        var r = radius + l.Half;
        var length = Point.Distance(l.A, l.B);
        if (length < 1e-9)
        {
            for (var angle = 0; angle < 360; angle += OutlineStep) yield return l.A + new Point(r, 0).Rotate(angle);
            yield break;
        }
        var axis = (l.B - l.A) * (1 / length);
        for (var angle = -90; angle <= 90; angle += OutlineStep) yield return l.B + axis.Rotate(angle) * r;
        var (middle, side) = ((l.A + l.B) * 0.5, new Point(-axis.Y, axis.X) * r);
        yield return middle + side;
        yield return middle - side;
    }

    // Where a base touching a laid template is closest to a point, its centre not nearer than `apart` to it:
    // straight from the template toward the point; where that is nearer, the places exactly `apart` away
    // (round its ends, along its sides).
    private static IEnumerable<Point> Nearest(Laid l, double radius, Point toward, double apart)
    {
        var r = radius + l.Half;
        var foot = Foot(l.A, l.B, toward);
        var off = toward - foot;
        if (off.Length - r >= apart)
        {
            yield return foot + off.Unit * r;
            yield break;
        }
        var length = Point.Distance(l.A, l.B);
        if (length < 1e-9)
        {
            foreach (var p in Circles(l.A, r, toward, apart)) yield return p;
            yield break;
        }
        var axis = (l.B - l.A) * (1 / length);
        foreach (var p in Circles(l.B, r, toward, apart))
            if ((p - l.B).Dot(axis) >= 0) yield return p;
        foreach (var p in Circles(l.A, r, toward, apart))
            if ((p - l.A).Dot(axis) <= 0) yield return p;
        var side = new Point(-axis.Y, axis.X) * r;
        foreach (var p in LineCircle(l.A + side, axis, length, toward, apart)) yield return p;
        foreach (var p in LineCircle(l.A - side, axis, length, toward, apart)) yield return p;
    }

    /// <summary>
    /// A base can go from <paramref name="from"/> to <paramref name="to"/>: on the mat at the end, its path
    /// neither on nor through terrain, nor through another base.
    /// </summary>
    public static bool Free(SoloBoard board, Point from, Point to, double radius, int pieceId)
    {
        if (!OnMat(board, to, radius)) return false;
        foreach (var b in board.Bases)
            if (b.PieceId != pieceId && SegmentPoint(from, to, b.At) < radius + b.Radius - Slack
                && Point.Distance(from, b.At) >= radius + b.Radius - Slack)      // already touching at the start: may move away
                return false;
        foreach (var t in board.Terrain)
            if (SegmentPolygon(from, to, t.Outline) < radius - Slack) return false;
        return true;
    }

    /// <summary>A base can stand at <paramref name="at"/>: on the mat, neither on terrain nor on another base or an objective.</summary>
    public static bool FreeAt(SoloBoard board, Point at, double radius, int pieceId)
    {
        if (!OnMat(board, at, radius)) return false;
        foreach (var b in board.Bases)
            if (b.PieceId != pieceId && Point.Distance(at, b.At) < radius + b.Radius - Slack) return false;
        foreach (var t in board.Terrain)
            if (Point.Distance(at, t.Centre) - t.Around < radius && Near(at, at, t.Outline, radius - Slack)) return false;
        return true;
    }

    private static bool OnMat(SoloBoard board, Point p, double radius) =>
        p.X >= radius - Slack && p.Y >= radius - Slack && p.X <= board.Size - radius + Slack && p.Y <= board.Size - radius + Slack;

    // ---- Primitives ----

    // The point of the segment closest to p.
    private static Point Foot(Point a, Point b, Point p)
    {
        var ab = b - a;
        var len = ab.Dot(ab);
        return len < 1e-9 ? a : a + ab * Math.Clamp((p - a).Dot(ab) / len, 0, 1);
    }

    private static double SegmentPoint(Point a, Point b, Point p) => Point.Distance(Foot(a, b, p), p);

    // The points of both circles.
    private static IEnumerable<Point> Circles(Point c1, double r1, Point c2, double r2)
    {
        var d = Point.Distance(c1, c2);
        if (d < 1e-9 || d > r1 + r2 || d < Math.Abs(r1 - r2)) yield break;
        var a = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, r1 * r1 - a * a));
        var u = (c2 - c1) * (1 / d);
        var (m, n) = (c1 + u * a, new Point(-u.Y, u.X) * h);
        yield return m + n;
        yield return m - n;
    }

    // The points of the segment from `from`, `length` mm along `dir` (a unit vector), on the circle.
    private static IEnumerable<Point> LineCircle(Point from, Point dir, double length, Point centre, double radius)
    {
        var f = from - centre;
        var b = f.Dot(dir);
        var discriminant = b * b - (f.Dot(f) - radius * radius);
        if (discriminant < 0) yield break;
        var s = Math.Sqrt(discriminant);
        foreach (var t in new[] { -b - s, -b + s })
            if (t >= 0 && t <= length) yield return from + dir * t;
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

    // The segment comes nearer than `distance` to the polygon (or inside it): edges far from it skipped by their boxes.
    private static bool Near(Point a, Point b, IReadOnlyList<Point> polygon, double distance)
    {
        if (Inside(a, polygon)) return true;
        var (left, right) = (Math.Min(a.X, b.X) - distance, Math.Max(a.X, b.X) + distance);
        var (top, bottom) = (Math.Min(a.Y, b.Y) - distance, Math.Max(a.Y, b.Y) + distance);
        for (var i = 0; i < polygon.Count; i++)
        {
            var (p, q) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            if (Math.Max(p.X, q.X) < left || Math.Min(p.X, q.X) > right || Math.Max(p.Y, q.Y) < top || Math.Min(p.Y, q.Y) > bottom) continue;
            if (SegmentSegment(a, b, p, q) < distance) return true;
        }
        return false;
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
