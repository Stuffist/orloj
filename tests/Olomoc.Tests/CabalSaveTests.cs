using System.Text.Json;
using Microsoft.JSInterop;
using Olomoc.Models;
using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Reading back JSON exports and cabals saved on the device.</summary>
public class CabalSaveTests
{
    private static async Task<(AppData D, CabalExport Cabal)> Export()
    {
        var d = await AppData.GetAsync();
        Cog?[] cogs = { d.Cog("3R05"), d.Cog("2R04"), d.Cog("1R01") };
        Equipment?[] equipment = { d.Equipment("E11" /* Harmonium */), null, d.Equipment("E13" /* Asservisseur mental */) };
        return (d, new CabalExporter(d.L).ToModel("Ma Cabale", "MAISEL", cogs, equipment));
    }

    [Fact]
    public async Task Export_read_back_identically()
    {
        var (d, cabal) = await Export();
        var resolved = d.Catalog.Resolve(cabal);
        var json = new CabalExporter(d.L).ToJson(cabal.Name, "MAISEL", resolved.Cogs, resolved.Equipment);

        var read = CabalExporter.FromJson(json);
        Assert.NotNull(read);
        Assert.True(CabalLibrary.SameCards(cabal, read));
        Assert.Equal(new[] { "E11", null, "E13" }, d.Catalog.Resolve(read).Equipment.Select(e => e?.Id));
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
        var storage = new FakeStorage();
        var library = new CabalLibrary(storage);
        await library.EnsureLoadedAsync();

        var t0 = new DateTimeOffset(2026, 10, 11, 10, 0, 0, TimeSpan.Zero);
        await library.SaveAsync(cabal, t0);
        await library.SaveAsync(cabal with { Name = "Autre" }, t0.AddMinutes(1));
        var changed = cabal with { Name = "  ma cabale ", Cogs = cabal.Cogs.Take(2).ToList() };
        await library.SaveAsync(changed, t0.AddMinutes(2));

        var reloaded = new CabalLibrary(storage);
        await reloaded.EnsureLoadedAsync();
        Assert.Equal(new[] { "  ma cabale ", "Autre" }, reloaded.Cabals.Select(c => c.Cabal.Name));
        Assert.True(CabalLibrary.SameCards(changed, reloaded.Cabals[0].Cabal));
    }

    [Fact]
    public async Task Export_all_read_back_and_imported_new_added_same_unchanged_other_replacing()
    {
        var (_, cabal) = await Export();
        var library = new CabalLibrary(new FakeStorage());
        await library.EnsureLoadedAsync();
        var t0 = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        await library.SaveAsync(cabal, t0);                                        // "Ma Cabale"
        await library.SaveAsync(cabal with { Name = "Autre" }, t0.AddMinutes(1));

        // The file: the library's cabals, read back as they are; a single export reads too.
        var json = CabalExporter.ManyToJson(library.Cabals.Select(c => c.Cabal));
        var read = CabalExporter.ManyFromJson(json)!;
        Assert.Equal(new[] { "Autre", "Ma Cabale" }, read.Select(c => c!.Name));
        Assert.True(CabalLibrary.SameCards(cabal, read[1]!));
        Assert.Single(CabalExporter.ManyFromJson(JsonSerializer.Serialize(cabal))!);
        Assert.Null(CabalExporter.ManyFromJson("[1, 2"));
        Assert.Null(CabalExporter.ManyFromJson("42"));
        Assert.Equal(new[] { false, true }, CabalExporter.ManyFromJson($"[{JsonSerializer.Serialize(cabal)}, {{\"format\":\"autre\"}}]")!.Select(c => c is null));

        var (fewer, one) = (cabal.Cogs.Take(2).ToList(), cabal.Cogs.Take(1).ToList());
        var plan = library.PlanImport([
            cabal with { Name = " ma cabale " },                // same cards: unchanged
            cabal with { Name = "Autre", Cogs = fewer },        // other cards: replacing
            cabal with { Name = "Nouvelle", Cogs = fewer },     // new
            cabal with { Name = "nouvelle" },                   // twice in the file: the first
            cabal with { Name = null },                         // its cards are saved: unchanged
            cabal with { Name = "  ", Cogs = one },             // no name: named
            cabal with { Name = null, Cogs = one },             // the same again: unchanged
        ], n => $"Importée {n}");
        Assert.Equal(new[] { "Nouvelle", "Importée 1" }, plan.Added.Select(c => c.Name));
        Assert.Equal(new[] { "Autre" }, plan.Replacing.Select(c => c.Name));
        Assert.Equal(3, plan.Unchanged);

        await library.ImportAsync([.. plan.Added, .. plan.Replacing], t0.AddMinutes(2));
        Assert.Equal(new[] { "Nouvelle", "Importée 1", "Autre", "Ma Cabale" }, library.Cabals.Select(c => c.Cabal.Name));
        Assert.Equal(2, library.Cabals[2].Cabal.Cogs.Count);
    }

    /// <summary>In-memory localStorage.</summary>
    private sealed class FakeStorage : IJSRuntime
    {
        public Dictionary<string, string> Items { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            var key = (string)args![0]!;
            object? result = null;
            switch (identifier)
            {
                case "localStorage.getItem": result = Items.GetValueOrDefault(key); break;
                case "localStorage.setItem": Items[key] = (string)args[1]!; break;
                case "localStorage.removeItem": Items.Remove(key); break;
                default: throw new NotSupportedException(identifier);
            }
            return ValueTask.FromResult((TValue)result!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }
}
