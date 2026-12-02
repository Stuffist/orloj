using System.Text;
using System.Text.RegularExpressions;
using Olomoc.Models;

namespace Olomoc.Services;

/// <summary>
/// A cabal as a code, to share it without a server: the same composition (faction, then the cogs of
/// rank 1, 2, 3 and their equipment/boon) always gives the same code; the cabal's name travels apart
/// (the link's n=). Two forms, both read wherever a cabal is pasted (<see cref="CabalImport"/>):
/// <list type="bullet">
/// <item>short, 12 characters to type or dictate ("K7Q2-XD94-HR3M"): Crockford's base 32 (no I, L, O,
/// U; read without case, dashes or spaces, O as 0, I and L as 1), 11 characters of data and a check
/// character. Data, version 1 (55 bits): version (3), faction (4: its place in <see cref="Factions"/>,
/// 0 none), then for each rank the cog's number (7: 1R32 → 32, 0 empty), its card's kind (2: 0 none,
/// 1 equipment E, 2 boon D, 3 reserved) and number (7). Beyond 127 or 15 factions: a version 2,
/// wider, the version 1 codes still read;</item>
/// <item>long, the ids as they are ("MAISEL.3R05~E11.2R04.1R01~E38"; no faction: ".3R05…"; a cog
/// and its card joined by "~", never in an id): only for a cabal the short form cannot write (a card
/// or a faction made in the editor with an id of its own).</item>
/// </list>
/// </summary>
public static partial class CabalCode
{
    /// <summary>The factions of the short code, by their place (from 1): only ever appended to.</summary>
    public static readonly IReadOnlyList<string> Factions = ["OTHERS", "BLOCKHAUS", "DYKOVIAN", "MAISEL", "URKARAS", "LIBUS", "RUBIN"];

    public const int Version = 1;
    public const int Length = 12;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int DataChars = Length - 1, NumberBits = 7, MaxNumber = (1 << NumberBits) - 1;

    /// <summary>A code read: the faction and, per rank (1 to 3), the cog's and its card's ids (null: none); the name if it came with a link.</summary>
    public sealed record Decoded(string? Faction, string?[] Cogs, string?[] Equipment, string? Name);

    /// <summary>A text read as a code: the cabal, or a problem ("code": unreadable or mistyped; "codeVersion": made by a newer version).</summary>
    public sealed record Read(Decoded? Cabal, string? Problem);

    // ---- Writing ----

    /// <summary>The cabal's code: short when it can be, long otherwise. Slots: rank 1, 2, 3.</summary>
    public static string Encode(string? faction, IReadOnlyList<Cog?> cogs, IReadOnlyList<Equipment?> equipment, CatalogService catalog) =>
        Short(faction, cogs, equipment, catalog) ?? Long(faction, cogs, equipment);

    /// <summary>The short code (12 characters, no dashes); null if a card or the faction cannot be written in it.</summary>
    public static string? Short(string? faction, IReadOnlyList<Cog?> cogs, IReadOnlyList<Equipment?> equipment, CatalogService catalog)
    {
        var factionIndex = faction is null ? 0 : Factions.ToList().IndexOf(faction) + 1;
        if (factionIndex == 0 && faction is not null) return null;
        var (cogNumbers, cardNumbers) = Numbers(catalog);
        ulong bits = 0;
        void Put(int value, int width) => bits = bits << width | (uint)value;
        Put(Version, 3);
        Put(factionIndex, 4);
        for (var i = 0; i < 3; i++)
        {
            var cog = i < cogs.Count ? cogs[i] : null;
            var card = i < equipment.Count ? equipment[i] : null;
            if (cog is null) { Put(0, NumberBits + 2 + NumberBits); continue; }
            if (CogNumber(cog.Id) is not { } n || !cogNumbers.TryGetValue(n, out var c) || c != cog.Id) return null;
            Put(n, NumberBits);
            if (card is null) { Put(0, 2 + NumberBits); continue; }
            if (CardNumber(card.Id) is not { } k || !cardNumbers.TryGetValue(k, out var e) || e != card.Id) return null;
            Put(k.Kind, 2);
            Put(k.Number, NumberBits);
        }
        var digits = new int[DataChars];
        for (var i = DataChars - 1; i >= 0; i--, bits >>= 5) digits[i] = (int)(bits & 31);
        return new string([.. digits.Select(d => Alphabet[d]), Alphabet[Check(digits)]]);
    }

