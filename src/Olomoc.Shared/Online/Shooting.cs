using Olomoc.Solo;

namespace Olomoc.Online;

/// <summary>
/// A base on the Block, for the line of sight and the ranged attack: a cog (its side, its cards' equipment,
/// stunned or not) or a hostile (no side).
/// </summary>
public sealed record ShotBase(int PieceId, Point At, double Radius, int? Seat, string? CogId = null,
    IReadOnlyList<string>? Equipment = null, bool Stunned = false)
{
    public bool Hostile => Seat is null;
    public bool Carries(string equipmentId) => Equipment?.Contains(equipmentId) == true;
}

/// <summary>A marker of the Block (an objective): two rouages in contact with the same 30 mm marker are engaged.</summary>
public sealed record ShotMarker(Point At, double Radius);

/// <summary>
/// What the Block does not show: the shooter's Tir on its card (null: a hostile, its profile a card image),
/// the slot of Oskar Borgo's activation card once revealed (« Un tir, un mort »), « Trame noire » in play.
/// </summary>
public sealed record ShotContext(int? Tir, int? OskarSlot = null, bool TrameNoire = false);

/// <summary>Why the shooter cannot make a ranged attack.</summary>
public enum ShotBlock { NoTir, Engaged, Stunned, TrameNoire }

/// <summary>
/// Another base seen from the shooter: a clear line to it (null: out of sight) or, out of sight, the line
/// toward it up to the décor cutting it; whether it is an adverse rouage or a hostile, engaged, its distance
/// (″, edge to edge); its maluses (long range unless cancelled by Lumen, cover, Camouflage), Fumigènes
/// maybe protecting it, the shooter's Tir after them; its rank among the eligible targets (1: the valid one).
/// </summary>
public sealed record ShotTarget(ShotBase Base, (Point From, Point To)? Line, (Point From, Point To)? Cut, bool Adverse, bool Engaged,
    double Distance, bool LongRange, bool Lumen, bool Cover, bool Camouflage, bool Smoke, int Malus, int? Final, int? Rank)
{
    public bool Seen => Line is not null;
    public bool Eligible => Rank is not null;
}

/// <summary>
/// The shooter: its Tir (card, Fusil de contrebande, Un tir un mort), why it cannot shoot, who engages it;
/// the other bases, the closest first.
/// </summary>
public sealed record ShotOf(ShotBase Shooter, int? Tir, bool Rifle, int? Oskar, IReadOnlyList<ShotBlock> Blocks,
    IReadOnlyList<ShotBase> EngagedBy, IReadOnlyList<ShotTarget> Targets);

/// <summary>A base engaged (rulebook p.12), and the adverse bases engaging it.</summary>
public sealed record Engaged(ShotBase Base, IReadOnlyList<ShotBase> By);

/// <summary>
/// The ranged attack (rulebook p.23): the attacker, with a Tir above 0 and libre, targets an adverse rouage
/// or a hostile in line of sight and libre, the closest such one; no maximum range; maluses: beyond 4″ −2,
/// à couvert (in contact with a décor, zones aside) −1. Libre (p.12): in no threat zone (1″) of an adverse
/// rouage or hostile; two rouages in contact with the same 30 mm marker are engaged; a stunned rouage
/// (p.18) has no threat zone and makes no attack. Cards: Lumen, Camouflage, Fusil de contrebande,
/// Fumigènes, Un tir un mort, Trame noire.
/// </summary>
public static class Shooting
{
    /// <summary>Lumen: an allied rouage targeting a rouage within 4″ of the bearer takes no distance malus.</summary>
    public const string Lumen = "E08";
    /// <summary>Camouflage: the bearer, targeted, lowers the attacker's Tir by 1.</summary>
    public const string Camouflage = "E34";
    /// <summary>Fusil de contrebande: the bearer has a Tir of 5.</summary>
    public const string Rifle = "E35";
    /// <summary>Fumigènes (active): the bearer and the rouages within 2″ of it cannot be targeted.</summary>
    public const string Smoke = "E43";
    /// <summary>Oskar Borgo (« Un tir, un mort »): +X Tir, X the slot of his activation card once revealed.</summary>
    public const string Oskar = "2R21";
    /// <summary>The ministry « Trame noire »: no ranged attack of a non-hostile rouage until the end of the cycle.</summary>
    public const string TrameNoire = "trame-noire";

    public const double Inch = TableManifest.MmPerInch;
    private const double Slack = SoloGeometry.Slack;
    private const double LongRange = 4 * Inch, SmokeRange = 2 * Inch, LumenRange = 4 * Inch, MarkerSize = 30;

