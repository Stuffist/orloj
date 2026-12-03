using System.Globalization;
using System.Text;
using Olomoc.Models;

namespace Olomoc.Services;

/// <summary>Problem reading a pasted cabal: key (ui.json, "import." prefix) and arguments.</summary>
public sealed record ImportIssue(string Key, params string[] Args);

/// <summary>
/// Cabal read (or null), what could not be read, and the possible factions for a text without a
/// faction (those where the cabal is closest to legal): to be chosen if there are several.
/// </summary>
public sealed record ImportResult(CabalExport? Cabal, IReadOnlyList<ImportIssue> Issues, IReadOnlyList<string> Factions)
{
    public ImportResult(CabalExport? cabal, IReadOnlyList<ImportIssue> issues) : this(cabal, issues, Array.Empty<string>()) { }
}

/// <summary>
/// Cabal pasted or typed by hand: share code or link (<see cref="CabalCode"/>), JSON export
/// (<see cref="CabalExporter.FromJson"/>), or text in
/// the export format (builder bwaaaanegamesdb.fr): optional cabal name on the first line, then one
/// line per cog, "COG - EQUIPMENT/BOON" or "COG" alone. Names are recognized in every language whose card
/// texts are loaded (the current and reference ones; the others once
/// <see cref="LocalizationService.EnsureAllCardsAsync"/> has run: CabalPasteSheet, on an unknown line),
/// ignoring case, accents, spaces and the kind of dash. Faction: the given
/// one, otherwise the one where the cabal is closest to legal.
/// </summary>
public sealed class CabalImport(CatalogService catalog, LocalizationService l, CabalExporter exporter)
{
    public ImportResult Parse(string? text, string? faction)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0) return new(null, new[] { new ImportIssue("empty") });
        if (trimmed.StartsWith('{'))
        {
            var json = CabalExporter.FromJson(trimmed);
            return json is null ? new(null, new[] { new ImportIssue("json") })
                : new(json, Array.Empty<ImportIssue>(), json.Faction is { } f ? new[] { f.Code } : Array.Empty<string>());
        }
        // A share code or link (CabalCode); a mistyped one is reported unless the text reads otherwise.
        var code = CabalCode.TryRead(trimmed, catalog);
        if (code?.Cabal is { } decoded) return FromCode(decoded, faction);

        var (cogsByName, equipmentByName) = Indexes();

        string? name = null;
        var issues = new List<ImportIssue>();
        var cogs = new Cog?[3];
        var wanted = new Equipment?[3];             // equipment/boon asked for each slot
        var lines = trimmed.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!TryLine(lines[i], cogsByName, equipmentByName, out var cog, out var equipment))
            {
                if (i == 0) name = lines[i];       // first line not recognized: name of the cabal
                else issues.Add(new ImportIssue("unknownLine", (i + 1).ToString(CultureInfo.InvariantCulture), lines[i]));
                continue;
            }
            if (cogs[cog!.Rank - 1] is not null)
            {
                issues.Add(new ImportIssue("sameRank", (i + 1).ToString(CultureInfo.InvariantCulture), lines[i]));
                continue;
            }
            cogs[cog.Rank - 1] = cog;
            wanted[cog.Rank - 1] = equipment;
        }
        if (cogs.All(c => c is null))
            return new(null, code?.Problem is { } problem ? [new ImportIssue(problem)] : issues.Prepend(new ImportIssue("noCog")).ToList());

        var factions = Factions(faction, cogs, wanted);
        return new(exporter.ToModel(name, factions[0], cogs, wanted), issues, factions);
    }

    // Given faction, otherwise those closest to legal (the first one by default).
    private string[] Factions(string? faction, Cog?[] cogs, Equipment?[] wanted)
    {
        if (faction is { Length: > 0 } && catalog.AllFactions.Any(f => f.Code == faction)) return new[] { faction };
        var scores = catalog.AllFactions.Select(f => (f.Code, Issues: catalog.CheckLegality(f.Code, cogs, wanted).Issues.Count)).ToList();
        var best = scores.Min(s => s.Issues);
        return scores.Where(s => s.Issues == best).Select(s => s.Code).ToArray();
    }

    // A code: its faction, unless one is given (a tournament's player); cards unknown here reported.
    private ImportResult FromCode(CabalCode.Decoded code, string? faction)
    {
        var cogs = code.Cogs.Select(id => id is null ? null : catalog.CogById(id)).ToArray();
        var wanted = code.Equipment.Select(id => id is null ? null : catalog.EquipmentById(id)).ToArray();
        var missing = code.Cogs.Where(id => id is not null && catalog.CogById(id) is null)
            .Concat(code.Equipment.Where(id => id is not null && catalog.EquipmentById(id) is null)).OfType<string>().ToList();
        var issues = missing.Count == 0 ? Array.Empty<ImportIssue>() : new[] { new ImportIssue("codeMissing", string.Join(", ", missing)) };
        string[] factions =
            faction is { Length: > 0 } && catalog.AllFactions.Any(f => f.Code == faction) ? [faction]
            : code.Faction is { } own ? [own]
            : cogs.Any(c => c is not null) ? Factions(null, cogs, wanted)
            : [];
        return new(CabalCode.ToCabal(code with { Faction = factions.FirstOrDefault() }, catalog, l), issues, factions);
    }

    // Line "COG - EQUIPMENT" (the dash, spaced or not, that separates two known names: the hyphens
    // inside names, "Passe-droit", do not get in the way) or "COG" alone.
    private static bool TryLine(string line, Dictionary<string, Cog> cogs, Dictionary<string, Equipment> equipment,
        out Cog? cog, out Equipment? item)
    {
        var key = Key(line);
        item = null;
        if (cogs.TryGetValue(key, out cog)) return true;
        for (var at = key.IndexOf('-'); at >= 0; at = key.IndexOf('-', at + 1))
            if (cogs.TryGetValue(key[..at].TrimEnd(), out cog) && equipment.TryGetValue(key[(at + 1)..].TrimStart(), out item)) return true;
        cog = null;
        return false;
    }

    // The cards by name, in every loaded language: built again only when the catalog, the language
    // or the loaded languages change (not at each key typed in the paste sheet).
    private (Catalog Catalog, string Language, int Loaded, Dictionary<string, Cog> Cogs, Dictionary<string, Equipment> Equipment)? _index;

    private (Dictionary<string, Cog> Cogs, Dictionary<string, Equipment> Equipment) Indexes()
    {
        if (_index is { } i && ReferenceEquals(i.Catalog, catalog.Catalog) && i.Language == l.Current && i.Loaded == l.CardLanguagesLoaded)
            return (i.Cogs, i.Equipment);
        var cogs = Index(catalog.Catalog.Cogs.Where(c => !c.Scenario), c => l.AllNames(c).DefaultIfEmpty(c.Id).ToArray());
        var equipment = Index(catalog.Catalog.Equipment, e => l.AllNames(e).DefaultIfEmpty(e.Id).ToArray());
        _index = (catalog.Catalog, l.Current, l.CardLanguagesLoaded, cogs, equipment);
        return (cogs, equipment);
    }

    private static Dictionary<string, T> Index<T>(IEnumerable<T> items, Func<T, string[]> names)
    {
        var index = new Dictionary<string, T>();
        foreach (var item in items)
            foreach (var n in names(item))
                index.TryAdd(Key(n), item);
        return index;
    }

    /// <summary>Comparison key: uppercase without accents, dashes and apostrophes unified, spaces reduced.</summary>
    public static string Key(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch
            {
                '–' or '—' or '‐' or '−' => '-',
                '’' or '‘' or 'ʼ' => '\'',
                _ when char.IsWhiteSpace(ch) => ' ',
                _ => char.ToUpperInvariant(ch),
            });
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
