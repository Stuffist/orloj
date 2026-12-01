namespace Olomoc.Online;

/// <summary>
/// Pieces that may not overlap on the table, as on a real one: nothing (a miniature, a movement
/// template) goes over an objective, and miniatures (cogs, hostiles) not over one another; put down
/// over one, a piece is pushed out to touch it. The table's rules leave the players free
/// (<see cref="TableRules"/>): this only guides where a piece lands, in the browser (js/table.js does
/// the same while dragging, with the same geometry). Millimetres, rotation in degrees clockwise (0: a
/// template lengthwise, pointing up).
/// </summary>
public static class TableGeometry
{
    /// <summary>A round obstacle on the table: centre and radius.</summary>
    public sealed record Disc(double X, double Y, double R);

    /// <summary>An overlap smaller than this (mm) is a contact (positions are rounded to 0.1 mm).</summary>
    public const double Tolerance = 0.1;

    // A template: a few passes, pushed out of one obstacle into another, out again.
    private const int Passes = 8;

    /// <summary>The objective markers (neutral, or of a player's color).</summary>
    public static bool IsObjective(PieceKind kind, string @ref) => kind == PieceKind.Marker && @ref.StartsWith("objective", StringComparison.Ordinal);

    /// <summary>The miniatures: cogs, and the hostiles' markers (Rogue, Parasite, the Gargoyle).</summary>
    public static bool IsMiniature(PieceKind kind, string @ref) => kind == PieceKind.Cog
        || kind == PieceKind.Marker && CardDecks.Hostiles.Any(h => string.Equals(h.Id, @ref, StringComparison.OrdinalIgnoreCase));

    /// <summary>The pieces kept off others: miniatures, movement templates.</summary>
    public static bool IsBlocked(PieceKind kind, string @ref) => kind == PieceKind.Template || IsMiniature(kind, @ref);

    /// <summary>
    /// Whether a piece (kind, ref) may not overlap another: an objective stops a miniature and a
    /// template; another miniature or a template stops a miniature (a template itself may go over
    /// miniatures: it is laid against them, see its magnet).
    /// </summary>
    public static bool Blocks(PieceKind kind, string @ref, TablePiece other) =>
        IsBlocked(kind, @ref) && (IsObjective(other.Kind, other.Ref)
            || IsMiniature(kind, @ref) && (IsMiniature(other.Kind, other.Ref) || other.Kind == PieceKind.Template));

    /// <summary>
    /// A base (radius r) at (x, y): where it is, or, over obstacles (round ones, and movement templates:
    /// capsules), the closest place where it touches them without overlapping any: pushed out from the
    /// closest point of an obstacle (dropped right on a disc's centre: pushed up), or, wedged between
    /// two, touching both.
    /// </summary>
    public static (double X, double Y) ClearBase(double x, double y, double r, IEnumerable<Disc> obstacles, IEnumerable<Capsule>? templates = null)
    {
        var shapes = obstacles.Select(o => new Shape(o.X, o.Y, o.X, o.Y, o.R + r))
            .Concat((templates ?? []).Select(t => Shape.Of(t, r))).ToList();
        bool Free((double X, double Y) p) => shapes.All(s => s.Distance(p.X, p.Y) >= s.R - Tolerance);
        if (Free((x, y))) return (x, y);
        // The places touching one obstacle (the closest), or two (where their outlines, widened by r, cross).
        var candidates = shapes.Select(s => s.Push(x, y)).ToList();
        for (var i = 0; i < shapes.Count; i++)
            for (var j = i + 1; j < shapes.Count; j++)
                foreach (var a in shapes[i].Outline())
                    foreach (var b in shapes[j].Outline())
                        candidates.AddRange(Crossings(a, b));
        var best = candidates.Where(Free).OrderBy(p => Dist(p.X - x, p.Y - y)).Cast<(double X, double Y)?>().FirstOrDefault();
        return best ?? candidates[0];
    }

    /// <summary>A movement template on the table: centre, rotation, length × width.</summary>
    public sealed record Capsule(double X, double Y, int Rotation, double Length, double Width);

