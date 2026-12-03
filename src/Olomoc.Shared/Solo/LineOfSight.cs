using System.Runtime.CompilerServices;

namespace Olomoc.Solo;

/// <summary>
/// The line of sight (rulebook p.9): a straight line from any point of the viewer's base to any point of
/// the target, not cut by an obstructing décor. Rouages and markers never block it; a rouage sees all
/// around (360°). A line grazing a décor (along an edge, by a corner) is not cut.
/// </summary>
public static class LineOfSight
{
    // Below this, a point is on a line (mm; for the cross products, the sine of the angle).
    private const double Epsilon = 1e-6;
    // Points taken on each base when nothing else found a line.
    private const int Samples = 8;
    // At most this many corners between the bases tried two by two.
    private const int MaxCorners = 120;

    /// <summary>A base (centre <paramref name="a"/>, radius <paramref name="ra"/>) sees another: <see cref="Witness"/> finds a line.</summary>
    public static bool Sees(Point a, double ra, Point b, double rb, IEnumerable<IReadOnlyList<Point>> blocking) =>
        Witness(a, ra, b, rb, blocking) is not null;

    /// <summary>
    /// A clear line from the first base to the second (its ends on both bases), or null: every line is cut by
    /// one of the <paramref name="blocking"/> outlines (closed polygons on the mat).
    /// </summary>
    /// <remarks>
    /// Every line between the bases stays in the corridor joining them (within the larger radius of the
    /// line between the centres): only the sides and corners of the décors in it count. Tried in turn:
    /// centre to centre, the four tangents common to both bases, the lines tangent to one base passing by
    /// a corner of a décor (on the hull round it), those passing by corners of two décors (where a clear line
    /// is the last to pass: by a corner, between two décors), then a grid of points on both bases. The
    /// décor that cut the last line is tried first, and the side it was cut by.
    /// </remarks>
    public static (Point From, Point To)? Witness(Point a, double ra, Point b, double rb, IEnumerable<IReadOnlyList<Point>> blocking)
    {
        var reach = Math.Max(ra, rb) + Epsilon;
        var near = blocking.Where(o => o.Count >= 3 && Close(a, b, o, reach)).Select(o => Obstacle.Of(o, a, b, reach, ra, rb)).Where(o => o.Edges.Count > 0).ToList();
        if (near.Count == 0) return (a, b);
        foreach (var (p, q) in Candidates(a, ra, b, rb, near.ToList()))
        {
            // The décor that cut the last line tried first: it most often cuts the next one too.
            var cut = near.FindIndex(o => !o.Clear(p, q));
            if (cut < 0) return (p, q);
            if (cut > 0) (near[0], near[cut]) = (near[cut], near[0]);
        }
        return null;
    }

    /// <summary>
    /// The first point where the segment from <paramref name="a"/> to <paramref name="b"/> meets one of the
    /// <paramref name="blocking"/> outlines (<paramref name="a"/> itself when inside one), or null: none.
    /// </summary>
    public static Point? FirstHit(Point a, Point b, IEnumerable<IReadOnlyList<Point>> blocking)
    {
        var r = b - a;
        double? first = null;
        foreach (var outline in blocking.Where(o => o.Count >= 3))
        {
            if (SoloGeometry.Inside(a, outline)) return a;
            for (var i = 0; i < outline.Count; i++)
            {
                var (p, q) = (outline[i], outline[(i + 1) % outline.Count]);
                var s = q - p;
                var denominator = r.Cross(s);
                if (Math.Abs(denominator) < 1e-12) continue;   // parallel: met by the sides around it
                var (t, u) = ((p - a).Cross(s) / denominator, (p - a).Cross(r) / denominator);
                if (t is >= 0 and <= 1 && u is >= 0 and <= 1 && (first is null || t < first)) first = t;
            }
        }
        return first is { } k ? a + r * k : null;
    }

    /// <summary>
    /// The segment is not cut by the outline: it crosses none of its sides, and between the corners it passes
    /// by (or along), it stays outside.
    /// </summary>
    public static bool Clear(Point a, Point b, IReadOnlyList<Point> outline) =>
        Obstacle.Of(outline, a, b, 4 * Epsilon * Math.Max(1, Point.Distance(a, b)), 0, 0, whole: true).Clear(a, b);

    /// <summary>A décor between two bases: its sides and corners in the corridor joining them.</summary>
    private sealed class Obstacle
    {
        public required IReadOnlyList<Point> Outline { get; init; }
        public required List<(Point P, Point Q)> Edges { get; init; }
        public required List<Point> Corners { get; init; }
        /// <summary>Its corners in the corridor on the hull round it: where a line passing by it grazes it.</summary>
        public required List<Point> Extremes { get; init; }
        /// <summary>It reaches into a base: a line could lie wholly inside it, from one end to the other.</summary>
        public bool Holds { get; init; }
        private int _last;

