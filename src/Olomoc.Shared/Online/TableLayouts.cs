using System.Globalization;
using Olomoc.Tournaments;

namespace Olomoc.Online;

// Ready-made tables: terrain layouts put down from the table (beside its mat) instead of placing the
// terrain by hand, at the setup (rulebook p.31, step 3: all the terrain once the agenda is chosen). A
// layout is offered only where it keeps the rules of the setup with what is on the table (and, before
// « Placer + distribuer », with each variant of the agenda), checked here on the pieces' outlines, on
// the server as in the browser:
//  - a piece of terrain at least 2″ from the edges of the Block, and from any other element of the
//    game (terrain, marker), unless it touches it (p.31: the edge too);
//  - a zone excepted: terrain may be closer, even over it (p.13);
//  - « Sabotage »: 1 piece touching the centre of the Block and 2 within 4″ of it, the objective
//    terrain (Recueil des agendas, p.9).
// The Quantar batteries are only put down to be moved (the players place them after the first
// Mécanisme, more than 4″ from the edges): terrain only leaves them room, without the 2″.
// Positions in inches from the centre of the mat (x to the right, y down, as AgendaSetups), rotation
// in degrees clockwise.

// Kept here rather than in data/olomoc-table.json, which tools/VassalImport writes again on each import.

