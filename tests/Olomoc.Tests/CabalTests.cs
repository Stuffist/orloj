using System.Text.Json;
using Olomoc.Accounts;
using Olomoc.Components;
using Olomoc.Models;
using Olomoc.Services;
using Olomoc.Tournaments;
using Xunit;

namespace Olomoc.Tests;

/// <summary>
/// A cabal shared and kept: share codes (CabalCode), card sheet address, text and JSON exports read
/// back, "My cabals" on the device (CabalLibrary) and their synchronization with the account.
/// </summary>
public class CabalTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    private static CabalCode.Decoded Read(AppData d, string text) =>
        Assert.IsType<CabalCode.Decoded>(CabalCode.TryRead(text, d.Catalog)?.Cabal);

    private static string Short(AppData d, string faction) => CabalCode.Short(faction, d.Cogs(AppData.Assault), d.Cards(AppData.Assault), d.Catalog)!;

    private static CabalImport Import(AppData d) => new(d.Catalog, d.L, new CabalExporter(d.L));

    // ---- Share codes ----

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
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", CabalCode.Display(Short(d, "MAISEL")));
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
    public async Task Read_as_typed_from_a_link_and_the_long_code_for_the_editors_ids()
    {
        var d = await AppData.GetAsync();
        var code = Short(d, "MAISEL");
        string Content(CabalCode.Decoded c) => $"{c.Faction}|{string.Join(",", c.Cogs)}|{string.Join(",", c.Equipment)}";
        var typed = string.Join(' ', CabalCode.Display(code).ToLowerInvariant().Replace('0', 'o').Replace('1', 'l').Split('-'));
        Assert.Equal(Content(Read(d, code)), Content(Read(d, typed)));

        var link = CabalCode.Link("https://orloj.top/", code, "Assaut de nuit");
        Assert.Equal($"https://orloj.top/builder/?l={code}&n=Assaut%20de%20nuit", link);
        var fromLink = Read(d, link);
        Assert.Equal(("MAISEL", "Assaut de nuit", "1R01"), (fromLink.Faction, fromLink.Name, fromLink.Cogs[0]));

        // A cog and a faction of the editor, with ids of their own: the long code, read back.
        var proto = new Cog { Id = "PROTO-01", Rank = 3 };
        var editor = CabalCode.Encode("NOUVELLE", [d.Cog("3R06"), null, proto], [null, null, d.Equipment("E11")], d.Catalog);
        Assert.Equal("NOUVELLE.3R06..PROTO-01~E11", editor);
        var back = Read(d, editor);
        Assert.Equal(("NOUVELLE", "PROTO-01", "E11"), (back.Faction, back.Cogs[2], back.Equipment[2]));

        // Not a code: a text export goes on to be read as a text.
        Assert.Null(CabalCode.TryRead("Assaut\nPETRA KANTOR - HARMONIUM", d.Catalog));
    }

    [Fact]
    public async Task Card_sheet_address_round_trip()
    {
        var d = await AppData.GetAsync();
        Cog?[] cogs = [d.Cog("3R05"), d.Cog("2R04"), d.Cog("1R01")];
        Equipment?[] equipment = [d.Equipment("E11"), null, d.Equipment("E13")];
        var value = CardSheet.Encode(cogs, equipment);
        Assert.Equal("3R05.E11,2R04,1R01.E13", value);
        var (readCogs, readEquipment) = CardSheet.Decode(value, d.Catalog);
        Assert.Equal(cogs.Select(c => c?.Id), readCogs.Select(c => c?.Id));
        Assert.Equal(equipment.Select(e => e?.Id), readEquipment.Select(e => e?.Id));
        Assert.Null(CardSheet.Decode("XXXX.E11,2R04.YYY", d.Catalog).Cogs[0]);        // unknown: tolerated
    }

    // ---- Exports pasted ----

    [Fact]
    public async Task Text_export_identical_to_the_reference_builder()
    {
        var d = await AppData.GetAsync();
        (string, string?)[] reference = [("3R05", "E11"), ("2R04", "E12"), ("1R01", "E13")];
        Assert.Equal(
            "Ma Cabale Test\r\nDOMINIK KRALOV - HARMONIUM\r\nHYNEK NOVOTNY - CHRONOGRAPHE\r\nPETRA KANTOR - ASSERVISSEUR MENTAL",
            new CabalExporter(d.L).ToText("Ma Cabale Test", d.Cogs(reference), d.Cards(reference)));
    }

    [Fact]
    public async Task Pasted_text_JSON_code_or_link_read_back()
    {
        var d = await AppData.GetAsync();
        var (x, import) = (new CabalExporter(d.L), Import(d));
        var assault = d.Cabal(null, "MAISEL", AppData.Assault);

        // The text export: its faction deduced (legal only in Maisel).
        var text = import.Parse(x.ToText("Assaut", d.Cogs(AppData.Assault), d.Cards(AppData.Assault)), faction: null);
        Assert.Empty(text.Issues);
        Assert.Equal(("Assaut", "MAISEL"), (text.Cabal!.Name, text.Cabal.Faction?.Code));
        Assert.True(CabalLibrary.SameCards(assault, text.Cabal));

        // Typed by hand: lowercase, no accents, long or attached dash, extra spaces, any order, CRLF.
        var typed = import.Parse("  Ma liste\r\nPetra Kantor –  harmonium\r\n\r\nle chasseur-carapace\r\nBOHDAN   GROSS - PHEROMONES ", faction: "MAISEL");
        Assert.Empty(typed.Issues);
        Assert.Equal("Ma liste", typed.Cabal!.Name);
        Assert.True(CabalLibrary.SameCards(assault, typed.Cabal));

        // JSON: its faction first.
        var json = import.Parse("\n  " + x.ToJson("Assaut", "MAISEL", d.Cogs(AppData.Assault), d.Cards(AppData.Assault)), faction: "RUBIN");
        Assert.Equal("MAISEL", json.Cabal!.Faction?.Code);
        Assert.True(CabalLibrary.SameCards(assault, json.Cabal));

        // A code: the code's faction, never guessed; a link: its name, a tournament's faction first.
        var code = Short(d, "DYKOVIAN");
        var pasted = import.Parse(CabalCode.Display(code), faction: null);
        Assert.Equal(["DYKOVIAN"], pasted.Factions);
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "DYKOVIAN", AppData.Assault), pasted.Cabal!));
        var linked = import.Parse(CabalCode.Link("https://orloj.top/", code, "Assaut"), faction: "MAISEL");
        Assert.Equal(("Assaut", "MAISEL"), (linked.Cabal!.Name, linked.Cabal.Faction?.Code));
    }

    [Fact]
    public async Task Pasted_problems_reported()
    {
        var d = await AppData.GetAsync();
        var import = Import(d);
        Assert.Equal([("unknownLine", "3"), ("sameRank", "4")],
            import.Parse("Ma liste\nDOMINIK KRALOV - HARMONIUM\nGANDALF - BATON\nBOHDAN GROSS", "MAISEL").Issues.Select(i => (i.Key, i.Args[0])));
        Assert.Equal("json", Assert.Single(import.Parse("{ cassé", null).Issues).Key);
        var code = Short(d, "MAISEL");
        Assert.Equal("code", Assert.Single(import.Parse(code[..^1] + (code[^1] == 'Z' ? 'Y' : 'Z'), null).Issues).Key);
        var unknown = Assert.Single(import.Parse("MAISEL.3R06~E99..", null).Issues);
        Assert.Equal(("codeMissing", "E99"), (unknown.Key, unknown.Args[0]));
        // A name of 12 letters (it could look like a code): read as a text.
        Assert.Equal("2R04", import.Parse("HYNEK NOVOTNY", null).Cabal!.Cogs.Single().Cog.Id);

        foreach (var file in new[] { "pas du JSON", "{\"format\":\"autre\",\"version\":1,\"language\":\"fr\",\"cogs\":[]}", "{\"format\":\"olomoc-cabal\",\"version\":2,\"language\":\"fr\",\"cogs\":[]}" })
            Assert.Null(CabalExporter.FromJson(file));
    }

    // ---- My cabals ----

    // Rank 3 and 1 equipped, rank 2 not.
    private static CabalExport Saved(AppData d) => d.Cabal("Ma Cabale", "MAISEL", ("3R05", "E11"), ("2R04", null), ("1R01", "E13"));

    private static async Task<CabalLibrary> Library(FakeStorage device, ICabalCloud? cloud = null)
    {
        var library = cloud is null ? new CabalLibrary(device) : new CabalLibrary(device, cloud);
        await library.EnsureLoadedAsync();
        return library;
    }

    [Fact]
    public async Task Cards_not_found_set_aside_under_their_recorded_name()
    {
        var d = await AppData.GetAsync();
        var cabal = Saved(d);
        var slots = cabal.Cogs.ToList();
        slots[0] = slots[0] with { Cog = new IdName("XXX", "Rouage disparu"), Equipment = new IdName("E11", "Harmonium") };
        slots[2] = slots[2] with { Equipment = new IdName("E999", "Carte disparue") };
        var resolved = d.Catalog.Resolve(cabal with { Faction = new CodeName("NOPE", "Faction disparue"), Cogs = slots });

        Assert.Null(resolved.Faction);
        Assert.Null(resolved.Equipment[0]);                     // card of the missing cog set aside with it
        Assert.Equal("1R01", resolved.Cogs[2]?.Id);
        Assert.Equal(["Faction disparue", "Rouage disparu", "Harmonium", "Carte disparue"], resolved.Missing);
    }

    [Fact]
    public async Task Saved_by_name_kept_on_the_device_exported_and_imported()
    {
        var cabal = Saved(await AppData.GetAsync());
        var device = new FakeStorage();
        var library = await Library(device);
        await library.SaveAsync(cabal, T0);
        await library.SaveAsync(cabal with { Name = "Autre" }, T0.AddMinutes(1));
        await library.SaveAsync(cabal with { Name = "  ma cabale " }, T0.AddMinutes(2));         // the same name: replaced
        Assert.Equal(["  ma cabale ", "Autre"], (await Library(device)).Cabals.Select(c => c.Cabal.Name));

        // The file of all: read back as it is; a single export reads too, a wrong element is left out.
        var read = CabalExporter.ManyFromJson(CabalExporter.ManyToJson(library.Cabals.Select(c => c.Cabal)))!;
        Assert.Equal(["  ma cabale ", "Autre"], read.Select(c => c!.Name));
        Assert.True(CabalLibrary.SameCards(cabal, read[0]!));
        var one = JsonSerializer.Serialize(cabal);
        Assert.Equal([false, true], CabalExporter.ManyFromJson($"[{one}, {{\"format\":\"autre\"}}]")!.Select(c => c is null));
        Assert.Null(CabalExporter.ManyFromJson("[1, 2"));

        // Imported: new ones added, the same cards unchanged, other cards replacing.
        var (two, single) = (cabal.Cogs.Take(2).ToList(), cabal.Cogs.Take(1).ToList());
        var plan = library.PlanImport([
            cabal with { Name = "MA CABALE" },                  // same cards: unchanged
            cabal with { Name = "Autre", Cogs = two },          // other cards: replacing
            cabal with { Name = "Nouvelle", Cogs = two },       // new
            cabal with { Name = "nouvelle" },                   // twice in the file: the first
            cabal with { Name = "  ", Cogs = single },          // no name: named
        ], n => $"Importée {n}");
        Assert.Equal(["Nouvelle", "Importée 1"], plan.Added.Select(c => c.Name));
        Assert.Equal(["Autre"], plan.Replacing.Select(c => c.Name));
        Assert.Equal(1, plan.Unchanged);
        await library.ImportAsync([.. plan.Added, .. plan.Replacing], T0.AddMinutes(3));
        Assert.Equal(["Nouvelle", "Importée 1", "Autre", "  ma cabale "], library.Cabals.Select(c => c.Cabal.Name));
    }

    // ---- Synchronized with the account ----

    /// <summary>A cabal of one cog (enough for the synchronization: the name and the cards).</summary>
    internal static CabalExport SyncCabal(string name, string cog = "3R06") =>
        new(CabalExport.FormatId, CabalExport.CurrentVersion, "fr", name, new CodeName("MAISEL", "Ligue de Maisel"),
            [new CabalSlot(3, new IdName(cog, "Rouage"), null)]);

    private static string[] Names(CabalLibrary l) => l.Cabals.Select(c => c.Cabal.Name!).ToArray();

    [Fact]
    public async Task Device_cabals_go_to_the_account_at_sign_in_and_wait_for_the_network()
    {
        var cloud = new FakeCloud();
        var storage = new FakeStorage();
        var library = await Library(storage, cloud);
        await library.SaveAsync(SyncCabal("Une"), T0);
        await library.SaveAsync(SyncCabal("Deux"), T0.AddMinutes(1));

        await cloud.SignInAsync("Bohdan");                   // sign-in: synchronization right away
        Assert.Equal(["Deux", "Une"], cloud.Names("Bohdan"));
        Assert.Equal(["Deux", "Une"], Names(await Library(new FakeStorage(), cloud)));     // a second device receives them

        // Offline: the changes wait, then are sent once the network is back.
        cloud.Online = false;
        await library.SaveAsync(SyncCabal("Hors ligne"), T0.AddHours(1));
        await library.DeleteAsync(library.Find("Une")!);
        Assert.Equal(2, library.PendingCount);
        Assert.Equal(["Deux", "Une"], cloud.Names("Bohdan"));
        cloud.Online = true;
        Assert.Equal(0, (await Library(storage, cloud)).PendingCount);
        Assert.Equal(["Hors ligne", "Deux"], cloud.Names("Bohdan"));
    }

    [Fact]
    public async Task Another_account_on_the_same_device_gets_only_the_cabals_made_without_an_account()
    {
        var cloud = new FakeCloud { User = "Bohdan" };
        var library = await Library(new FakeStorage(), cloud);
        await library.SaveAsync(SyncCabal("De Bohdan"), T0);
        await cloud.SignInAsync(null);
        await library.SaveAsync(SyncCabal("Sans compte"), T0.AddHours(1));

        await cloud.SignInAsync("Vera");
        Assert.Equal(["Sans compte"], cloud.Names("Vera"));
        Assert.Equal(["Sans compte"], Names(library));
        Assert.Equal(["De Bohdan"], cloud.Names("Bohdan"));
    }

    /// <summary>In-memory account: same rule as the server (most recent wins).</summary>
    private sealed class FakeCloud : ICabalCloud
    {
        private readonly Dictionary<string, Dictionary<string, (DateTimeOffset At, CabalExport? Cabal)>> _accounts = new();

        public string? User { get; set; }
        public bool Online { get; set; } = true;

        public event Action? Changed;

        public async Task SignInAsync(string? user)
        {
            User = user;
            Changed?.Invoke();
            await Task.Delay(50);                    // synchronization started by the event
        }

        public Task<string?> CurrentUserAsync() => Task.FromResult(User);

        public string[] Names(string user) => _accounts.GetValueOrDefault(user)?.Values
            .Where(v => v.Cabal is not null).OrderByDescending(v => v.At).Select(v => v.Cabal!.Name!).ToArray() ?? [];

        public Task<ApiResult<CabalSyncResult>> SyncCabalsAsync(IReadOnlyList<CabalChange> changes)
        {
            if (!Online) return Task.FromResult(new ApiResult<CabalSyncResult>(null, [Problem.Of("network")]));
            if (!_accounts.TryGetValue(User!, out var account)) _accounts[User!] = account = new();
            var applied = 0;
            foreach (var change in changes)
            {
                var key = CabalSyncRules.Key(change.Name);
                if (!CabalSyncRules.IsNewer(change.At, account.TryGetValue(key, out var known) ? known.At : (DateTimeOffset?)null)) continue;
                account[key] = (change.At, change.Cabal);
                applied++;
            }
            var cabals = account.Values.Where(v => v.Cabal is not null).OrderByDescending(v => v.At)
                .Select(v => new SavedCabal(v.At, v.Cabal!, Public: true)).ToList();
            return Task.FromResult(new ApiResult<CabalSyncResult>(new(cabals, applied, []), []));
        }

        public Task<ApiResult<bool>> SetCabalVisibilityAsync(string name, bool isPublic) =>
            Task.FromResult(new ApiResult<bool>(true, []));
    }
}
