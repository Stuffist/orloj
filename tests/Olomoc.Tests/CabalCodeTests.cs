using Olomoc.Models;
using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>A cabal as a share code (CabalCode): short, unique, checked; long for ids of the editor; read wherever a cabal is pasted.</summary>
public class CabalCodeTests
{
    private static CabalCode.Decoded Read(AppData d, string text) =>
        Assert.IsType<CabalCode.Decoded>(CabalCode.TryRead(text, d.Catalog)?.Cabal);

    private static string Short(AppData d, string faction) => CabalCode.Short(faction, d.Cogs(AppData.Assault), d.Cards(AppData.Assault), d.Catalog)!;

    // Faction and slots, to compare two readings.
    private static string Content(CabalCode.Decoded c) => $"{c.Faction}|{string.Join(",", c.Cogs)}|{string.Join(",", c.Equipment)}";

    [Fact]
    public async Task Every_card_and_faction_goes_through_the_short_code_and_back()
    {
        var d = await AppData.GetAsync();
        var cogs = d.Catalog.Catalog.Cogs.ToList();
        var cards = d.Catalog.Catalog.Equipment.ToList();
        foreach (var faction in CabalCode.Factions.Append(null))
            for (var i = 0; i < Math.Max(cogs.Count, cards.Count); i++)
            {
                // Each cog on the slot of its rank, with a card going round the catalog.
                var slots = new Cog?[3];
                var equipment = new Equipment?[3];
                var cog = cogs[i % cogs.Count];
                slots[cog.Rank - 1] = cog;
                equipment[cog.Rank - 1] = cards[i % cards.Count];
                var code = CabalCode.Short(faction, slots, equipment, d.Catalog);
                Assert.Equal(CabalCode.Length, code?.Length);
                var read = Read(d, code!);
                Assert.Equal(faction, read.Faction);
                Assert.Equal(slots.Select(c => c?.Id), read.Cogs);
                Assert.Equal(equipment.Select(e => e?.Id), read.Equipment);
            }
    }

    [Fact]
    public async Task Another_faction_or_card_another_code_shown_in_three_groups()
    {
        var d = await AppData.GetAsync();
        var maisel = Short(d, "MAISEL");
        Assert.NotEqual(maisel, Short(d, "DYKOVIAN"));
        Assert.NotEqual(maisel, CabalCode.Encode("MAISEL", d.Cogs(AppData.Assault), [null, .. d.Cards(AppData.Assault)[1..]], d.Catalog));
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", CabalCode.Display(maisel));
    }

    [Fact]
    public async Task A_mistyped_character_or_two_swapped_are_refused_never_another_cabal()
    {
        var d = await AppData.GetAsync();
        var code = Short(d, "MAISEL");
        const string alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        for (var i = 0; i < code.Length; i++)
        {
            foreach (var ch in alphabet.Where(ch => ch != code[i]))
                Assert.Equal("code", CabalCode.TryRead(code[..i] + ch + code[(i + 1)..], d.Catalog)?.Problem);
            if (i + 1 < code.Length && code[i] != code[i + 1])
                Assert.Equal("code", CabalCode.TryRead(code[..i] + code[i + 1] + code[i] + code[(i + 2)..], d.Catalog)?.Problem);
        }
    }

    [Fact]
    public async Task Read_as_typed_lowercase_dashes_spaces_O_and_I_and_from_a_link_with_its_name()
    {
        var d = await AppData.GetAsync();
        var code = Short(d, "MAISEL");
        var typed = string.Join(' ', CabalCode.Display(code).ToLowerInvariant().Replace('0', 'o').Replace('1', 'l').Split('-'));
        Assert.Equal(Content(Read(d, code)), Content(Read(d, typed)));

        var link = CabalCode.Link("https://orloj.top/", code, "Assaut de nuit");
        Assert.Equal($"https://orloj.top/builder/?l={code}&n=Assaut%20de%20nuit", link);
        var fromLink = Read(d, link);
        Assert.Equal(("MAISEL", "Assaut de nuit"), (fromLink.Faction, fromLink.Name));
        Assert.Equal(new string?[] { "1R01", "2R08", "3R06" }, fromLink.Cogs);
    }

    [Fact]
    public async Task Empty_slots_no_faction_and_the_long_code_for_the_editors_ids()
    {
        var d = await AppData.GetAsync();
        var read = Read(d, CabalCode.Encode(null, [null, d.Cog("2R08"), null], [null, null, null], d.Catalog));
        Assert.Null(read.Faction);
        Assert.Equal(new string?[] { null, "2R08", null }, read.Cogs);

        // A cog and a faction of the editor, with ids of their own: the long code, read back.
        var proto = new Cog { Id = "PROTO-01", Rank = 3 };
        var code = CabalCode.Encode("NOUVELLE", [d.Cog("3R06"), null, proto], [null, null, d.Equipment("E11")], d.Catalog);
        Assert.Equal("NOUVELLE.3R06..PROTO-01~E11", code);
        var back = Read(d, code);
        Assert.Equal(("NOUVELLE", "PROTO-01", "E11"), (back.Faction, back.Cogs[2], back.Equipment[2]));

        // Not a code: a text export goes on to be read as a text.
        Assert.Null(CabalCode.TryRead("Assaut\nPETRA KANTOR - HARMONIUM", d.Catalog));
        Assert.Null(CabalCode.TryRead("HYNEK NOVOTNY", d.Catalog)?.Cabal);
    }

    [Fact]
    public async Task Pasted_a_code_or_a_link_is_a_cabal_with_its_faction_and_name()
    {
        var d = await AppData.GetAsync();
        var import = new CabalImport(d.Catalog, d.L, new CabalExporter(d.L));
        var code = Short(d, "DYKOVIAN");

        var pasted = import.Parse(CabalCode.Display(code), faction: null);
        Assert.Empty(pasted.Issues);
        Assert.Equal(["DYKOVIAN"], pasted.Factions);                     // the code's, never guessed
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "DYKOVIAN", AppData.Assault), pasted.Cabal!));

        var linked = import.Parse(CabalCode.Link("https://orloj.top/", code, "Assaut"), faction: "MAISEL");
        Assert.Equal(("Assaut", "MAISEL"), (linked.Cabal!.Name, linked.Cabal.Faction?.Code));   // a tournament's faction first

        // Mistyped: reported; a name of 12 letters (it could look like a code): read as a text.
        var mistyped = code[..^1] + (code[^1] == 'Z' ? 'Y' : 'Z');
        Assert.Equal("code", Assert.Single(import.Parse(mistyped, null).Issues).Key);
        Assert.Equal("2R04", import.Parse("HYNEK NOVOTNY", null).Cabal!.Cogs.Single().Cog.Id);
        var unknown = import.Parse("MAISEL.3R06~E99..", null);
        Assert.Equal(("codeMissing", "E99"), (unknown.Issues.Single().Key, unknown.Issues.Single().Args[0]));
    }
}