/// <summary>
/// A piece of a layout: terrain (manifest id), centre (inches from the centre of the mat), rotation;
/// Objective: « Sabotage »'s objective terrain; NearMarks: kept where it was placed by hand, a little
/// closer than 2″ to an agenda's marker (never over it), the layout still offered with that agenda.
/// </summary>
public sealed record LayoutPiece(string Ref, double X, double Y, int Rotation = 0, bool Objective = false, bool NearMarks = false);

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

    // The objectives' marks of the mats (the centre, the median, the diagonals) leave little room in
    // the middle: a layout clear of all of them holds few pieces there, the others fit the agendas
    // whose marks they leave free (Compatible picks them): one diagonal (Prospection, L'Hypogée perdu),
    // one half (Le réseau pneumatique, Seuls dans le noir), nothing on the mat, or Sabotage. Pieces
    // against the edges and in the corners (touching them, rulebook p.31) fill the rest. Not
    // symmetric: P2 chooses their deployment edge (p.31, step 3).
    public static readonly IReadOnlyList<TableLayout> All =
    [
        // Clear of every mark: every agenda but « Sabotage » (the crate in the corner 1.87″ from (-5, -5), kept).
        new("esplanade",
        [
            new("generateur-3", -1, 6.664, 90), new("bunker-2", -3.3, -1.8, 15), new("generateur", -2.465, -7.65, 90),
            new("caisse-1", 2.2, -2.8, 150), new("bunker", 3.9, 1.661, 105), new("caisse-2", -2.2, 2.9, 135),
            new("tonneaux-1", 2.374, -6.919, 36), new("caisse-2", -7.351, -7.304, 135, NearMarks: true),
        ]),
        new("passage",
        [
            new("generateur", -2.402, 7.65, 90), new("bunker-2", 2.402, 7.176, 15), new("caisse-2", 1.5, -7.197, 120),
            new("tonneaux-1b", -3.472, -0.173, 0), new("tonneaux-1", -0.15, -7.299, 90), new("caisse-2", 3.773, 1.543, 15),
            new("caisse-4", 1.673, -3.321, 61), new("caisse-1", 2.543, 2.48, 0),
        ]),
        // Clear of the rising diagonal's marks (top right, bottom left).
        new("refinery",
        [
            new("bunker", -2, 7.098, 0), new("generateur-1", -6.455, -5.901, 120), new("cuve-4", 6.949, 5.933, 90),
            new("caisse-4", 2.201, 6.87, 30), new("caisse-2", -2.799, -2.098, 45), new("bunker-2", -1.902, -7.268, 90),
            new("tonneaux-1", -3.799, 1.799, 120), new("generateur", 1.505, -4.143, 330), new("generateur", 3.472, -1.987, 303),
        ]),
        new("tanks",
        [
            new("cuve-4", 6.63, 5.972, 105), new("tonneaux-2", -0.4, 7.03, 0), new("caisse-1b", -5.957, -6.148, 120),
            new("tonneaux-1b", 1.7, -5.968, 0), new("bunker-2", -2.1, 2.7, 30), new("bunker", 3.9, 2.3, 60),
            new("cuve-1", -2.9, -2, 120), new("bunker", 3.8, -1.6, 0),
        ]),
        // Clear of the falling diagonal's marks (top left, bottom right).
        new("antenna",
        [
            new("antenne", 6.865, -6.401, 0), new("cuve-1", -4.8, 6.983, 0), new("caisse-3", 0.8, 6.968, 90),
            new("tonneaux-2", 3.4, -2.6, 120), new("generateur", -6.652, 3.2, 60), new("caisse-2", 2.1, -7.373, 45),
            new("tonneaux-1", -1.3, -3.4, 165), new("caisse-1", 3.7, 1.5, 120), new("bunker", -2.2, -7.2, 90),
        ]),
        new("foundry",
        [
            new("cuve-2", -5.813, 6.067, 15), new("generateur-3", 0.1, 6.664, 90), new("caisse-3", 3.9, -4.1, 105),
            new("generateur-1", -1.5, -5.7, 90), new("tonneaux-1", 3.3, 1.7, 135), new("generateur", 3.2, -7.649, 90),
            new("caisse-2", 7.373, -7.303, 135), new("caisse-2", -3.2, 1.3, 30),
        ]),
        // Clear of the marks of the network with accumulator 1 on the right (Seuls dans le noir: as the drawing).
        new("pumps",
        [
            new("antenne", 6.401, -6.7, 90), new("bunker-4", 6.736, 3.8, 30), new("bunker", -7.188, -1.3, 165),
            new("generateur-4", 4.4, -1.7, 30), new("tonneaux-1", 1.8, -7.097, 0), new("caisse-1", -3.7, 1.5, 15),
            new("tonneaux-1b", 1.6, 5.901, 0), new("generateur", 6.53, 7.649, 90), new("bunker-2", -2.3, -7.232, 105),
            new("generateur", -2.4, 6.785, 45),
        ]),
        new("boiler",
        [
            new("cuve-2", 6.334, 5.968, 90), new("caisse-2", 4.2, -7.18, 15), new("bunker", -1.3, -7.097, 0),
            new("tonneaux-1", -1.2, 7.097, 0), new("caisse-4", -3.5, 1.1, 75), new("generateur-4", 7.483, -5.865, 0),
            new("generateur", 3.5, -2.9, 135), new("caisse-1", 3.1, 2, 15), new("bunker-2", -7.245, 2, 45),
            new("tonneaux-2", -7.03, -1.7, 90), new("caisse-2", -2.2, -3.1, 60), new("generateur", 2, 6.53, 0),
        ]),
        // Clear of the marks of the network with accumulator 1 on the left (Seuls dans le noir: the drawing mirrored).
        new("warehouse",
        [
            new("caisse-3", -6.597, -3.8, 90), new("caisse-2", 7.169, -2.2, 165), new("generateur-3", -6.798, 6.066, 0),
            new("tonneaux-2", 1.5, 7.267, 90), new("tonneaux-1b", 5.968, 1.5, 90), new("generateur-4", -5.834, -7.55, 90),
            new("caisse-1", -2.6, 7.298, 90), new("caisse-4", -1.9, -3.6, 90), new("generateur", 1.6, -6.53, 0),
            new("generateur", -2.5, 3.1, 120),
        ]),
        new("casemates",
        [
            new("caisse-2", 7.35, -2, 45), new("caisse-1", -5.2, 7.267, 0), new("bunker-3", -6.866, -6.913, 135),
            new("cuve-4", 3.5, 0.2, 90), new("antenne", 0.7, 6.666, 120), new("bunker-4", -3.7, -3, 105),
            new("caisse-4", -2.5, 3.1, 60), new("tonneaux-1", 2.2, -7.298, 90), new("caisse-1", -1.7, -7.267, 0),
            new("caisse-2", 7.235, 2.1, 60), new("bunker", -7.15, 3.5, 135),
        ]),
        // The centre taken: the agendas with nothing on the mat (Visites, Le Cartographe, the batteries).
        new("depot",
        [
            new("generateur", -3, -6.53, 0), new("caisse-3", 6.401, 2.8, 60), new("caisse-2", -7.223, -7.196, 120),
            new("tonneaux-1b", -6.5, 5.901, 0), new("caisse-4", 1.8, 7.03, 0), new("cuve-3", -0.6, -0.5, 15),
            new("caisse-1", 7.24, 7.137, 15), new("bunker", 1.5, -4.7, 105), new("tonneaux-1", -6.919, 0.7, 120),
            new("cuve-4", 5.8, -6.63, 15), new("bunker-2", -2.4, 7.231, 90), new("cuve-1", 5.901, -2.4, 0),
            new("bunker-2", -7.2, -3.6, 90),
        ]),
        // « Sabotage »: the 3 objective pieces at the centre (another agenda: plain terrain).
        new("plant",
        [
            new("bunker-2", 0.2, -0.2, 120, Objective: true), new("cuve-2", 3.9, 2.8, 105, Objective: true),
            new("tonneaux-1", -4.2, -1.9, 120, Objective: true),
            new("caisse-3", 6.597, -6.932, 90), new("generateur", -2.5, -6.53, 0), new("bunker", -5.7, 7.125, 135),
            new("bunker-4", -6.566, -6.566, 0), new("tonneaux-3", -2.7, 3.7, 75), new("caisse-4", 0.7, 6.869, 30),
            new("cuve-1", 1.9, -5.89, 75), new("bunker-3", 6.891, -2.4, 45), new("caisse-1", -7.128, 2.5, 45),
            new("tonneaux-1", 7.085, 7.188, 75),
        ]),
        new("relay",
        [
            new("caisse-4", 0, -0.4, 45, Objective: true), new("tonneaux-3", -2.6, 3.6, 15, Objective: true),
            new("cuve-1", 3.7, 3, 90, Objective: true),
            new("generateur-3", -6.066, -6.798, 90), new("generateur-2", 7.216, -5.731, 90), new("bunker", -7.069, 3.3, 120),
            new("tonneaux-1", -7.097, 7.298, 90), new("cuve-2", -5.899, -1.5, 165), new("generateur", 7.649, 6.53, 0),
            new("tonneaux-2", 3, -7.03, 90), new("bunker-2", 1.2, 7.176, 30), new("caisse-1", 7.267, 1.6, 90),
            new("generateur", 4.6, -2.2, 135),
        ]),
    ];

    public static TableLayout? Of(string? id) => All.FirstOrDefault(l => l.Id == id);

    /// <summary>The layouts that keep the rules with the agenda's elements (those of its chosen variant).</summary>
    public static IReadOnlyList<TableLayout> Compatible(string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest)
    {
        var list = elements.ToList();
        return All.Where(l => Fits(l, agenda, list, manifest)).ToList();
    }

    /// <summary>
    /// Whether the layout keeps the rules with the agenda's elements. For the layouts here, the answer
    /// is kept (per manifest): the interface asks again at each render, and the geometry is slow in
    /// the browser (WebAssembly).
    /// </summary>
    public static bool Fits(TableLayout layout, string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest)
    {
        var list = elements as IReadOnlyCollection<AgendaElement> ?? elements.ToList();
        if (!All.Contains(layout)) return Problems(layout, agenda, list, manifest).Count == 0;
        var key = string.Join(";", list.Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.Kind},{e.Piece},{e.Ref},{e.X},{e.Y}")));
        return Known.GetOrCreateValue(manifest).GetOrAdd((layout.Id, agenda, key), _ => Problems(layout, agenda, list, manifest).Count == 0);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TableManifest,
        System.Collections.Concurrent.ConcurrentDictionary<(string Layout, string? Agenda, string Elements), bool>> Known = new();

    /// <summary>
    /// Whether a ready-made table may be put down: at the setup (p.31: the terrain once the agenda is
    /// chosen), until the first phase of the game is revealed.
    /// </summary>
    public static bool InSetup(string? agenda, int cycle, int revealed) => agenda is not null && cycle == 1 && revealed == 0;

    /// <summary>
    /// What is on the table that terrain keeps clear of, as agenda elements (inches from the centre):
    /// the markers (the agenda's…). Not the cogs nor their tokens: deployed after the terrain (the solo
    /// System's, deployed with the game, are moved off it, see <see cref="Place"/>).
    /// </summary>
    public static List<AgendaElement> OnTable(OnlineTable table)
    {
        const double half = TableManifest.BoardSize / 2;
        return table.Pieces.Where(p => p is { OnBoard: true, Kind: PieceKind.Marker })
            .Select(p => new AgendaElement(p.Label ?? p.Ref, Math.Round((p.X!.Value - half) / TableManifest.MmPerInch, 3),
                Math.Round((p.Y!.Value - half) / TableManifest.MmPerInch, 3), Ref: p.Ref))
            .ToList();
    }

    /// <summary>
    /// The layouts offered on the table: those keeping the rules with what is on it, and, before
    /// « Placer + distribuer » puts the agenda's elements down (setUp false), with those of each of its
    /// variants too (whichever P1 then places).
    /// </summary>
    public static IReadOnlyList<TableLayout> Offered(string agenda, bool setUp, OnlineTable table, TableManifest manifest)
    {
        var on = OnTable(table);
        var variants = !setUp && AgendaSetups.Of(agenda) is { Variants.Count: > 0 } setup ? setup.Variants : [];
        return All.Where(l => Fits(l, agenda, on, manifest) && variants.All(v => Fits(l, agenda, [.. on, .. v.Elements], manifest))).ToList();
    }

    /// <summary>
    /// A ready-made table put down (a table action, either player): its terrain instead of the table's
    /// (the zones kept: the agenda's), at the setup, if offered. Removed: the terrain taken away, to undo.
    /// </summary>
    public static Problem? Place(OnlineGame g, OnlineTable table, int seat, string? id, TableManifest? manifest, DateTimeOffset now,
        List<PieceBefore> removed)
    {
        if (manifest is null || Of(id) is not { } layout) return Problem.Of("onlineLayout");
        if (g.Agenda is not { } agenda) return Problem.Of("onlineAgendaNone");
        if (!InSetup(agenda.Id, g.Cycle, g.Planning?.Revealed ?? 0)) return Problem.Of("onlineLayoutLate");
        if (!Offered(agenda.Id, DeckRules.Started(g), table, manifest).Contains(layout)) return Problem.Of("onlineLayoutRule");
        if (table.Pieces.Count(p => !TableGeometry.IsSolid(p.Kind, p.Ref)) + layout.Pieces.Count > TableRules.MaxPieces)
            return Problem.Of("onlineTableFull", TableRules.MaxPieces.ToString());
        removed.AddRange(Clear(table));
        Put(g, layout, agenda.Id);
        // The cogs already on the mat (the solo System's): moved off the terrain, as close as possible
        // (as an element put down where another stands); put back when undone.
        var outlines = table.Pieces.Where(p => p.OnBoard && TableGeometry.IsSolid(p.Kind, p.Ref))
            .Select(p => manifest.TerrainOf(p.Ref)?.Outline is { Count: >= 3 } o ? TableGeometry.Place(o, p.X!.Value, p.Y!.Value, p.Rotation) : null)
            .OfType<IReadOnlyList<(double X, double Y)>>().ToList();
        for (var i = 0; i < table.Pieces.Count; i++)
        {
            if (table.Pieces[i] is not { Kind: PieceKind.Cog, OnBoard: true } cog) continue;
            var r = (manifest.Token(cog.Ref)?.Base ?? TableManifest.DefaultBase) / 2.0;
            var (x, y) = TableGeometry.ClearBase(cog.X!.Value, cog.Y!.Value, r, [], outlines: outlines, mat: TableManifest.BoardSize);
            if (Math.Abs(x - cog.X.Value) < 0.05 && Math.Abs(y - cog.Y.Value) < 0.05) continue;
            removed.Add(new PieceBefore { Id = cog.Id, Index = i, Piece = cog.Copy() });
            (cog.X, cog.Y) = (Math.Round(x, 1), Math.Round(y, 1));
        }
        OnlineRules.Log(g, seat, now, "layoutPlaced", layout.Id);
        return null;
    }

    /// <summary>
    /// Every rule the layout breaks with the agenda's elements (empty: none), described (for the tests
    /// and the log). Without contacts: a piece touching another piece or a marker breaks the 2″ too
    /// (to check that nothing counts on a contact by mistake; the layouts here do touch the edges, and a
    /// few pieces touch one another, placed so by hand).
    /// </summary>
    public static IReadOnlyList<string> Problems(TableLayout layout, string? agenda, IEnumerable<AgendaElement> elements, TableManifest manifest,
        bool contacts = true)
    {
        var problems = new List<string>();
        var pieces = new List<(LayoutPiece Piece, IReadOnlyList<(double X, double Y)> Outline, Box Box)>();
        foreach (var p in layout.Pieces)
        {
            if (manifest.TerrainOf(p.Ref) is not { Outline: { Count: >= 3 } outline } t || !TableGeometry.IsSolid(PieceKind.Terrain, t.Id))
            {
                problems.Add($"{p.Ref}: unknown");
                continue;
            }
            var (x, y) = OnMat(p.X, p.Y);
            var placed = TableGeometry.Place(outline, x, y, p.Rotation);
            pieces.Add((p, placed, Box.Of(placed)));
        }
        if (problems.Count > 0) return problems;

        // From the edges: 2″, or touching them (not over them).
        foreach (var (p, _, b) in pieces)
        {
            var edge = Math.Min(Math.Min(b.X0, b.Y0), Math.Min(TableManifest.BoardSize - b.X1, TableManifest.BoardSize - b.Y1));
            if (edge < -Contact || edge > Contact && edge < Gap - Contact) problems.Add($"{Name(p)}: {Inches(edge)} from the edge");
        }
        // From one another: 2″, or touching (far apart by their boxes: no need to look closer).
        for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                if (pieces[i].Box.Gap(pieces[j].Box) >= Gap) continue;
                var d = Distance(pieces[i].Outline, pieces[j].Outline);
                if (d < Gap - Contact && (!contacts || d > Contact || d <= 0 && Overlap(pieces[i].Outline, pieces[j].Outline)))
                    problems.Add($"{Name(pieces[i].Piece)}: {Inches(d)} from {Name(pieces[j].Piece)}");
            }
        // From the agenda's markers (not its zones): 2″, or touching; the batteries, and a piece kept
        // near the marks: room.
        foreach (var e in elements.Where(e => e.Piece == PieceKind.Marker))
        {
            var (x, y) = AgendaSetups.OnMat(e);
            var r = (manifest.Marker(e.Ref)?.Size ?? (double?)manifest.Token(e.Ref)?.Base ?? TableManifest.DefaultBase) / 2;
            foreach (var (p, o, b) in pieces)
            {
                if (b.Gap(new Box(x, y, x, y)) - r >= Gap) continue;
                var d = Distance(o, x, y) - r;
                var bad = Later.Contains(e.Kind) || p.NearMarks ? d < 0 : d < Gap - Contact && (!contacts || d > Contact || d < -Contact);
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
    /// The terrain on the table taken away (locked pieces too: the layout replaces them; not the zones,
    /// the agenda's), as it was and where, to put it back when undone.
    /// </summary>
    public static List<PieceBefore> Clear(OnlineTable table)
    {
        var removed = new List<PieceBefore>();
        for (var i = table.Pieces.Count - 1; i >= 0; i--)
        {
            if (!TableGeometry.IsSolid(table.Pieces[i].Kind, table.Pieces[i].Ref)) continue;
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

    /// <summary>The box around an outline; Gap: the distance between two boxes, never more than between what they hold.</summary>
    private readonly record struct Box(double X0, double Y0, double X1, double Y1)
    {
        public static Box Of(IReadOnlyList<(double X, double Y)> o) => new(o.Min(v => v.X), o.Min(v => v.Y), o.Max(v => v.X), o.Max(v => v.Y));

        public double Gap(Box b)
        {
            var (dx, dy) = (Math.Max(0, Math.Max(b.X0 - X1, X0 - b.X1)), Math.Max(0, Math.Max(b.Y0 - Y1, Y0 - b.Y1)));
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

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
