using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;

namespace Olomoc.Solo;

/// <summary>A point on the mat, in mm from its top-left corner (x to the right, y down).</summary>
public readonly record struct Point(double X, double Y)
{
    public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y);
    public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    public static Point operator *(Point a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public double Dot(Point o) => X * o.X + Y * o.Y;
    public double Cross(Point o) => X * o.Y - Y * o.X;
    public Point Unit => Length < 1e-9 ? new(0, 0) : this * (1 / Length);
    public Point Rotate(double degrees)
    {
        var r = degrees * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        return new(X * c - Y * s, X * s + Y * c);
    }
    public static double Distance(Point a, Point b) => (a - b).Length;
}

/// <summary>A cog on the Block: its first token on the mat (a cog may have several), its side, rank, base and sheet.</summary>
public sealed record BoardCog(int PieceId, int Seat, string CogId, int Rank, Point At, double Radius, CogState State)
{
    public bool OutOfAction => State.OutOfAction;
}

/// <summary>A position a base can reach, and the length of its path there (mm).</summary>
public readonly record struct Reached(Point At, double Travelled);

/// <summary>A base in the way of movement (a cog, a hostile, an objective marker): its piece, centre and radius.</summary>
public sealed record BoardBase(int PieceId, Point At, double Radius);

/// <summary>A piece of terrain: its outline on the mat (closed polygon), blocking the line of sight or not.</summary>
public sealed record BoardTerrain(int PieceId, IReadOnlyList<Point> Outline, bool BlocksSight)
{
    /// <summary>The centre of the circle round it (of its bounding box), and its radius: far from it, no need to look closer.</summary>
    public Point Centre { get; } = Middle(Outline);
    public double Around { get; } = Outline.Max(p => Point.Distance(p, Middle(Outline)));
    private static Point Middle(IReadOnlyList<Point> o) => new((o.Min(p => p.X) + o.Max(p => p.X)) / 2, (o.Min(p => p.Y) + o.Max(p => p.Y)) / 2);
}

/// <summary>
/// The Block as the System sees it, from the online table: the cogs of both sides (their first token on
/// the mat), the bases in the way (cogs, hostiles, objectives), the terrain. Measures in mm.
/// </summary>
public sealed class SoloBoard
{
    public double Size { get; init; } = TableManifest.BoardSize;
    public IReadOnlyList<BoardCog> Cogs { get; init; } = [];
    public IReadOnlyList<BoardBase> Bases { get; init; } = [];
    public IReadOnlyList<BoardTerrain> Terrain { get; init; } = [];

    /// <summary>The ways a template can be laid against a base and the positions reached with it (<see cref="SoloGeometry.Lay"/>, <see cref="SoloGeometry.Reach"/>).</summary>
    internal sealed record Layout(IReadOnlyList<SoloGeometry.Laid> Laid, IReadOnlyList<Reached> Ends);

    /// <summary>The layouts measured, by piece and template: once per board.</summary>
    internal Dictionary<(int PieceId, SoloGeometry.Template Template), Layout> Layouts { get; } = new();

    public BoardCog? Cog(int seat, string cogId) => Cogs.FirstOrDefault(c => c.Seat == seat && c.CogId == cogId);

    /// <summary>The cogs of a side still in play on the Block.</summary>
    public IEnumerable<BoardCog> InPlay(int seat) => Cogs.Where(c => c.Seat == seat && !c.OutOfAction);

    public static SoloBoard Of(OnlineGame g, CatalogService catalog, TableManifest manifest)
    {
        var pieces = g.Table?.Pieces.Where(p => p.OnBoard).OrderBy(p => p.Id).ToList() ?? [];
        var cogs = new List<BoardCog>();
        var bases = new List<BoardBase>();
        var terrain = new List<BoardTerrain>();
        foreach (var p in pieces)
        {
            var at = new Point(p.X!.Value, p.Y!.Value);
            switch (p.Kind)
            {
                case PieceKind.Cog when p.Seat is { } seat:
                    var radius = Radius(p.Ref, catalog, manifest);
                    bases.Add(new(p.Id, at, radius));
                    var state = g.Seats.ElementAtOrDefault(seat)?.State?.Cogs.FirstOrDefault(c => c.CogId == p.Ref);
                    if (state is not null && !cogs.Any(c => c.Seat == seat && c.CogId == p.Ref))
                        cogs.Add(new(p.Id, seat, p.Ref, state.Rank, at, radius, state));
                    break;
                case PieceKind.Marker when (TableGeometry.IsMiniature(p.Kind, p.Ref) || TableGeometry.IsObjective(p.Kind, p.Ref))
                                       && manifest.Marker(p.Ref) is { } marker:   // a hostile, an objective: in the way
                    bases.Add(new(p.Id, at, marker.Size / 2));
                    break;
                case PieceKind.Terrain when TableGeometry.IsSolid(p.Kind, p.Ref) && manifest.TerrainOf(p.Ref) is { } t:   // zones: drawn on the mat, neither blocking nor hiding
                    terrain.Add(new(p.Id, Outline(t, at, p.Rotation), t.Obstructing));
                    break;
            }
        }
        return new SoloBoard { Size = TableManifest.BoardSize, Cogs = cogs, Bases = bases, Terrain = terrain };
    }

    public static double Radius(string cogId, CatalogService catalog, TableManifest manifest) =>
        (manifest.Token(cogId)?.Base ?? catalog.CogById(cogId)?.BaseSize ?? TableManifest.DefaultBase) / 2.0;

    // The terrain's outline (mm from its centre, or its rectangle) turned and put at its place.
    private static IReadOnlyList<Point> Outline(TableTerrain t, Point at, int rotation)
    {
        IEnumerable<Point> local = t.Outline is { Count: >= 3 } outline
            ? outline.Select(p => new Point(p[0], p[1]))
            : [new(-t.Width / 2, -t.Height / 2), new(t.Width / 2, -t.Height / 2), new(t.Width / 2, t.Height / 2), new(-t.Width / 2, t.Height / 2)];
        return local.Select(p => p.Rotate(rotation) + at).ToList();
    }
}