    /// <summary>The long code: the ids as they are.</summary>
    public static string Long(string? faction, IReadOnlyList<Cog?> cogs, IReadOnlyList<Equipment?> equipment) =>
        string.Join('.', new[] { faction ?? "" }.Concat(Enumerable.Range(0, 3).Select(i =>
            (i < cogs.Count ? cogs[i] : null) is { } cog
                ? cog.Id + (i < equipment.Count && equipment[i] is { } e ? "~" + e.Id : "")
                : "")));

    /// <summary>A short code shown in groups of 4 ("K7Q2-XD94-HR3M"); a long one as it is.</summary>
    public static string Display(string code) =>
        code.Length == Length && !code.Contains('.') ? $"{code[..4]}-{code[4..8]}-{code[8..]}" : code;

    /// <summary>The link that opens the cabal in the builder (base: the site's address, ending with "/"), its name with it.</summary>
    public static string Link(string baseUri, string code, string? name) =>
        $"{baseUri}builder/?l={Uri.EscapeDataString(code)}"
        + (string.IsNullOrWhiteSpace(name) ? "" : $"&n={Uri.EscapeDataString(name.Trim())}");

    // ---- Reading ----

    /// <summary>
    /// A pasted text read as a code (short, long, or a link holding one, with its name); null if it is
    /// none (then it is read as a text or JSON export).
    /// </summary>
    public static Read? TryRead(string? text, CatalogService catalog)
    {
        var value = (text ?? "").Trim();
        string? name = null;
        if (LinkCode().Match(value) is { Success: true } link)
        {
            value = Uri.UnescapeDataString(link.Groups[1].Value);
            if (LinkName().Match(text!) is { Success: true } n && Uri.UnescapeDataString(n.Groups[1].Value.Replace('+', ' ')).Trim() is { Length: > 0 } given)
                name = given;
        }
        if (LongCode().IsMatch(value)) return new(ReadLong(value) with { Name = name }, null);
        var compact = new StringBuilder();
        foreach (var ch in value.ToUpperInvariant())
        {
            if (ch is '-' or ' ') continue;
            compact.Append(ch switch { 'O' => '0', 'I' or 'L' => '1', _ => ch });
        }
        if (compact.Length != Length || compact.ToString().Any(ch => !Alphabet.Contains(ch))) return null;
        var digits = compact.ToString().Select(ch => Alphabet.IndexOf(ch)).ToArray();
        if (Check(digits[..DataChars]) != digits[DataChars]) return new(null, "code");
        ulong bits = 0;
        foreach (var d in digits[..DataChars]) bits = bits << 5 | (uint)d;
        var position = DataChars * 5;
        int Take(int width) { position -= width; return (int)(bits >> position & ((1UL << width) - 1)); }
        if (Take(3) != Version) return new(null, "codeVersion");
        var factionIndex = Take(4);
        if (factionIndex > Factions.Count) return new(null, "codeVersion");       // a faction added since: a newer version
        var (cogNumbers, cardNumbers) = Numbers(catalog);
        var cogs = new string?[3];
        var equipment = new string?[3];
        for (var i = 0; i < 3; i++)
        {
            var (cog, kind, number) = (Take(NumberBits), Take(2), Take(NumberBits));
            if (cog == 0) continue;
            // Not in this catalog: kept under its number, shown as missing.
            cogs[i] = cogNumbers.TryGetValue(cog, out var c) ? c : $"R{cog:00}";
            if (kind is 1 or 2) equipment[i] = cardNumbers.TryGetValue((kind, number), out var e) ? e : $"{(kind == 1 ? 'E' : 'D')}{number:00}";
        }
        return new(new Decoded(factionIndex == 0 ? null : Factions[factionIndex - 1], cogs, equipment, name), null);
    }