        public static Obstacle Of(IReadOnlyList<Point> outline, Point a, Point b, double reach, double ra, double rb, bool whole = false)
        {
            var edges = new List<(Point, Point)>();
            var corners = new List<Point>();
            var holds = whole || SoloGeometry.Inside(a, outline) || SoloGeometry.Inside(b, outline);
            for (var i = 0; i < outline.Count; i++)
            {
                var (p, q) = (outline[i], outline[(i + 1) % outline.Count]);
                if (!Crossing(a, b, p, q) && SegmentPoint(a, b, p) > reach && SegmentPoint(a, b, q) > reach
                    && SegmentPoint(p, q, a) > reach && SegmentPoint(p, q, b) > reach) continue;
                edges.Add((p, q));
                if (SegmentPoint(a, b, p) <= reach) corners.Add(p);
                holds = holds || SegmentPoint(p, q, a) <= ra || SegmentPoint(p, q, b) <= rb;
            }
            var hull = Shapes.GetValue(outline, Shape.Of).Hull;
            var extremes = corners.Where(hull.Contains).ToList();
            return new Obstacle { Outline = outline, Edges = edges, Corners = corners, Extremes = extremes, Holds = holds };
        }

        public bool Clear(Point a, Point b)
        {
            var ab = b - a;
            var length = ab.Dot(ab);
            // The side crossed last time first.
            for (var i = 0; i < Edges.Count; i++)
            {
                var k = (i + _last) % Edges.Count;
                if (!Crossing(a, b, Edges[k].P, Edges[k].Q)) continue;
                _last = k;
                return false;
            }
            // Neither crossing a side nor by a corner: wholly outside, or wholly inside.
            var touch = 2 * Epsilon * Math.Max(1, Math.Sqrt(length));
            List<double>? stops = null;
            if (length > Epsilon)
                foreach (var c in Corners)
                    if (SegmentPoint(a, b, c) < touch) (stops ??= [0, 1]).Add(Math.Clamp((c - a).Dot(ab) / length, 0, 1));
            if (stops is null) return !Holds || !Within(a + ab * 0.5);
            stops.Sort();
            for (var i = 1; i < stops.Count; i++)
                if (Within(a + ab * ((stops[i - 1] + stops[i]) / 2))) return false;
            return true;

            // Inside, and not merely on a side (a line running along it, rounded a hair in).
            bool Within(Point m) => SoloGeometry.Inside(m, Outline) && Edge(m, Outline) > touch;
        }
    }

    /// <summary>
    /// An outline once measured: the circle round it (far from it, no need to look closer) and its corners on
    /// the hull round it. Kept as long as the outline itself (the same list for every pair of bases).
    /// </summary>
    private sealed record Shape(Point Centre, double Around, HashSet<Point> Hull)
    {
        public static Shape Of(IReadOnlyList<Point> outline)
        {
            var (left, right) = (outline.Min(p => p.X), outline.Max(p => p.X));
            var (top, bottom) = (outline.Min(p => p.Y), outline.Max(p => p.Y));
            var centre = new Point((left + right) / 2, (top + bottom) / 2);
            return new(centre, Point.Distance(centre, new Point(right, bottom)), ConvexHull(outline));
        }

