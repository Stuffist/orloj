using System.Globalization;
using Olomoc.Tournaments;

namespace Olomoc.Online;

// Ready-made tables: terrain layouts P1 may pick with « Placer + distribuer » instead of placing the
// terrain by hand (rulebook p.31, step 3: P1 places all the terrain once the agenda is chosen). A
// layout is offered for an agenda (and its variant) only where it keeps the rules of the setup, checked
// here on the pieces' outlines, on the server as in the browser:
//  - a piece of terrain at least 2″ from the edges of the Block, and from any other element of the
//    game (terrain, marker), unless it touches it (p.31);
//  - a zone excepted: terrain may be closer, even over it (p.13);
//  - « Sabotage »: 1 piece touching the centre of the Block and 2 within 4″ of it, the objective
//    terrain (Recueil des agendas, p.9).
// The Quantar batteries are only put down to be moved (the players place them after the first
// Mécanisme, more than 4″ from the edges): terrain only leaves them room, without the 2″.
// Positions in inches from the centre of the mat (x to the right, y down, as AgendaSetups), rotation
// in degrees clockwise. Every layout is the same for both camps (turned by 180°, or mirrored about the
// median line between them), so both deployment edges are worth the same.
// Kept here rather than in data/olomoc-table.json, which tools/VassalImport writes again on each import.

/// <summary>A piece of a layout: terrain (manifest id), centre (inches from the centre of the mat), rotation; Objective: « Sabotage »'s objective terrain.</summary>
public sealed record LayoutPiece(string Ref, double X, double Y, int Rotation = 0, bool Objective = false);

/// <summary>A ready-made table (texts "online.layout.{id}").</summary>
public sealed record TableLayout(string Id, IReadOnlyList<LayoutPiece> Pieces);

public static class TableLayouts
{
    public const string Sabotage = "SABOTAGE";
    /// <summary>Terrain keeps this far (mm) from the edges and the other elements: 2″.</summary>
    public const double Gap = 2 * TableManifest.MmPerInch;
    /// <summary>Closer than this (mm), two elements touch.</summary>
    public const double Contact = 0.5;
    /// <summary>« Sabotage »: the 2 other objective pieces within this (mm) of the centre: 4″.</summary>
    public const double SabotageReach = 4 * TableManifest.MmPerInch;
    /// <summary>The label of an objective piece (texts "online.agenda.element.{label}").</summary>
    public const string ObjectiveLabel = "objectiveTerrain";
    /// <summary>The elements the players move after the setup: room for them only.</summary>
    private static readonly HashSet<string> Later = ["battery"];

