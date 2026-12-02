using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Pasted cabal: text in the export format (reference builder, any language of the site) or JSON.</summary>
public class CabalImportTests
{
    private static async Task<(AppData D, CabalExporter X, CabalImport I)> Services()
    {
        var d = await AppData.CreateAsync();
        var x = new CabalExporter(d.L);
        return (d, x, new CabalImport(d.Catalog, d.L, x));
    }

    [Fact]
    public async Task Text_export_read_back_identically()
    {
        var (d, x, import) = await Services();
        var result = import.Parse(x.ToText("Assaut", d.Cogs(AppData.Assault), d.Cards(AppData.Assault)), faction: null);
        Assert.Empty(result.Issues);
        Assert.Equal("Assaut", result.Cabal!.Name);
        Assert.Equal("MAISEL", result.Cabal.Faction?.Code);          // deduced: legal only in Maisel
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "MAISEL", AppData.Assault), result.Cabal));
    }

    [Fact]
    public async Task Tolerant_hand_typing()
    {
        var (d, _, import) = await Services();
        // Lowercase, no accents, long or attached dash, extra spaces, any order, CRLF.
        var text = "  Ma liste\r\nPetra Kantor –  harmonium\r\n\r\nle chasseur-carapace\r\nBOHDAN   GROSS - PHEROMONES ";
        var result = import.Parse(text, faction: "MAISEL");

        Assert.Equal("Ma liste", result.Cabal!.Name);                    // first line not recognized: the name
        Assert.Empty(result.Issues);
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "MAISEL", AppData.Assault), result.Cabal));
    }

    [Fact]
    public async Task Unknown_lines_and_duplicate_rank_reported()
    {
        var (_, _, import) = await Services();
        var result = import.Parse("Ma liste\nDOMINIK KRALOV - HARMONIUM\nGANDALF - BATON\nBOHDAN GROSS", "MAISEL");
        Assert.Equal(new[] { ("unknownLine", "3"), ("sameRank", "4") }, result.Issues.Select(i => (i.Key, i.Args[0])));
    }

    [Fact]
    public async Task JSON_accepted_its_faction_first()
    {
        var (d, x, import) = await Services();
        var json = x.ToJson("Assaut", "MAISEL", d.Cogs(AppData.Assault), d.Cards(AppData.Assault));
        var result = import.Parse("\n  " + json, faction: "RUBIN");
        Assert.Empty(result.Issues);
        Assert.Equal("MAISEL", result.Cabal!.Faction?.Code);
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "MAISEL", AppData.Assault), result.Cabal));
        Assert.Equal("json", Assert.Single(import.Parse("{ cassé", null).Issues).Key);
    }

    [Fact]
    public async Task A_list_exported_in_another_language_read_once_its_names_are_loaded()
    {
        var (d, _, import) = await Services();                    // French
        var english = await AppData.CreateAsync();
        await english.L.SetLanguageAsync("en");
        var text = new CabalExporter(english.L).ToText("Assault", english.Cogs(AppData.Assault), english.Cards(AppData.Assault));
        Assert.Contains("THE HUNTER - ", text);

        // The French and reference names only, until the other languages are loaded (on an unknown line).
        if (!d.L.AllCardsLoaded)
            Assert.Contains(import.Parse(text, null).Issues, i => i.Key == "unknownLine");
        await d.L.EnsureAllCardsAsync();
        var result = import.Parse(text, faction: null);
        Assert.Empty(result.Issues);
        Assert.Equal("Assault", result.Cabal!.Name);
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "MAISEL", AppData.Assault), result.Cabal));
        Assert.Equal("Le Chasseur", result.Cabal.Cogs.Single(s => s.Cog.Id == "2R08").Cog.Name);   // shown in the current language
    }
}