        // Andrew's monotone chain.
        private static HashSet<Point> ConvexHull(IReadOnlyList<Point> points)
        {
            var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            if (sorted.Count < 3) return [.. sorted];
            var hull = new List<Point>();
            foreach (var pass in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
            {
                var start = hull.Count;
                foreach (var p in pass)
                {
                    while (hull.Count >= start + 2 && (hull[^1] - hull[^2]).Cross(p - hull[^2]) <= 0) hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            return [.. hull];
        }
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<Point>, Shape> Shapes = new();

    // The décor may come into the corridor between both bases (the circle round it).
    private static bool Close(Point a, Point b, IReadOnlyList<Point> outline, double reach)
    {
        var shape = Shapes.GetValue(outline, Shape.Of);
        return SegmentPoint(a, b, shape.Centre) <= shape.Around + reach;
    }

    private static IEnumerable<(Point, Point)> Candidates(Point a, double ra, Point b, double rb, IReadOnlyList<Obstacle> near)
    {
        yield return (a, b);
        foreach (var line in CommonTangents(a, ra, b, rb)) yield return line;
        var corners = near.SelectMany(o => o.Extremes).ToList();
        foreach (var v in corners)
        {
            foreach (var t in Tangents(v, a, ra))
                if (Onto(t, v, b, rb) is { } q) yield return (t, q);
            foreach (var t in Tangents(v, b, rb))
                if (Onto(t, v, a, ra) is { } p) yield return (p, t);
        }
        // Through two corners of two décors (between them), the line crossing both bases: from the middle
        // of its chord in one to the middle of its chord in the other.
        if (corners.Count <= MaxCorners)
            for (var i = 0; i < near.Count; i++)
                for (var j = i + 1; j < near.Count; j++)
                    foreach (var v in near[i].Extremes)
                        foreach (var w in near[j].Extremes)
                        {
                            if (Point.Distance(v, w) < Epsilon) continue;
                            var (p, q) = (LineFoot(v, w, a), LineFoot(v, w, b));
                            if (Point.Distance(p, a) <= ra && Point.Distance(q, b) <= rb) yield return (p, q);
                        }
        for (var i = 0; i < Samples; i++)
            for (var j = 0; j < Samples; j++)
                yield return (OnCircle(a, ra, i), OnCircle(b, rb, j));
    }

    private static Point OnCircle(Point c, double r, int i)
    {
        var angle = 2 * Math.PI * i / Samples;
        return c + new Point(Math.Cos(angle), Math.Sin(angle)) * r;
    }

    // The lines tangent to both circles: their points of contact (outer ones, then inner ones when apart).
    private static IEnumerable<(Point, Point)> CommonTangents(Point c1, double r1, Point c2, double r2)
    {
        var d = Point.Distance(c1, c2);
        if (d < Epsilon) yield break;
        var u = (c2 - c1) * (1 / d);
        var perp = new Point(-u.Y, u.X);
        foreach (var inner in new[] { false, true })
        {
            var h = (inner ? r1 + r2 : r1 - r2) / d;
            if (Math.Abs(h) > 1) continue;
            var s = Math.Sqrt(1 - h * h);
            foreach (var sign in new[] { 1, -1 })
            {
                var n = u * h + perp * (sign * s);
                yield return (c1 + n * r1, inner ? c2 - n * r2 : c2 + n * r2);
            }
        }
    }

    // The points where the lines from v touch the circle (none when v is in it).
    private static IEnumerable<Point> Tangents(Point v, Point c, double r)
    {
        var d = Point.Distance(v, c);
        if (d <= r + Epsilon) yield break;
        var w = (v - c) * (1 / d);
        var perp = new Point(-w.Y, w.X);
        var (cos, sin) = (r / d, Math.Sqrt(1 - r * r / (d * d)));
        yield return c + (w * cos + perp * sin) * r;
        yield return c + (w * cos - perp * sin) * r;
    }

    // The line from `from` through `through`, carried on to the circle: the first point of it (null: missed).
    private static Point? Onto(Point from, Point through, Point c, double r)
    {
        var dir = (through - from).Unit;
        var f = from - c;
        var b = f.Dot(dir);
        var discriminant = b * b - (f.Dot(f) - r * r);
        if (discriminant < 0) return null;
        var s = Math.Sqrt(discriminant);
        var (t1, t2) = (-b - s, -b + s);
        if (t2 < 0) return null;
        return from + dir * Math.Max(t1, 0);
    }

    // The point of the (endless) line through v and w closest to p.
    private static Point LineFoot(Point v, Point w, Point p)
    {
        var vw = w - v;
        return v + vw * ((p - v).Dot(vw) / vw.Dot(vw));
    }

    // Distance from a point to the nearest side of the outline.
    private static double Edge(Point p, IReadOnlyList<Point> outline)
    {
        var min = double.MaxValue;
        for (var i = 0; i < outline.Count; i++) min = Math.Min(min, SegmentPoint(outline[i], outline[(i + 1) % outline.Count], p));
        return min;
    }

    // Both segments cross each other, through: neither only touches the other.
    private static bool Crossing(Point a, Point b, Point c, Point d)
    {
        static int Side(Point p, Point q, Point r)
        {
            var (pq, pr) = (q - p, r - p);
            var o = pq.Cross(pr);
            // Compared with the lengths (squared, no root): the sine of the angle between them.
            var scale = Math.Max(1, pq.Dot(pq) * pr.Dot(pr)) * Epsilon * Epsilon;
            return o * o <= scale ? 0 : o > 0 ? 1 : -1;
        }
        return Side(c, d, a) * Side(c, d, b) < 0 && Side(a, b, c) * Side(a, b, d) < 0;
    }

    private static double SegmentPoint(Point a, Point b, Point p)
    {
        var ab = b - a;
        var len = ab.Dot(ab);
        var foot = len < 1e-12 ? a : a + ab * Math.Clamp((p - a).Dot(ab) / len, 0, 1);
        return Point.Distance(foot, p);
    }
}