    // The objectives' marks of the mats (the centre, the median, the diagonals) leave little room: a
    // layout clear of all of them holds few pieces, the others fit the agendas whose marks they
    // leave free (Compatible picks them). Those of one diagonal (Prospection, L'Hypogée perdu) or
    // one half (Le réseau pneumatique, Seuls dans le noir) come in pairs, one the other's mirror
    // image; those of one half are symmetric about the median line, the others turned by 180°.
    public static readonly IReadOnlyList<TableLayout> All =
    [
        // Clear of every mark: every agenda but « Sabotage ».
        new("esplanade",
        [
            new("bunker-2", 1.5, 4.7, 90), new("bunker-2", -1.5, -4.7, 270),
            new("tonneaux-2", -2.4, 2.8, 135), new("tonneaux-2", 2.4, -2.8, 315),
            new("bunker-2", 3.6, 1.3, 45), new("bunker-2", -3.6, -1.3, 225),
        ]),
        new("ramparts",
        [
            new("caisse-2", -1.4, 4.8, 0), new("caisse-2", 1.4, -4.8, 180),
            new("generateur-1", -3.4, 0.5, 90), new("generateur-1", 3.4, -0.5, 270),
        ]),
        // Clear of the rising diagonal's marks (top right, bottom left), then of the falling one's.
        new("refineryRise",
        [
            new("generateur-3", 3.5, 3.3, 135), new("generateur-3", -3.5, -3.3, 315),
            new("tonneaux-1", -1.3, 4.9, 45), new("tonneaux-1", 1.3, -4.9, 225),
            new("caisse-2", -3.8, 1.8, 90), new("caisse-2", 3.8, -1.8, 270),
        ]),
        new("refineryFall",
        [
            new("generateur-3", -3.5, 3.3, 225), new("generateur-3", 3.5, -3.3, 45),
            new("tonneaux-1", 1.3, 4.9, 315), new("tonneaux-1", -1.3, -4.9, 135),
            new("caisse-2", 3.8, 1.8, 270), new("caisse-2", -3.8, -1.8, 90),
        ]),
        new("tanksRise",
        [
            new("cuve-4", 4.5, 3.9, 90), new("cuve-4", -4.5, -3.9, 270),
            new("bunker", -3.8, 1.6, 90), new("bunker", 3.8, -1.6, 270),
            new("tonneaux-1", -1.5, 5.3, 90), new("tonneaux-1", 1.5, -5.3, 270),
        ]),
        new("tanksFall",
        [
            new("cuve-4", -4.5, 3.8, 270), new("cuve-4", 4.5, -3.8, 90),
            new("bunker", 3.8, 1.6, 270), new("bunker", -3.8, -1.6, 90),
            new("tonneaux-1", 1.5, 5.3, 270), new("tonneaux-1", -1.5, -5.3, 90),
        ]),
        // Clear of the marks of the right half's network (accumulator 1 on the right), then the left one's.
        new("pumpsRight",
        [
            new("bunker-3", 4.2, 4.2, 135), new("bunker-3", 4.2, -4.2, 225),
            new("tonneaux-2", -1.4, 5, 0), new("tonneaux-2", -1.4, -5, 0),
            new("cuve-4", -4.8, 0, 90), new("caisse-1", 3.5, 0, 0),
        ]),
        new("pumpsLeft",
        [
            new("bunker-3", -4.2, 4.2, 225), new("bunker-3", -4.2, -4.2, 135),
            new("tonneaux-2", 1.6, 5, 0), new("tonneaux-2", 1.6, -5, 0),
            new("cuve-4", 4.8, 0, 270), new("caisse-1", -3.5, 0, 0),
        ]),
        // The centre and the marks taken: the agendas with nothing on them (Visites, Le Cartographe, the batteries).
        new("depot",
        [
            new("bunker", 5.1, 4.9, 135), new("bunker", -5.1, -4.9, 315),
            new("generateur-3", -4, 4.6, 90), new("generateur-3", 4, -4.6, 270),
            new("caisse-2", -1.4, 1.3, 90), new("caisse-2", 1.4, -1.3, 270),
            new("caisse-4", 4.3, 1, 45), new("caisse-4", -4.3, -1, 225),
            new("caisse-1", 1.4, 4.7, 90), new("caisse-1", -1.4, -4.7, 270),
        ]),
        // « Sabotage »: the 3 objective pieces at the centre (the others: plain terrain).
        new("plant",
        [
            new("bunker-2", 0, 0, 45, Objective: true),
            new("generateur", -4, 1.6, 90, Objective: true), new("generateur", 4, -1.6, 270, Objective: true),
            new("bunker-3", 4.9, 4.6, 135), new("bunker-3", -4.9, -4.6, 315),
            new("generateur-2", -3.7, 5.1, 0), new("generateur-2", 3.7, -5.1, 180),
            new("generateur", 4.5, 1.1, 90), new("generateur", -4.5, -1.1, 270),
        ]),
        new("relay",
        [
            new("tonneaux-3", 0, 0, 0, Objective: true),
            new("antenne", 2.3, 4.4, 90, Objective: true), new("antenne", -2.3, -4.4, 270, Objective: true),
            new("cuve-1", -3.7, 4.2, 0), new("cuve-1", 3.7, -4.2, 180),
            new("caisse-1", 5.2, 0.5, 90), new("caisse-1", -5.2, -0.5, 270),
        ]),
    ];

    public static TableLayout? Of(string? id) => All.FirstOrDefault(l => l.Id == id);

    /// <summary>The layouts that keep the rules with the agenda's elements (those of its chosen variant).</summary>
    public static IReadOnlyList<TableLayout> Compatible(string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest)
    {
        var list = elements.ToList();
        return All.Where(l => Fits(l, agenda, list, manifest)).ToList();
    }

    public static bool Fits(TableLayout layout, string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest) =>
        Problems(layout, agenda, elements, manifest).Count == 0;