    private static double Dist(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    // An obstacle widened by the base's radius: the points within R of the segment A–B (A = B: a disc).
    private readonly record struct Shape(double Ax, double Ay, double Bx, double By, double R)
    {
        public static Shape Of(Capsule t, double r)
        {
            var half = Math.Max(0, (t.Length - t.Width) / 2);
            var a = t.Rotation * Math.PI / 180;
            var (dx, dy) = (Math.Sin(a) * half, -Math.Cos(a) * half);
            return new(t.X + dx, t.Y + dy, t.X - dx, t.Y - dy, t.Width / 2 + r);
        }

        private (double X, double Y) Closest(double px, double py)
        {
            var (vx, vy) = (Bx - Ax, By - Ay);
            var l2 = vx * vx + vy * vy;
            var s = l2 > 0 ? Math.Clamp(((px - Ax) * vx + (py - Ay) * vy) / l2, 0, 1) : 0;
            return (Ax + s * vx, Ay + s * vy);
        }

        public double Distance(double px, double py) { var q = Closest(px, py); return Dist(px - q.X, py - q.Y); }

        // Its closest outline point to (px, py): out from the segment's closest point (on it: across, or up).
        public (double X, double Y) Push(double px, double py)
        {
            var q = Closest(px, py);
            var d = Dist(px - q.X, py - q.Y);
            var l = Dist(Bx - Ax, By - Ay);
            var (ux, uy) = d > 1e-6 ? ((px - q.X) / d, (py - q.Y) / d) : l > 1e-6 ? (-(By - Ay) / l, (Bx - Ax) / l) : (0.0, -1.0);
            return (q.X + ux * R, q.Y + uy * R);
        }

        // Its outline: a circle (a disc), or the two end circles and the two straight sides (a template).
        public IEnumerable<Edge> Outline()
        {
            yield return new Edge(Ax, Ay, Ax, Ay, R);
            var l = Dist(Bx - Ax, By - Ay);
            if (l < 1e-6) yield break;
            yield return new Edge(Bx, By, Bx, By, R);
            var (nx, ny) = (-(By - Ay) / l * R, (Bx - Ax) / l * R);
            yield return new Edge(Ax + nx, Ay + ny, Bx + nx, By + ny, 0);
            yield return new Edge(Ax - nx, Ay - ny, Bx - nx, By - ny, 0);
        }
    }

    // A piece of outline: a circle (centre X1, Y1, radius R > 0) or a straight side (X1, Y1 to X2, Y2, R = 0).
    private readonly record struct Edge(double X1, double Y1, double X2, double Y2, double R);

    // Where two pieces of outline cross.
    private static IEnumerable<(double X, double Y)> Crossings(Edge a, Edge b) => (a.R > 0, b.R > 0) switch
    {
        (true, true) => CircleCircle(a, b),
        (true, false) => CircleSide(a, b),
        (false, true) => CircleSide(b, a),
        _ => SideSide(a, b),
    };

    private static IEnumerable<(double X, double Y)> CircleCircle(Edge a, Edge b)
    {
        var d = Dist(b.X1 - a.X1, b.Y1 - a.Y1);
        if (d < 1e-6 || d > a.R + b.R || d < Math.Abs(a.R - b.R)) yield break;
        var along = (a.R * a.R - b.R * b.R + d * d) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, a.R * a.R - along * along));
        var (ux, uy) = ((b.X1 - a.X1) / d, (b.Y1 - a.Y1) / d);
        var (mx, my) = (a.X1 + ux * along, a.Y1 + uy * along);
        yield return (mx - uy * h, my + ux * h);
        yield return (mx + uy * h, my - ux * h);
    }

    private static IEnumerable<(double X, double Y)> CircleSide(Edge c, Edge s)
    {
        var (dx, dy) = (s.X2 - s.X1, s.Y2 - s.Y1);
        var (fx, fy) = (s.X1 - c.X1, s.Y1 - c.Y1);
        var a = dx * dx + dy * dy;
        var b = 2 * (fx * dx + fy * dy);
        var k = fx * fx + fy * fy - c.R * c.R;
        var delta = b * b - 4 * a * k;
        if (a < 1e-12 || delta < 0) yield break;
        foreach (var t in new[] { (-b - Math.Sqrt(delta)) / (2 * a), (-b + Math.Sqrt(delta)) / (2 * a) })
            if (t is >= 0 and <= 1) yield return (s.X1 + t * dx, s.Y1 + t * dy);
    }

    private static IEnumerable<(double X, double Y)> SideSide(Edge a, Edge b)
    {
        var (rx, ry, sx, sy) = (a.X2 - a.X1, a.Y2 - a.Y1, b.X2 - b.X1, b.Y2 - b.Y1);
        var cross = rx * sy - ry * sx;
        if (Math.Abs(cross) < 1e-9) yield break;                       // parallel
        var (qx, qy) = (b.X1 - a.X1, b.Y1 - a.Y1);
        var (t, u) = ((qx * sy - qy * sx) / cross, (qx * ry - qy * rx) / cross);
        if (t is >= 0 and <= 1 && u is >= 0 and <= 1) yield return (a.X1 + t * rx, a.Y1 + t * ry);
    }

    /// <summary>
    /// A movement template (a capsule of length × width, turned by rotation) at (x, y): where it is,
    /// or, over obstacles, moved without turning so that it touches them.
    /// </summary>
    public static (double X, double Y) ClearCapsule(double x, double y, int rotation, double length, double width, IEnumerable<Disc> obstacles)
    {
        var list = obstacles.ToList();
        var half = Math.Max(0, (length - width) / 2);
        var radius = width / 2;
        var a = rotation * Math.PI / 180;
        var (ax, ay) = (Math.Sin(a) * half, -Math.Cos(a) * half);          // from the centre to one end of the segment
        for (var pass = 0; pass < Passes; pass++)
        {
            var moved = false;
            foreach (var o in list)
            {
                // The point of the template's axis closest to the obstacle, then the direction towards it.
                var (vx, vy) = (-2 * ax, -2 * ay);
                var l2 = vx * vx + vy * vy;
                var s = l2 > 0 ? Math.Clamp(((o.X - (x + ax)) * vx + (o.Y - (y + ay)) * vy) / l2, 0, 1) : 0;
                var (qx, qy) = (x + ax + s * vx, y + ay + s * vy);
                var (dx, dy) = (o.X - qx, o.Y - qy);
                var d = Math.Sqrt(dx * dx + dy * dy);
                var gap = d - radius - o.R;
                if (gap >= -Tolerance) continue;
                // On the axis: away across it.
                var (ux, uy) = d > 1e-6 ? (dx / d, dy / d) : l2 > 0 ? (-vy / Math.Sqrt(l2), vx / Math.Sqrt(l2)) : (0.0, 1.0);
                (x, y) = (x + ux * gap, y + uy * gap);
                moved = true;
            }
            if (!moved) break;
        }
        return (x, y);
    }
}
