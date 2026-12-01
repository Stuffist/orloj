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
    /// template; a miniature, another miniature (a template is meant to touch them, see its magnet).
    /// </summary>
    public static bool Blocks(PieceKind kind, string @ref, TablePiece other) =>
        IsBlocked(kind, @ref) && (IsObjective(other.Kind, other.Ref) || IsMiniature(kind, @ref) && IsMiniature(other.Kind, other.Ref));

    /// <summary>
    /// A base (radius r) at (x, y): where it is, or, over obstacles, the closest place where it touches
    /// them without overlapping any: pushed out along the line from an obstacle's centre (dropped right
    /// on its centre: pushed up), or, wedged between two, touching both.
    /// </summary>
    public static (double X, double Y) ClearBase(double x, double y, double r, IEnumerable<Disc> obstacles)
    {
        var list = obstacles.ToList();
        bool Free((double X, double Y) p) => list.All(o => Dist(p.X - o.X, p.Y - o.Y) >= o.R + r - Tolerance);
        if (Free((x, y))) return (x, y);
        // The places touching one obstacle (the closest), or two (where their rings, widened by r, cross).
        var candidates = new List<(double X, double Y)>();
        foreach (var o in list)
        {
            var d = Dist(x - o.X, y - o.Y);
            var (ux, uy) = d > 1e-6 ? ((x - o.X) / d, (y - o.Y) / d) : (0.0, -1.0);
            candidates.Add((o.X + ux * (o.R + r), o.Y + uy * (o.R + r)));
        }
        for (var i = 0; i < list.Count; i++)
            for (var j = i + 1; j < list.Count; j++)
                candidates.AddRange(Crossings(list[i] with { R = list[i].R + r }, list[j] with { R = list[j].R + r }));
        var best = candidates.Where(Free).OrderBy(p => Dist(p.X - x, p.Y - y)).Cast<(double X, double Y)?>().FirstOrDefault();
        return best ?? candidates[0];
    }

    private static double Dist(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    // The points where two circles cross (none, or two).
    private static IEnumerable<(double X, double Y)> Crossings(Disc a, Disc b)
    {
        var d = Dist(b.X - a.X, b.Y - a.Y);
        if (d < 1e-6 || d > a.R + b.R || d < Math.Abs(a.R - b.R)) yield break;
        var along = (a.R * a.R - b.R * b.R + d * d) / (2 * d);
        var h = Math.Sqrt(Math.Max(0, a.R * a.R - along * along));
        var (ux, uy) = ((b.X - a.X) / d, (b.Y - a.Y) / d);
        var (mx, my) = (a.X + ux * along, a.Y + uy * along);
        yield return (mx - uy * h, my + ux * h);
        yield return (mx + uy * h, my - ux * h);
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
