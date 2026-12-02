using System.Text.Json;
using Olomoc.Models;
using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>JSON exports read back, and cabals saved on the device ("My cabals": save, import of a file).</summary>
public class CabalSaveTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 11, 10, 0, 0, TimeSpan.Zero);

    // Rank 3 and 1 equipped, rank 2 not.
    private static async Task<(AppData D, CabalExport Cabal)> Export()
    {
        var d = await AppData.GetAsync();
        return (d, d.Cabal("Ma Cabale", "MAISEL", ("3R05", "E11" /* Harmonium */), ("2R04", null), ("1R01", "E13" /* Asservisseur mental */)));
    }

    private static async Task<CabalLibrary> Library(FakeStorage? device = null)
    {
        var library = new CabalLibrary(device ?? new FakeStorage());
        await library.EnsureLoadedAsync();
        return library;
    }

    [Theory]
    [InlineData("pas du JSON")]
    [InlineData("{\"format\":\"autre\",\"version\":1,\"language\":\"fr\",\"cogs\":[]}")]
    [InlineData("{\"format\":\"olomoc-cabal\",\"version\":2,\"language\":\"fr\",\"cogs\":[]}")]
    public void File_that_is_not_an_export_refused(string? json) => Assert.Null(CabalExporter.FromJson(json));

    [Fact]
    public async Task Cards_not_found_set_aside_under_their_recorded_name()
    {
        var (d, cabal) = await Export();
        var slots = cabal.Cogs.ToList();
        slots[0] = slots[0] with { Cog = new IdName("XXX", "Rouage disparu"), Equipment = new IdName("E11", "Harmonium") };
        slots[2] = slots[2] with { Equipment = new IdName("E999", "Carte disparue") };
        var resolved = d.Catalog.Resolve(cabal with { Faction = new CodeName("NOPE", "Faction disparue"), Cogs = slots });

        Assert.Null(resolved.Faction);
        Assert.Null(resolved.Equipment[0]);                     // card of the missing cog set aside with it
        Assert.Equal("1R01", resolved.Cogs[2]?.Id);
        Assert.Equal(new[] { "Faction disparue", "Rouage disparu", "Harmonium", "Carte disparue" }, resolved.Missing);
    }

    [Fact]
    public async Task Save_replaces_the_same_name_and_survives_a_reload()
    {
        var (_, cabal) = await Export();
        var device = new FakeStorage();
        var library = await Library(device);
        await library.SaveAsync(cabal, T0);
        await library.SaveAsync(cabal with { Name = "Autre" }, T0.AddMinutes(1));
        var changed = cabal with { Name = "  ma cabale ", Cogs = cabal.Cogs.Take(2).ToList() };
        await library.SaveAsync(changed, T0.AddMinutes(2));

        var reloaded = await Library(device);
        Assert.Equal(new[] { "  ma cabale ", "Autre" }, reloaded.Cabals.Select(c => c.Cabal.Name));
        Assert.True(CabalLibrary.SameCards(changed, reloaded.Cabals[0].Cabal));
    }

    [Fact]
    public async Task Export_all_read_back_then_imported_new_added_same_unchanged_other_replacing()
    {
        var (_, cabal) = await Export();
        var library = await Library();
        await library.SaveAsync(cabal, T0);                                        // "Ma Cabale"
        await library.SaveAsync(cabal with { Name = "Autre" }, T0.AddMinutes(1));

        // The file: the library's cabals, read back as they are; a single export reads too, a wrong
        // element is left out (null), anything else is not a file of cabals.
        var read = CabalExporter.ManyFromJson(CabalExporter.ManyToJson(library.Cabals.Select(c => c.Cabal)))!;
        Assert.Equal(new[] { "Autre", "Ma Cabale" }, read.Select(c => c!.Name));
        Assert.True(CabalLibrary.SameCards(cabal, read[1]!));
        var one = JsonSerializer.Serialize(cabal);
        Assert.Single(CabalExporter.ManyFromJson(one)!);
        Assert.Equal(new[] { false, true }, CabalExporter.ManyFromJson($"[{one}, {{\"format\":\"autre\"}}]")!.Select(c => c is null));
        Assert.Null(CabalExporter.ManyFromJson("[1, 2"));
        Assert.Null(CabalExporter.ManyFromJson("42"));

        var (two, single) = (cabal.Cogs.Take(2).ToList(), cabal.Cogs.Take(1).ToList());
        var plan = library.PlanImport([
            cabal with { Name = " ma cabale " },                // same cards: unchanged
            cabal with { Name = "Autre", Cogs = two },          // other cards: replacing
            cabal with { Name = "Nouvelle", Cogs = two },       // new
            cabal with { Name = "nouvelle" },                   // twice in the file: the first
            cabal with { Name = null },                         // its cards are saved: unchanged
            cabal with { Name = "  ", Cogs = single },          // no name: named
            cabal with { Name = null, Cogs = single },          // the same again: unchanged
        ], n => $"Importée {n}");
        Assert.Equal(new[] { "Nouvelle", "Importée 1" }, plan.Added.Select(c => c.Name));
        Assert.Equal(new[] { "Autre" }, plan.Replacing.Select(c => c.Name));
        Assert.Equal(3, plan.Unchanged);

        await library.ImportAsync([.. plan.Added, .. plan.Replacing], T0.AddMinutes(2));
        Assert.Equal(new[] { "Nouvelle", "Importée 1", "Autre", "Ma Cabale" }, library.Cabals.Select(c => c.Cabal.Name));
        Assert.Equal(2, library.Cabals[2].Cabal.Cogs.Count);
    }
}