    /// <summary>The layout for the agenda's elements: null if it keeps the rules, otherwise the problem.</summary>
    public static Problem? Check(TableLayout layout, string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest) =>
        Problems(layout, agenda, elements, manifest).Count > 0 ? Problem.Of("onlineLayoutRule") : null;

    /// <summary>
    /// Every rule the layout breaks with the agenda's elements (empty: none), described (for the tests
    /// and the log). Without contacts: a piece touching another element breaks the 2″ too (the
    /// layouts here never count on a contact, too fine for the eye).
    /// </summary>
    public static IReadOnlyList<string> Problems(TableLayout layout, string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest,
        bool contacts = true)
    {
        var problems = new List<string>();
        var pieces = new List<(LayoutPiece Piece, IReadOnlyList<(double X, double Y)> Outline)>();
        foreach (var p in layout.Pieces)
        {
            if (manifest.TerrainOf(p.Ref) is not { Outline: { Count: >= 3 } outline } t || !TableGeometry.IsSolid(PieceKind.Terrain, t.Id))
            {
                problems.Add($"{p.Ref}: unknown");
                continue;
            }
            var (x, y) = OnMat(p.X, p.Y);
            pieces.Add((p, TableGeometry.Place(outline, x, y, p.Rotation)));
        }
        if (problems.Count > 0) return problems;

        // From the edges.
        foreach (var (p, o) in pieces)
        {
            var edge = o.Min(v => Math.Min(Math.Min(v.X, v.Y), Math.Min(TableManifest.BoardSize - v.X, TableManifest.BoardSize - v.Y)));
            if (edge < Gap - Contact) problems.Add($"{Name(p)}: {Inches(edge)} from the edge");
        }
        // From one another: 2″, or touching.
        for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var d = Distance(pieces[i].Outline, pieces[j].Outline);
                if (d < Gap - Contact && (!contacts || d > Contact || d <= 0 && Overlap(pieces[i].Outline, pieces[j].Outline)))
                    problems.Add($"{Name(pieces[i].Piece)}: {Inches(d)} from {Name(pieces[j].Piece)}");
            }
        // From the agenda's markers (not its zones): 2″, or touching; the batteries: room.
        foreach (var e in elements.Where(e => e.Piece == PieceKind.Marker))
        {
            var (x, y) = AgendaSetups.OnMat(e);
            var r = (manifest.Marker(e.Ref)?.Size ?? TableManifest.DefaultBase) / 2;
            foreach (var (p, o) in pieces)
            {
                var d = Distance(o, x, y) - r;
                var bad = Later.Contains(e.Kind) ? d < 0 : d < Gap - Contact && (!contacts || d > Contact || d < -Contact);
                if (bad) problems.Add($"{Name(p)}: {Inches(Math.Max(d, 0))} from {e.Kind} ({e.X.ToString(CultureInfo.InvariantCulture)}, {e.Y.ToString(CultureInfo.InvariantCulture)})");
            }
        }
        // « Sabotage »: 3 objective pieces, one touching the centre, two within 4″ of it (another
        // agenda: plain terrain).
        if (agenda == Sabotage)
        {
            const double c = TableManifest.BoardSize / 2;
            var objectives = pieces.Where(p => p.Piece.Objective).ToList();
            if (objectives.Count != 3) problems.Add($"{objectives.Count} objective pieces, not 3");
            else if (!objectives.Any(p => Distance(p.Outline, c, c) <= Contact)) problems.Add("no objective piece touches the centre");
            else if (objectives.Any(p => Distance(p.Outline, c, c) >= SabotageReach)) problems.Add("an objective piece is 4″ or more from the centre");
        }
        return problems;
    }

    /// <summary>Position on the mat (mm from its top-left corner) of a point (inches from the centre).</summary>
    public static (double X, double Y) OnMat(double x, double y) =>
        (TableManifest.BoardSize / 2 + x * TableManifest.MmPerInch, TableManifest.BoardSize / 2 + y * TableManifest.MmPerInch);

    /// <summary>
    /// The terrain on the table before the piece numbered <paramref name="beforeId"/> taken away (zones
    /// too, locked ones too: the layout replaces it; not the agenda's zones just placed), as it was and
    /// where, to put it back when undone.
    /// </summary>
    public static List<PieceBefore> Clear(OnlineTable table, int beforeId = int.MaxValue)
    {
        var removed = new List<PieceBefore>();
        for (var i = table.Pieces.Count - 1; i >= 0; i--)
        {
            if (table.Pieces[i].Kind != PieceKind.Terrain || table.Pieces[i].Id >= beforeId) continue;
            removed.Add(new PieceBefore { Id = table.Pieces[i].Id, Index = i, Piece = table.Pieces[i].Copy() });
            table.Pieces.RemoveAt(i);
        }
        return removed;
    }

    /// <summary>
    /// The layout's pieces put on the table (checked by the caller); for « Sabotage », the objective
    /// ones locked, named so (another agenda: plain terrain).
    /// </summary>
    public static void Put(OnlineGame g, TableLayout layout, string? agenda)
    {
        var table = g.Table ??= TableRules.Create(g);
        foreach (var p in layout.Pieces)
        {
            var (x, y) = OnMat(p.X, p.Y);
            var objective = p.Objective && agenda == Sabotage;
            table.Pieces.Add(new TablePiece
            {
                Id = table.NextId++, Kind = PieceKind.Terrain, Ref = p.Ref, X = Math.Round(x, 1), Y = Math.Round(y, 1),
                Rotation = (p.Rotation % 360 + 360) % 360, Locked = objective, Label = objective ? ObjectiveLabel : null,
            });
        }
    }

    private static string Name(LayoutPiece p) =>
        string.Create(CultureInfo.InvariantCulture, $"{p.Ref} ({p.X}, {p.Y})");

    private static string Inches(double mm) => (mm / TableManifest.MmPerInch).ToString("0.00", CultureInfo.InvariantCulture) + "″";

    // ---- Geometry (mm) ----

    /// <summary>Distance between two outlines: 0 where they cross or one is inside the other.</summary>
    public static double Distance(IReadOnlyList<(double X, double Y)> a, IReadOnlyList<(double X, double Y)> b)
    {
        if (Overlap(a, b)) return 0;
        var d = double.MaxValue;
        for (var i = 0; i < a.Count; i++)
            for (var j = 0; j < b.Count; j++)
                d = Math.Min(d, SegmentsDistance(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count]));
        return d;
    }

    /// <summary>Distance from an outline to a point: 0 inside it.</summary>
    public static double Distance(IReadOnlyList<(double X, double Y)> a, double x, double y)
    {
        if (Inside(a, x, y)) return 0;
        var d = double.MaxValue;
        for (var i = 0; i < a.Count; i++) d = Math.Min(d, PointSegment((x, y), a[i], a[(i + 1) % a.Count]));
        return d;
    }

    // Two outlines crossing, or one inside the other.
    private static bool Overlap(IReadOnlyList<(double X, double Y)> a, IReadOnlyList<(double X, double Y)> b)
    {
        for (var i = 0; i < a.Count; i++)
            for (var j = 0; j < b.Count; j++)
                if (Cross(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count])) return true;
        return Inside(a, b[0].X, b[0].Y) || Inside(b, a[0].X, a[0].Y);
    }

    // A point inside a polygon (ray casting).
    private static bool Inside(IReadOnlyList<(double X, double Y)> poly, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var (pi, pj) = (poly[i], poly[j]);
            if (pi.Y > y != pj.Y > y && x < (pj.X - pi.X) * (y - pi.Y) / (pj.Y - pi.Y) + pi.X) inside = !inside;
        }
        return inside;
    }

    private static double Orient((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    // Two segments crossing properly (touching ends: no).
    private static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        var (d1, d2, d3, d4) = (Orient(c, d, a), Orient(c, d, b), Orient(a, b, c), Orient(a, b, d));
        return (d1 > 0 && d2 < 0 || d1 < 0 && d2 > 0) && (d3 > 0 && d4 < 0 || d3 < 0 && d4 > 0);
    }

    private static double SegmentsDistance((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d) =>
        Cross(a, b, c, d) ? 0 : Math.Min(Math.Min(PointSegment(a, c, d), PointSegment(b, c, d)), Math.Min(PointSegment(c, a, b), PointSegment(d, a, b)));

    private static double PointSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var len = dx * dx + dy * dy;
        var t = len == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        var (x, y) = (a.X + t * dx - p.X, a.Y + t * dy - p.Y);
        return Math.Sqrt(x * x + y * y);
    }
}
