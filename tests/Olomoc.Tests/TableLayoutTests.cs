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
        yield return ("solo QUANTAR_BATTERIES", SoloRules.QuantarBatteries, [SoloRules.SystemBattery]);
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
            // Never counting on a contact, too fine for the eye: 2″ everywhere.
            Assert.Empty(TableLayouts.Problems(layout, null, [], M, contacts: false));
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
            // Offered: keeping the rules, without a contact.
            Assert.All(offered, l => Assert.Empty(TableLayouts.Problems(l, agenda, elements, M, contacts: false)));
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
        // The edges: 2″, or touching (not over them).
        var side = 8 - M.TerrainOf("caisse-1")!.Outline!.Max(p => p[0]) / TableManifest.MmPerInch;      // its right side on the edge
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", 6, 0)]), null, [], M));
        Assert.True(TableLayouts.Fits(new("t", [new("caisse-1", 5.2, 0)]), null, [], M));
        Assert.True(TableLayouts.Fits(new("t", [new("caisse-1", side - 0.005, 0)]), null, [], M));
        Assert.Empty(TableLayouts.Problems(new("t", [new("caisse-1", side - 0.005, 0)]), null, [], M, contacts: false));
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", side + 0.1, 0)]), null, [], M));
        Assert.False(TableLayouts.Fits(new("t", [new("caisse-1", side - 1, 0)]), null, [], M));
    }

    // « Placer + distribuer » by P1 (Bo) with a ready-made table, the decks chosen.
    private static async Task<(AppData D, OnlineGame G)> Decks(string agenda)
    {
        var (d, g) = await InCycle(agenda);
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        return (d, g);
    }

    [Fact]
    public async Task Placer_puts_the_layouts_terrain_instead_of_the_tables_and_undoes_it()
    {
        var (d, g) = await Decks("PROSPECTION");
        // Terrain put by hand before: replaced.
        Ok(Do(g, 0, new(OnlineCommandType.AddPiece, "antenne", Piece: PieceKind.Terrain, X: 100, Y: 100), d));
        Ok(Do(g, 1, new(OnlineCommandType.AddPiece, "objective", Piece: PieceKind.Marker, X: 30, Y: 30), d));
        var before = g.Table!.Pieces.Select(p => (p.Id, p.Ref)).ToList();

        Ok(Do(g, 1, new(OnlineCommandType.SetUp, "h-rise", Layout: "refinery"), d));
        var layout = TableLayouts.Of("refinery")!;
        var terrain = g.Table.Pieces.Where(p => p.Kind == PieceKind.Terrain).ToList();
        Assert.Equal(layout.Pieces.Select(p => p.Ref).Order(), terrain.Select(p => p.Ref).Order());
        Assert.DoesNotContain(terrain, p => p.Ref == "antenne");
        Assert.Contains(g.Table.Pieces, p => p.Ref == "objective" && p.Label is null);            // the marker kept
        Assert.Equal(5, g.Table.Pieces.Count(p => p.Label == "secret"));
        Assert.All(terrain, p => Assert.False(p.Locked));
        Assert.Contains(g.Log, e => e.Key == "layoutPlaced" && e.Args!.SequenceEqual(["refinery"]));

        // Undone: the terrain as it was, the agenda's elements off the mat.
        Ok(Do(g, 1, new(OnlineCommandType.Undo), d));
        Assert.Equal(before, g.Table.Pieces.Select(p => (p.Id, p.Ref)));
        Assert.False(DeckRules.Started(g));
    }

    [Fact]
    public async Task Placer_keeps_the_agendas_zones_and_locks_Sabotages_objective_terrain()
    {
        var (d, g) = await Decks("ALONE_IN_THE_DARK");
        Ok(Do(g, 1, new(OnlineCommandType.SetUp, "drawing", Layout: "pumps"), d));
        Assert.Equal(4, g.Table!.Pieces.Count(p => p.Ref.StartsWith("zone-de-fiel")));
        Assert.Equal(TableLayouts.Of("pumps")!.Pieces.Count + 4, g.Table.Pieces.Count(p => p.Kind == PieceKind.Terrain));

        var (d2, sabotage) = await Decks("SABOTAGE");
        Ok(Do(sabotage, 1, new(OnlineCommandType.SetUp, null, Layout: "relay"), d2));
        var objectives = sabotage.Table!.Pieces.Where(p => p.Label == TableLayouts.ObjectiveLabel).ToList();
        Assert.Equal(3, objectives.Count);
        Assert.All(objectives, p => Assert.True(p.Locked));
        Assert.Contains(objectives, p => p.Ref == "caisse-4");

        // The same layout for another agenda: plain terrain.
        var (d3, visits) = await Decks("VISITS");
        Ok(Do(visits, 1, new(OnlineCommandType.SetUp, null, Layout: "relay"), d3));
        Assert.All(visits.Table!.Pieces, p => Assert.Equal((null, false), (p.Label, p.Locked)));
    }

    [Fact]
    public async Task Placer_refuses_a_layout_breaking_the_rules_and_changes_nothing()
    {
        var (d, g) = await Decks("PROSPECTION");
        Assert.Equal("onlineLayout", Key(Do(g, 1, new(OnlineCommandType.SetUp, "h-rise", Layout: "nowhere"), d)));
        // The rising diagonal's layout over the falling diagonal's secrets.
        Assert.Equal("onlineLayoutRule", Key(Do(g, 1, new(OnlineCommandType.SetUp, "h-fall", Layout: "refinery"), d)));
        Assert.Equal("onlineLayoutRule", Key(Do(g, 1, new(OnlineCommandType.SetUp, "h-rise", Layout: "plant"), d)));
        Assert.Equal("onlineAgendaVariant", Key(Do(g, 1, new(OnlineCommandType.SetUp, "moon", Layout: "esplanade"), d)));
        Assert.Empty(g.Table!.Pieces);
        Assert.False(DeckRules.Started(g));

        var (d2, sabotage) = await Decks("SABOTAGE");
        Assert.Equal("onlineLayoutRule", Key(Do(sabotage, 1, new(OnlineCommandType.SetUp, null, Layout: "esplanade"), d2)));
    }

    [Fact]
    public async Task Solo_sets_up_a_ready_made_table_drawing_a_variant_it_fits()
    {
        var (d, _, cabal) = await Cabals();
        foreach (var seed in new[] { 1, 2, 3, 4 })
        {
            var (g, problems) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "PROSPECTION", Hostility.Amateur, Layout: "foundry"),
                d.Catalog, Manifest.Value, new Random(seed), Now);
            Assert.Empty(problems);
            Assert.Equal(TableLayouts.Of("foundry")!.Pieces.Count, g!.Table!.Pieces.Count(p => p.Kind == PieceKind.Terrain));
            Assert.Contains(g.Log, e => e.Key == "agendaPlaced" && e.Args![1] == "h-fall");
        }
        // Offered for the solo agendas, those of its variant.
        Assert.Contains(SoloRules.Layouts("PROSPECTION", null, M), l => l.Id == "tanks");
        Assert.DoesNotContain(SoloRules.Layouts("PROSPECTION", "h-fall", M), l => l.Id == "tanks");
        Assert.All(SoloRules.Agendas, a => Assert.NotEmpty(SoloRules.Layouts(a, null, M)));

        var (none, refused) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "PROSPECTION", Hostility.Amateur, "h-rise", Layout: "foundry"),
            d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.Null(none);
        Assert.Equal("onlineLayoutRule", Assert.Single(refused).Key);
    }
}
