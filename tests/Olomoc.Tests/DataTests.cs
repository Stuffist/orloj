using System.Text.Json;
using System.Text.RegularExpressions;
using Olomoc.Components;
using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;
using Olomoc.Solo;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>
/// The static data (src/Olomoc.Shared/wwwroot): language packs against the neutral card catalog, every
/// image named, the showcase's cabals, the game's decks, the table's manifest, the agendas' setups and the ready-made tables.
/// </summary>
public class DataTests
{
    private const string Ref = LocalizationService.ReferenceLanguage;
    private static readonly Regex Pictogram = new(@"\{[^{}]*\}");

    private static JsonElement Catalog => AppData.Json("data", "olomoc-catalog.json");
    private static JsonElement Cards(string lang) => AppData.Json("i18n", lang, "cards.json");

    // Cogs and equipment of the catalog, with their number of abilities.
    private static IEnumerable<(string Section, string Id, int Abilities)> Entries() =>
        new[] { "cogs", "equipment" }.SelectMany(section => Catalog.GetProperty(section).EnumerateArray()
            .Select(e => (section, e.GetProperty("id").GetString()!, e.GetProperty("abilities").GetArrayLength())));

    private static JsonElement? Get(JsonElement obj, params string[] path)
    {
        foreach (var key in path)
        {
            if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var next)) return null;
            obj = next;
        }
        return obj;
    }

    private static void AssertTexts(IEnumerable<string> keys) =>
        Assert.All(AppData.Languages, lang =>
        {
            var ui = AppData.Ui(lang);
            Assert.All(keys, k => Assert.True(ui.TryGetProperty(k, out _), $"{lang}: {k}"));
        });

    // ---- Language packs ----

    [Fact]
    public void The_reference_language_is_complete_the_others_contain_nothing_unknown()
    {
        var problems = new List<string>();
        var fr = Cards(Ref);
        foreach (var (section, id, count) in Entries())
        {
            if (Get(fr, section, id, "name") is null) problems.Add($"{section}/{id}/name");
            if (Get(fr, section, id, "abilities") is not { } abilities || abilities.GetArrayLength() != count) problems.Add($"{section}/{id}/abilities");
            else problems.AddRange(abilities.EnumerateArray().Select((a, i) => (a, i))
                .Where(x => Get(x.a, "name") is null || Get(x.a, "gameEffect") is null).Select(x => $"{section}/{id}/abilities[{x.i}]"));
        }
        problems.AddRange(Catalog.GetProperty("ministries").EnumerateArray().Select(m => m.GetProperty("code").GetString()!)
            .Where(m => Get(fr, "ministries", m, "name") is null).Select(m => $"ministries/{m}"));
        problems.AddRange(AppData.Json("data", "olomoc-factions.json").GetProperty("factions").EnumerateArray().Select(f => f.GetProperty("code").GetString()!)
            .Where(f => Get(fr, "factions", f, "name") is null).Select(f => $"factions/{f}"));
        var ui = AppData.Ui(Ref);
        problems.AddRange(GameTokens.All.Where(t => !ui.TryGetProperty(t.LabelKey, out _)).Select(t => t.LabelKey));

        var ids = Entries().ToDictionary(e => (e.Section, e.Id), e => e.Abilities);
        var uiKeys = ui.EnumerateObject().Select(p => p.Name).ToHashSet();
        foreach (var lang in AppData.Languages.Where(l => l != Ref))
        {
            var cards = Cards(lang);
            Assert.Equal(lang, cards.GetProperty("language").GetString());
            foreach (var section in new[] { "cogs", "equipment" })
                if (Get(cards, section) is { } entries)
                    foreach (var p in entries.EnumerateObject())
                        if (!ids.TryGetValue((section, p.Name), out var count)) problems.Add($"{lang}: {section}/{p.Name} unknown");
                        else if (Get(p.Value, "abilities") is { } a && a.GetArrayLength() > count) problems.Add($"{lang}: {section}/{p.Name} has too many abilities");
            problems.AddRange(AppData.Ui(lang).EnumerateObject().Select(p => p.Name).Where(k => !uiKeys.Contains(k)).Select(k => $"{lang}: unknown ui key {k}"));
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void Pictograms_are_known_and_identical_in_every_language()
    {
        var problems = new List<string>();
        var reference = Cards(Ref);
        List<string> Tokens(string? effect) => effect is null ? [] : Pictogram.Matches(effect).Select(m => m.Value).Order().ToList();
        foreach (var lang in AppData.Languages)
        {
            var cards = Cards(lang);
            foreach (var (section, id, _) in Entries())
                if (Get(cards, section, id, "abilities") is { } abilities)
                    foreach (var (a, i) in abilities.EnumerateArray().Select((a, i) => (a, i)))
                    {
                        if (Get(a, "gameEffect")?.GetString() is not { } effect) continue;
                        var tokens = Tokens(effect);
                        problems.AddRange(tokens.Where(t => !GameTokens.IsKnown(t)).Select(t => $"{lang}: {section}/{id}[{i}] unknown pictogram {t}"));
                        var refEffect = Get(reference, section, id, "abilities")?.EnumerateArray().ElementAtOrDefault(i);
                        if (!tokens.SequenceEqual(Tokens(refEffect is { } r ? Get(r, "gameEffect")?.GetString() : null)))
                            problems.Add($"{lang}: {section}/{id}[{i}] pictograms different from {Ref}");
                    }
        }
        Assert.Empty(problems);
    }

    // ---- Showcase ----

    [Fact]
    public async Task Showcase_cabals_named_in_the_reference_language_and_legal_published_ones_with_published_cards()
    {
        var d = await AppData.GetAsync();
        var showcase = d.Catalog.Catalog.Showcase;
        Assert.Equal(showcase.Count, showcase.Select(s => s.Id).Distinct().Count());
        Assert.All(showcase, s =>
        {
            Assert.Matches(CatalogEditRules.IdPattern(), s.Id);
            Assert.NotNull(Get(Cards(Ref), "showcase", s.Id, "name"));
            Assert.Empty(d.Catalog.Check(d.Catalog.ToCabal(s)));
            if (s.Published)
                Assert.All(s.Cogs, slot => Assert.True(d.Catalog.CogById(slot.Cog) is { Published: true }
                    && (slot.Equipment is null || d.Catalog.EquipmentById(slot.Equipment) is { Published: true }), $"{s.Id}: {slot.Cog}"));
        });
        var ids = showcase.Select(s => s.Id).ToHashSet();
        Assert.All(AppData.Languages, lang => Assert.All(Get(Cards(lang), "showcase")?.EnumerateObject().Select(p => p.Name) ?? [],
            id => Assert.Contains(id, ids)));
    }

    // ---- Images and decks ----

    [Fact]
    public async Task Every_image_named_exists()
    {
        var d = await AppData.GetAsync();
        var languages = new string?[] { null }.Concat(CardSheet.ImageLanguages).ToList();
        // Cards, faction and Ministry emblems (served under Assets.Base), in French and in each language with images of its own.
        var served = d.Catalog.Catalog.Cogs.Select(c => c.Id).Concat(d.Catalog.Catalog.Equipment.Select(e => e.Id))
            .SelectMany(id => languages.Select(language => CardSheet.ImagePath(id, language)))
            .Concat(d.Catalog.AllFactions.Select(f => Emblem.FactionPath(f.Code)))
            .Concat(d.Catalog.Catalog.Ministries.Select(m => Emblem.MinistryPath(m.Code)))
            .Select(p => p[Assets.Base.Length..]);
        // The game's cards with their big copy, the activation card of each cog.
        var decks = languages.SelectMany(language =>
                CardDecks.Ministries.Select(m => CardDecks.Image(m.Id, language))
                .Concat(CardDecks.Artifacts.Where(a => a.Source is not null).Select(a => CardDecks.Image(a.Id, language)))
                .Concat(CardDecks.Hostiles.SelectMany(h => new[] { CardDecks.Front(h, language), CardDecks.Back(h, language) }))
                .Concat(Enumerable.Range(1, CardDecks.PropagandaImages).Select(n => CardDecks.Propaganda(n, language)))
                .Append(CardDecks.PropagandaImage(CardDecks.SurNosVies, language)))
            .Concat(d.Catalog.Catalog.Cogs.Select(c => CardDecks.Activation(c.Id)))
            .ToList();
        // The table's.
        var m = Manifest.Value;
        var table = m.Boards.Select(b => b.Image).Concat(m.Terrain.Select(t => t.Image)).Concat(m.Markers.Select(x => x.Image))
            .Concat(m.Tokens.Select(t => t.Image)).Concat((m.Templates ?? []).Select(t => t.Image)).ToList();
        Assert.All(table, image => Assert.StartsWith(TableManifest.Images, image));

        var missing = served.Concat(decks).Concat(decks.Select(CardDecks.Zoom)).Concat(table)
            .Where(image => !File.Exists(Path.Combine(AppData.WwwRoot, image)));
        Assert.Empty(missing);
    }

    [Fact]
    public void Decks_as_printed_two_ministry_decks_of_9_two_artefact_decks_of_12()
    {
        foreach (var deck in Decks.Ministries)
        {
            var cards = CardDecks.MinistryDeck(deck).Select(id => CardDecks.Ministry(id)!).ToList();
            Assert.Equal(9, cards.Count);
            Assert.Equal(2, cards.Count(m => m.Axe));
            Assert.All(cards, m => Assert.Equal(4, m.Rank));
            Assert.All(cards.Where(m => !m.Axe), m => Assert.InRange(m.Slot!.Value, 1, 5));
            Assert.All(cards, m => Assert.False(string.IsNullOrWhiteSpace(CardDecks.Text(m)), m.Id));
        }
        foreach (var deck in Decks.Artifacts)
        {
            var cards = CardDecks.ArtifactDeck(deck).Select(id => CardDecks.Artifact(id)!).ToList();
            Assert.Equal(12, cards.Count);
            Assert.All(cards, a => Assert.Contains(a.Priority, new int?[] { 1, 2 }));
            Assert.All(cards, a => Assert.False(string.IsNullOrWhiteSpace(CardDecks.Text(a)), a.Id));
        }
    }

    // ---- The table ----

    [Fact]
    public async Task Table_manifest_follows_the_rules_and_the_catalog()
    {
        var (d, m) = (await AppData.GetAsync(), Manifest.Value);
        // The sizes of the rules: a 16″ mat, 30 mm objectives, a 25 mm push template.
        Assert.Equal(16 * TableManifest.MmPerInch, TableManifest.BoardSize, 6);
        Assert.Contains(m.Boards, b => b.Id == TableRules.DefaultBoard);
        Assert.All(m.Boards, b => Assert.Equal(TableManifest.BoardSize, b.Size));
        Assert.All(m.Markers.Where(x => x.Id.StartsWith("objective")), x => Assert.Equal(30, x.Size));
        Assert.Equal(["move", "push"], (m.Templates ?? []).Select(t => t.Id));
        Assert.Equal((25.0, 25.0), (m.Template("push")!.Length, m.Template("push")!.Width));

        // Tokens: catalog cards on a base; nearly every cog has one (a newer one is drawn with its initials).
        Assert.All(m.Tokens, t => Assert.True((d.Catalog.CogById(t.Id) is not null || d.Catalog.EquipmentById(t.Id) is not null) && t.Base is 30 or 40 or 50, t.Id));
        var without = d.Catalog.Catalog.Cogs.Where(c => c.Published && m.Token(c.Id) is null).Select(c => c.Id).ToList();
        Assert.True(without.Count <= 2, string.Join(", ", without));

        // Solid terrain: an outline drawn within its image.
        foreach (var t in m.Terrain.Where(t => TableGeometry.IsSolid(PieceKind.Terrain, t.Id)))
        {
            Assert.True(t.Outline is { Count: >= 3 }, t.Id);
            Assert.All(t.Outline!, p => Assert.True(Math.Abs(p[0]) <= t.Width / 2 + 0.1 && Math.Abs(p[1]) <= t.Height / 2 + 0.1, $"{t.Id}: {p[0]}, {p[1]}"));
        }

        AssertTexts(m.Boards.Select(b => $"online.table.board.{b.Id}")
            .Concat(m.Terrain.Select(t => t.Type).Distinct().Select(t => $"online.table.terrain.{t}"))
            .Concat(m.Markers.Select(x => $"online.table.marker.{x.Id}"))
            .Concat((m.Templates ?? []).Select(x => $"online.table.template.{x.Id}")));
    }

    [Fact]
    public void Agenda_setups_lie_on_the_marks_of_the_mats_with_known_pieces_and_texts()
    {
        Assert.Equal(Agendas.All.Order(), AgendaSetups.All.Select(a => a.Id).Order());
        // Printed on both mats: the centre, 2 on the horizontal median, 4 on the diagonals.
        var (mid, diagonal) = (AgendaSetups.M, AgendaSetups.D);
        (double, double)[] marks = [(0, 0), (-mid, 0), (mid, 0), (-diagonal, -diagonal), (diagonal, -diagonal), (-diagonal, diagonal), (diagonal, diagonal)];
        foreach (var setup in AgendaSetups.All)
        {
            Assert.Equal(setup.Variants.Count, setup.Variants.Select(v => v.Id).Distinct().Count());
            Assert.All(setup.Variants, v => Assert.NotEmpty(v.Elements));
            foreach (var e in setup.Variants.SelectMany(v => v.Elements))
            {
                Assert.True(e.Piece == PieceKind.Terrain ? Manifest.Value.TerrainOf(e.Ref) is not null : Manifest.Value.Marker(e.Ref) is not null, $"{setup.Id}: {e.Ref}");
                if (setup.Id != "QUANTAR_BATTERIES") Assert.Contains((e.X, e.Y), marks);      // the batteries: put down freely
            }
        }
        AssertTexts(AgendaSetups.All.Select(s => $"online.agenda.note.{s.Id}")
            .Concat(AgendaSetups.All.SelectMany(s => s.Variants).Select(v => $"online.agenda.variant.{v.Id}"))
            .Concat(AgendaSetups.All.SelectMany(s => s.Variants).SelectMany(v => v.Elements).Select(e => $"online.agenda.element.{e.Kind}")));
    }

    [Fact]
    public void Ready_made_tables_keep_the_setup_rules_and_every_agenda_is_offered_some()
    {
        var m = Manifest.Value;
        Assert.Equal(TableLayouts.All.Count, TableLayouts.All.Select(l => l.Id).Distinct().Count());
        foreach (var layout in TableLayouts.All)
        {
            Assert.All(layout.Pieces, p => Assert.True(m.TerrainOf(p.Ref) is { } t && TableGeometry.IsSolid(PieceKind.Terrain, t.Id), p.Ref));
            Assert.Empty(TableLayouts.Problems(layout, null, [], m));             // 2″ from the edges and between pieces, or touching
        }
        AssertTexts(TableLayouts.All.Select(l => $"online.layout.{l.Id}"));

        // Each agenda online and each of its variants (and the solo batteries): at least two tables, keeping its rules.
        static IEnumerable<(string Name, string Agenda, IReadOnlyList<AgendaElement> Elements)> Cases()
        {
            foreach (var agenda in OnlineRules.OnlineAgendas)
                if (AgendaSetups.Of(agenda) is not { Variants.Count: > 0 } setup) yield return (agenda, agenda, []);
                else foreach (var v in setup.Variants) yield return ($"{agenda}/{v.Id}", agenda, v.Elements);
            yield return ("solo", SoloRules.QuantarBatteries, [new AgendaElement("battery", 0, -6, Owner: 1)]);
        }
        foreach (var (name, agenda, elements) in Cases())
        {
            var offered = TableLayouts.Compatible(agenda, elements, m);
            Assert.True(offered.Count >= 2, $"{name}: {offered.Count}");
            Assert.All(offered, l => Assert.Empty(TableLayouts.Problems(l, agenda, elements, m)));
        }
        Assert.All(TableLayouts.Compatible(TableLayouts.Sabotage, [], m), l => Assert.Equal(3, l.Pieces.Count(p => p.Objective)));
    }
}