    /// <summary>
    /// The ranged attack of <paramref name="shooter"/> on the <paramref name="others"/> (every other base on
    /// the Block), with the terrain blocking the sight, the solid terrain (cover) and the markers.
    /// </summary>
    public static ShotOf Of(ShotBase shooter, IReadOnlyList<ShotBase> others, IReadOnlyList<IReadOnlyList<Point>> blocking,
        IReadOnlyList<IReadOnlyList<Point>> solid, IReadOnlyList<ShotMarker> markers, ShotContext context)
    {
        List<ShotBase> all = [shooter, .. others];
        var contacts = Contacts(markers);

        var rifle = !shooter.Hostile && shooter.Carries(Rifle);
        var oskar = shooter.CogId == Oskar ? context.OskarSlot : null;
        var tir = !shooter.Hostile && (rifle ? 5 : context.Tir) is { } card ? card + (oskar ?? 0) : (int?)null;
        var engagedBy = EngagedBy(shooter, all, contacts);
        List<ShotBlock> blocks = [];
        if (tir is 0) blocks.Add(ShotBlock.NoTir);
        if (engagedBy.Count > 0) blocks.Add(ShotBlock.Engaged);
        if (shooter.Stunned) blocks.Add(ShotBlock.Stunned);
        if (context.TrameNoire && !shooter.Hostile) blocks.Add(ShotBlock.TrameNoire);

        var targets = others.Select(t =>
        {
            var line = LineOfSight.Witness(shooter.At, shooter.Radius, t.At, t.Radius, blocking);
            (Point, Point)? cut = null;
            if (line is null)
            {
                // Centre to centre, from the edge of the base: up to the first décor met (always one, or it would see).
                var edge = shooter.At + (t.At - shooter.At).Unit * shooter.Radius;
                cut = LineOfSight.FirstHit(edge, t.At, blocking) is { } hit ? (edge, hit) : null;
            }
            var adverse = Adverse(shooter, t);
            var gap = Gap(shooter, t);
            var longRange = gap > LongRange + Slack;
            var lumen = longRange && !shooter.Hostile
                && others.Any(a => a.Seat == shooter.Seat && a.Carries(Lumen) && Gap(a, t) <= LumenRange + Slack);
            var cover = solid.Any(o => SoloGeometry.SegmentPolygon(t.At, t.At, o) <= t.Radius + Slack);
            var camouflage = t.Carries(Camouflage);
            var smoke = all.Any(s => !s.Hostile && s.Carries(Smoke) && (s == t || Gap(s, t) <= SmokeRange + Slack));
            var malus = (longRange && !lumen ? 2 : 0) + (cover ? 1 : 0) + (camouflage ? 1 : 0);
            return new ShotTarget(t, line, cut, adverse, EngagedBy(t, all, contacts).Count > 0, Math.Max(0, gap) / Inch,
                longRange, lumen, cover, camouflage, smoke, malus, tir is { } value ? Math.Max(0, value - malus) : null, null);
        }).OrderBy(t => t.Distance).ToList();

        // Ranked by distance among the eligible ones (adverse, seen, libre); the same distance, the same rank.
        var eligible = targets.Where(t => t.Adverse && t.Seen && !t.Engaged).ToList();
        targets = targets.Select(t => t.Adverse && t.Seen && !t.Engaged
            ? t with { Rank = 1 + eligible.Count(o => o.Distance * Inch < t.Distance * Inch - Slack) }
            : t).ToList();
        return new ShotOf(shooter, tir, rifle, oskar, blocks, engagedBy, targets);
    }

    /// <summary>Adverse to each other: cogs of both sides, a cog and a hostile (hostiles are not adverse to one another).</summary>
    public static bool Adverse(ShotBase a, ShotBase b) => a.Hostile ? !b.Hostile : b.Hostile || a.Seat != b.Seat;

    /// <summary>
    /// The adverse bases engaging <paramref name="b"/> (not stunned): within 1″ of it, or in contact with a
    /// 30 mm marker it is in contact with too.
    /// </summary>
    public static IReadOnlyList<ShotBase> EngagedBy(ShotBase b, IEnumerable<ShotBase> all, IReadOnlyList<ShotMarker> markers) =>
        all.Where(o => o.PieceId != b.PieceId && !o.Stunned && Adverse(b, o)
            && (Gap(b, o) <= SoloGeometry.ThreatZone + Slack || markers.Any(m => Touches(b, m) && Touches(o, m)))).ToList();

    /// <summary>
    /// Every engaged base of the Block, with who engages it: no line of sight needed. Not always both ways:
    /// a stunned rouage is engaged but engages no one.
    /// </summary>
    public static IReadOnlyList<Engaged> Engagements(IReadOnlyList<ShotBase> all, IReadOnlyList<ShotMarker> markers)
    {
        var contacts = Contacts(markers);
        return all.Select(b => new Engaged(b, EngagedBy(b, all, contacts))).Where(e => e.By.Count > 0).ToList();
    }

    // The markers of 30 mm (objectives): two rouages in contact with the same one are engaged.
    private static List<ShotMarker> Contacts(IReadOnlyList<ShotMarker> markers) =>
        markers.Where(m => Math.Abs(m.Radius * 2 - MarkerSize) <= 1).ToList();

    private static bool Touches(ShotBase b, ShotMarker m) => Point.Distance(b.At, m.At) - b.Radius - m.Radius <= Slack;

    // Edge to edge (mm).
    private static double Gap(ShotBase a, ShotBase b) => Point.Distance(a.At, b.At) - a.Radius - b.Radius;
}