    // "MAISEL.3R05~E11.2R04.1R01~E38".
    private static Decoded ReadLong(string code)
    {
        var parts = code.Split('.');
        var cogs = new string?[3];
        var equipment = new string?[3];
        for (var i = 0; i < 3; i++)
        {
            var slot = parts[i + 1].Split('~', 2);
            if (slot[0].Length == 0) continue;
            cogs[i] = slot[0];
            equipment[i] = slot.Length > 1 && slot[1].Length > 0 ? slot[1] : null;
        }
        return new(parts[0].Length == 0 ? null : parts[0], cogs, equipment, null);
    }

    /// <summary>The cabal of a code: its slots (missing cards under their id, the catalog reporting them).</summary>
    public static CabalExport ToCabal(Decoded code, CatalogService catalog, LocalizationService l) => new(
        CabalExport.FormatId, CabalExport.CurrentVersion, l.Current, code.Name,
        code.Faction is { } f ? new CodeName(f, catalog.AllFactions.Any(x => x.Code == f) ? l.FactionName(f).Text : f) : null,
        Enumerable.Range(0, 3).Where(i => code.Cogs[i] is not null).Select(i =>
        {
            var cog = catalog.CogById(code.Cogs[i]!);
            var card = code.Equipment[i] is { } id ? catalog.EquipmentById(id) : null;
            return new CabalSlot(cog?.Rank ?? i + 1,
                new IdName(code.Cogs[i]!, cog is null ? code.Cogs[i]! : l.CogName(cog).Text),
                code.Equipment[i] is { } e ? new IdName(e, card is null ? e : l.EquipmentName(card).Text) : null);
        }).ToList());

    // ---- Numbers of the cards ----

    // "1R32" → 32; "E46" → (1, 46), "D08" → (2, 8); null for another id (made in the editor).
    private static int? CogNumber(string id) =>
        CogId().Match(id) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) && n is >= 1 and <= MaxNumber ? n : null;

    private static (int Kind, int Number)? CardNumber(string id) =>
        CardId().Match(id) is { Success: true } m && int.TryParse(m.Groups[2].Value, out var n) && n <= MaxNumber
            ? (m.Groups[1].Value == "E" ? 1 : 2, n) : null;

    // The catalog's cards by number; a number two cards share is left out (they get the long code).
    private static (Dictionary<int, string> Cogs, Dictionary<(int, int), string> Cards) Numbers(CatalogService catalog)
    {
        static Dictionary<TKey, string> Unique<TKey>(IEnumerable<(TKey? Key, string Id)> items) where TKey : struct =>
            items.Where(x => x.Key is not null).GroupBy(x => x.Key!.Value).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Id);
        return (Unique(catalog.Catalog.Cogs.Select(c => (CogNumber(c.Id), c.Id))),
            Unique(catalog.Catalog.Equipment.Select(e => (CardNumber(e.Id), e.Id))));
    }

    // ---- Check character ----

    // Sum of the characters weighted by distinct powers of a generator of GF(32) (x⁵ + x² + 1): a
    // character mistyped, or two neighbours swapped, always changes it.
    private static int Check(IReadOnlyList<int> digits)
    {
        int sum = 0, weight = 2;
        foreach (var d in digits)
        {
            sum ^= Multiply(d, weight);
            weight = Multiply(weight, 2);
        }
        return sum;
    }

    private static int Multiply(int a, int b)
    {
        var product = 0;
        for (; b > 0; b >>= 1, a = (a << 1 & 32) != 0 ? (a << 1) ^ 0b100101 : a << 1)
            if ((b & 1) != 0) product ^= a;
        return product;
    }

    [GeneratedRegex(@"^\d+R(\d+)$")]
    private static partial Regex CogId();

    [GeneratedRegex(@"^([ED])(\d+)$")]
    private static partial Regex CardId();

    // The long code: faction, then 3 slots of ids ([A-Za-z0-9_-], the editor's), a cog and its card joined by "~".
    [GeneratedRegex(@"^[A-Z0-9_]*(\.([A-Za-z0-9_-]+(~[A-Za-z0-9_-]+)?)?){3}$")]
    private static partial Regex LongCode();

    [GeneratedRegex(@"[?&]l=([^&#\s]+)")]
    private static partial Regex LinkCode();

    [GeneratedRegex(@"[?&]n=([^&#\s]*)")]
    private static partial Regex LinkName();
}
