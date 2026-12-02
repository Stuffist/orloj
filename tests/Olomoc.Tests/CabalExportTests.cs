using System.Text.Json;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Text export (format of the bwaaaanegamesdb.fr builder) and JSON.</summary>
public class CabalExportTests
{
    // Composition taken from the reference builder (2026-10-10) and its text export, identical.
    private static readonly (string, string?)[] Reference = [("3R05", "E11" /* Harmonium */), ("2R04", "E12" /* Chronographe */), ("1R01", "E13" /* Asservisseur mental */)];

    [Fact]
    public async Task Text_identical_to_the_reference_builder()
    {
        var d = await AppData.GetAsync();
        Assert.Equal(
            "Ma Cabale Test\r\nDOMINIK KRALOV - HARMONIUM\r\nHYNEK NOVOTNY - CHRONOGRAPHE\r\nPETRA KANTOR - ASSERVISSEUR MENTAL",
            new Olomoc.Services.CabalExporter(d.L).ToText("Ma Cabale Test", d.Cogs(Reference), d.Cards(Reference)));
    }

    [Fact]
    public async Task Json_ids_names_faction_and_ranks()
    {
        var d = await AppData.GetAsync();
        using var doc = JsonDocument.Parse(new Olomoc.Services.CabalExporter(d.L).ToJson("Ma Cabale Test", "MAISEL", d.Cogs(Reference), d.Cards(Reference)));
        var root = doc.RootElement;

        Assert.Equal("olomoc-cabal", root.GetProperty("format").GetString());
        Assert.Equal("MAISEL", root.GetProperty("faction").GetProperty("code").GetString());
        var slots = root.GetProperty("cogs").EnumerateArray().ToList();
        Assert.Equal(new[] { 1, 2, 3 }, slots.Select(s => s.GetProperty("rank").GetInt32()));
        Assert.Equal(new[] { "3R05", "2R04", "1R01" }, slots.Select(s => s.GetProperty("cog").GetProperty("id").GetString()));
        Assert.Equal("E11", slots[0].GetProperty("equipment").GetProperty("id").GetString());
    }
}
