using System.Text.Json;
using Olomoc.Online;
using Olomoc.Solo;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>
/// The ready-made tables (TableLayouts): the setup's rules (rulebook p.31: terrain 2″ from the edges
/// and from the other elements; « Sabotage »'s objective terrain), offered only where they keep them,
/// put down by « Placer + distribuer » online and in solo.
/// </summary>
public class TableLayoutTests
{
    private static TableManifest M => Manifest.Value;

    // Every agenda online with each of its variants' elements (none: nothing on the mat), and the solo batteries.
    private static IEnumerable<(string Name, string Agenda, IReadOnlyList<AgendaElement> Elements)> Cases()
    {
        foreach (var agenda in OnlineRules.OnlineAgendas)
        {
            var setup = AgendaSetups.Of(agenda);
            if (setup is not { Variants.Count: > 0 }) yield return (agenda, agenda, []);
            else foreach (var v in setup.Variants) yield return ($"{agenda}/{v.Id}", agenda, v.Elements);
        }
        yield return ("solo QUANTAR_BATTERIES", SoloRules.QuantarBatteries, [new AgendaElement("battery", 0, -6, Owner: 1)]);
    }

    [Fact]
    public void Every_layout_has_known_pieces_a_name_and_keeps_the_edges_and_its_spacing()
    {
        Assert.InRange(TableLayouts.All.Count, 8, 14);
        Assert.Equal(TableLayouts.All.Count, TableLayouts.All.Select(l => l.Id).Distinct().Count());
        var texts = new[] { "fr", "en" }.Select(lang =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppData.WwwRoot, "i18n", lang, "ui.json"))).RootElement).ToList();
        foreach (var layout in TableLayouts.All)
        {
            Assert.All(texts, ui => Assert.True(ui.TryGetProperty($"online.layout.{layout.Id}", out _), layout.Id));
            Assert.All(layout.Pieces, p => Assert.True(M.TerrainOf(p.Ref) is { } t && TableGeometry.IsSolid(PieceKind.Terrain, t.Id), p.Ref));
            // 2″ everywhere, or touching (a few pieces placed so by hand).
            Assert.Empty(TableLayouts.Problems(layout, null, [], M));
        }
    }

    // The edges of the mat a piece touches (0 left, 1 top, 2 right, 3 bottom).
    private static IEnumerable<int> Edges(LayoutPiece p)
    {
        var (x, y) = TableLayouts.OnMat(p.X, p.Y);
        var o = TableGeometry.Place(M.TerrainOf(p.Ref)!.Outline!, x, y, p.Rotation);
        double[] gaps = [o.Min(v => v.X), o.Min(v => v.Y), TableManifest.BoardSize - o.Max(v => v.X), TableManifest.BoardSize - o.Max(v => v.Y)];
        return Enumerable.Range(0, 4).Where(i => Math.Abs(gaps[i]) <= TableLayouts.Contact);
    }

    [Fact]
    public void Layouts_put_terrain_against_the_edges_and_in_the_corners_and_differ_between_the_camps()
    {
        foreach (var layout in TableLayouts.All)
        {
            Assert.True(layout.Pieces.Count(p => Edges(p).Any()) >= 2, layout.Id);
            // Not symmetric (P2 chooses their edge): the bottom camp does not see the top camp's table.
            var turned = layout.Pieces.All(p => layout.Pieces.Any(q => q.Ref == p.Ref && Math.Abs(q.X + p.X) < 0.05 && Math.Abs(q.Y + p.Y) < 0.05));
            var mirrored = layout.Pieces.All(p => layout.Pieces.Any(q => q.Ref == p.Ref && Math.Abs(q.X - p.X) < 0.05 && Math.Abs(q.Y + p.Y) < 0.05));
            Assert.False(turned || mirrored, layout.Id);
        }
        Assert.True(TableLayouts.All.SelectMany(l => l.Pieces).Count(p => Edges(p).Count() == 2) >= 6);      // in a corner
    }

    [Fact]
    public void Every_agenda_and_variant_is_offered_ready_made_tables()
    {
        foreach (var (name, agenda, elements) in Cases())
        {
            var offered = TableLayouts.Compatible(agenda, elements, M);
            Assert.True(offered.Count >= 2, $"{name}: {offered.Count}");
            // Offered: keeping the rules.
            Assert.All(offered, l => Assert.Empty(TableLayouts.Problems(l, agenda, elements, M)));
        }
        // Two layouts at least clear of every mark: every agenda but « Sabotage ».
        var everywhere = TableLayouts.All.Where(l => Cases().Where(c => c.Agenda != TableLayouts.Sabotage).All(c => TableLayouts.Fits(l, c.Agenda, c.Elements, M))).ToList();
        Assert.True(everywhere.Count >= 2, string.Join(", ", everywhere.Select(l => l.Id)));
    }

    [Fact]
    public void Sabotage_needs_its_three_objective_pieces_at_the_centre()
    {
        var sabotage = TableLayouts.Compatible(TableLayouts.Sabotage, [], M);
        Assert.NotEmpty(sabotage);
        Assert.All(sabotage, l => Assert.Equal(3, l.Pieces.Count(p => p.Objective)));
        // A layout without them: refused for Sabotage, fine for another agenda.
        var plain = TableLayouts.Of("esplanade")!;
        Assert.False(TableLayouts.Fits(plain, TableLayouts.Sabotage, [], M));
        Assert.True(TableLayouts.Fits(plain, "VISITS", [], M));
        // The one at the centre moved away: no longer touching it.
        var relay = TableLayouts.Of("relay")!;
        var far = relay with { Pieces = [.. relay.Pieces.Select(p => p.Objective && p.Ref == "caisse-4" ? p with { Y = 1.6 } : p)] };
        Assert.Contains(TableLayouts.Problems(far, TableLayouts.Sabotage, [], M), s => s.Contains("touches the centre"));
    }

    [Fact]
    public void Terrain_keeps_2_inches_from_the_markers_unless_touching_and_may_go_over_a_zone()
    {
        // A crate (1.40″ wide, 0.70″ from its centre to its sides) beside a secret (base 30 mm) at the centre.
        var r = 15 / TableManifest.MmPerInch;
        TableLayout At(double x) => new("t", [new("caisse-1", x, 0)]);
        AgendaElement[] secret = [new("secret", 0, 0)];
        var crate = M.TerrainOf("caisse-1")!.Outline!.Min(p => p[0]) / TableManifest.MmPerInch;      // its left side
        Assert.False(TableLayouts.Fits(At(r - crate + 1.9), null, secret, M));
        Assert.True(TableLayouts.Fits(At(r - crate + 2.1), null, secret, M));
        Assert.True(TableLayouts.Fits(At(r - crate + 0.005), null, secret, M));                    // touching it
        Assert.NotEmpty(TableLayouts.Problems(At(r - crate + 0.005), null, secret, M, contacts: false));
        Assert.False(TableLayouts.Fits(At(0), null, secret, M));                                     // over it
        // A zone de Fiel (Seuls dans le noir): terrain may be closer, even over it.
        Assert.True(TableLayouts.Fits(At(-3), null, [new("fiel", -3, 0, Piece: PieceKind.Terrain, Ref: "zone-de-fiel-1")], M));
        // A battery (moved by the players later): only room for it.
        Assert.True(TableLayouts.Fits(At(r - crate + 0.5), null, [new("battery", 0, 0)], M));
        Assert.False(TableLayouts.Fits(At(0), null, [new("battery", 0, 0)], M));
        // A piece kept near the marks (placed by hand): closer than 2″, never over them.
        TableLayout Near(double x) => new("t", [new("caisse-1", x, 0, NearMarks: true)]);
        Assert.Empty(TableLayouts.Problems(Near(r - crate + 1.9), null, secret, M, contacts: false));
        Assert.NotEmpty(TableLayouts.Problems(Near(0), null, secret, M, contacts: false));
        // The edges: 2″, or touching (not over them).
        var side = 8 - M.TerrainOf("caisse-1")!.Outline!.Max(p => p[0]) / TableManifest.MmPerInch;      // its right side on the edge
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", 6, 0)]), null, [], M));
        Assert.True(TableLayouts.Fits(new("t", [new("caisse-1", 5.2, 0)]), null, [], M));
        Assert.True(TableLayouts.Fits(new("t", [new("caisse-1", side - 0.005, 0)]), null, [], M));
        Assert.Empty(TableLayouts.Problems(new("t", [new("caisse-1", side - 0.005, 0)]), null, [], M, contacts: false));
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", side + 0.1, 0)]), null, [], M));
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", side - 1, 0)]), null, [], M));
    }

    // Bo is P1, the agenda chosen, the decks chosen; set up (« Placer + distribuer ») if a variant is given.
    private static async Task<(AppData D, OnlineGame G)> Game(string agenda, string? variant = null, bool setUp = false)
    {
        var (d, g) = await InCycle(agenda);
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        if (setUp) Ok(Do(g, 1, new(OnlineCommandType.SetUp, variant), d));
        return (d, g);
    }

    private static IReadOnlyList<string> Offered(OnlineGame g) =>
        TableLayouts.Offered(g.Agenda!.Id, DeckRules.Started(g), g.Table!, M).Select(l => l.Id).ToList();

    [Fact]
    public async Task A_ready_made_table_replaces_the_tables_terrain_from_the_table_and_is_undone()
    {
        var (d, g) = await Game("PROSPECTION", "h-rise", setUp: true);
        // Terrain put by hand before: replaced; the agenda's secrets: kept clear of.
        Ok(Do(g, 0, new(OnlineCommandType.AddPiece, "antenne", Piece: PieceKind.Terrain, X: 100, Y: 100), d));
        var before = g.Table!.Pieces.Select(p => (p.Id, p.Ref)).ToList();
        Assert.Equal(["esplanade", "passage", "refinery", "tanks"], Offered(g));

        Ok(Do(g, 0, new(OnlineCommandType.SetLayout, "refinery"), d));        // either player: the table is shared
        var layout = TableLayouts.Of("refinery")!;
        var terrain = g.Table.Pieces.Where(p => p.Kind == PieceKind.Terrain).ToList();
        Assert.Equal(layout.Pieces.Select(p => p.Ref).Order(), terrain.Select(p => p.Ref).Order());
        Assert.Equal(5, g.Table.Pieces.Count(p => p.Label == "secret"));
        Assert.All(terrain, p => Assert.False(p.Locked));
        Assert.Contains(g.Log, e => e.Key == "layoutPlaced" && e.Args!.SequenceEqual(["refinery"]));

        // Undone: the terrain as it was, in its place.
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        Assert.Equal(before, g.Table.Pieces.Select(p => (p.Id, p.Ref)));
        Assert.True(DeckRules.Started(g));
    }

    [Fact]
    public async Task Before_the_agendas_elements_are_placed_only_the_tables_fitting_every_variant()
    {
        var (d, g) = await Game("PROSPECTION");
        Assert.Equal(["esplanade", "passage"], Offered(g));
        Assert.Equal("onlineLayoutRule", Key(Do(g, 1, new(OnlineCommandType.SetLayout, "refinery"), d)));
        Ok(Do(g, 1, new(OnlineCommandType.SetLayout, "passage"), d));
        // Then « Placer + distribuer », whichever the variant: the secrets clear of the terrain.
        Ok(Do(g, 1, new(OnlineCommandType.SetUp, "h-fall"), d));
        Assert.Contains("passage", Offered(g));

        // No agenda yet: none.
        var (d2, early) = await Started();
        Ok(Do(early, 0, new(OnlineCommandType.RollInitiative), d2));
        Assert.Equal("onlineAgendaNone", Key(Do(early, 0, new(OnlineCommandType.SetLayout, "esplanade"), d2)));
    }

    [Fact]
    public async Task Zones_kept_Sabotages_objective_terrain_locked_and_none_once_the_game_started()
    {
        var (d, g) = await Game("ALONE_IN_THE_DARK", "drawing", setUp: true);
        Ok(Do(g, 1, new(OnlineCommandType.SetLayout, "pumps"), d));
        Assert.Equal(4, g.Table!.Pieces.Count(p => p.Ref.StartsWith("zone-de-fiel")));
        Assert.Equal(TableLayouts.Of("pumps")!.Pieces.Count + 4, g.Table.Pieces.Count(p => p.Kind == PieceKind.Terrain));
        // Another one: the first one's terrain replaced, the zones still there.
        Ok(Do(g, 1, new(OnlineCommandType.SetLayout, "esplanade"), d));
        Assert.Equal(TableLayouts.Of("esplanade")!.Pieces.Count + 4, g.Table.Pieces.Count(p => p.Kind == PieceKind.Terrain));

        var (d2, sabotage) = await Game("SABOTAGE");
        Assert.Equal(["plant", "relay"], Offered(sabotage));
        Ok(Do(sabotage, 1, new(OnlineCommandType.SetLayout, "relay"), d2));
        var objectives = sabotage.Table!.Pieces.Where(p => p.Label == TableLayouts.ObjectiveLabel).ToList();
        Assert.Equal(3, objectives.Count);
        Assert.All(objectives, p => Assert.True(p.Locked));
        Assert.Equal("onlineLayoutRule", Key(Do(sabotage, 1, new(OnlineCommandType.SetLayout, "esplanade"), d2)));

        // The same layout for another agenda: plain terrain.
        var (d3, visits) = await Game("VISITS");
        Ok(Do(visits, 1, new(OnlineCommandType.SetLayout, "relay"), d3));
        Assert.All(visits.Table!.Pieces, p => Assert.Equal((null, false), (p.Label, p.Locked)));

        // Once a phase is revealed: too late (and unknown tables refused).
        Assert.Equal("onlineLayout", Key(Do(visits, 1, new(OnlineCommandType.SetLayout, "nowhere"), d3)));
        visits.Planning = new OnlinePlanning { Revealed = 1 };
        Assert.Equal("onlineLayoutLate", Key(Do(visits, 1, new(OnlineCommandType.SetLayout, "depot"), d3)));
        Assert.False(TableLayouts.InSetup("VISITS", 1, 1));
        Assert.False(TableLayouts.InSetup("VISITS", 2, 0));
    }

    [Fact]
    public async Task Solo_offers_the_tables_clear_of_the_Systems_cogs_and_puts_one_down()
    {
        var (d, _, cabal) = await Cabals();
        var (g, problems) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "PROSPECTION", Hostility.Amateur, "h-fall"),
            d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.Empty(problems);
        // The System's cogs, deployed with the game: not in the way (the terrain comes before them).
        var on = TableLayouts.OnTable(g!.Table!);
        Assert.Equal(5, on.Count);
        Assert.DoesNotContain(on, e => SoloRules.SystemCogs.Contains(e.Ref));
        var offered = TableLayouts.Offered("PROSPECTION", true, g.Table!, M);
        Assert.NotEmpty(offered);
        Assert.All(offered, l => Assert.Empty(TableLayouts.Problems(l, "PROSPECTION", on, M)));
        Assert.Equal(["esplanade", "passage", "antenna", "foundry"], offered.Select(l => l.Id));        // not the other diagonal's

        var placed = SoloRules.Apply(g, new(OnlineCommandType.SetLayout, "antenna"), d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.True(placed.Ok, string.Join(", ", placed.Problems.Select(p => p.Key)));
        Assert.Equal(TableLayouts.Of("antenna")!.Pieces.Count, g.Table!.Pieces.Count(p => p.Kind == PieceKind.Terrain));

        // Visites, « Relais »: a tank over the System's cog on the left point, moved off it, as close as possible.
        (g, problems) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "VISITS", Hostility.Amateur), d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.Empty(problems);
        var cogs = g!.Table!.Pieces.Where(p => p.Kind == PieceKind.Cog).Select(p => (p.Id, p.X, p.Y)).ToList();
        var result = SoloRules.Apply(g, new(OnlineCommandType.SetLayout, "relay"), d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.True(result.Ok, string.Join(", ", result.Problems.Select(p => p.Key)));
        var terrain = g.Table.Pieces.Where(p => p.Kind == PieceKind.Terrain)
            .Select(p => TableGeometry.Place(M.TerrainOf(p.Ref)!.Outline!, p.X!.Value, p.Y!.Value, p.Rotation)).ToList();
        foreach (var cog in g.Table.Pieces.Where(p => p.Kind == PieceKind.Cog))
        {
            var r = (M.Token(cog.Ref)?.Base ?? TableManifest.DefaultBase) / 2.0;
            Assert.All(terrain, o => Assert.True(TableLayouts.Distance(o, cog.X!.Value, cog.Y!.Value) >= r - 0.5, cog.Ref));
        }
        Assert.NotEqual(cogs, g.Table.Pieces.Where(p => p.Kind == PieceKind.Cog).Select(p => (p.Id, p.X, p.Y)).ToList());
        // Undone: the cogs back on their points.
        Assert.True(SoloRules.Apply(g, new(OnlineCommandType.Undo), d.Catalog, Manifest.Value, new Random(1), Now).Ok);
        Assert.Equal(cogs, g.Table.Pieces.Where(p => p.Kind == PieceKind.Cog).Select(p => (p.Id, p.X, p.Y)).ToList());
        Assert.Empty(g.Table.Pieces.Where(p => p.Kind == PieceKind.Terrain));
    }
}
