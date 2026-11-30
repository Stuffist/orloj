using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Olomoc.Online;
using Olomoc.Services;
using SkiaSharp;

// Imports the cards from Occicat's HD card images for Vassal (a ZIP of JPEGs, 744 × 1051 px, in
// folders: Profils, Equipements, Dons, ministeres, Artefacts, Activation, Propagande…, the English
// cards in EN/; its copies (bwaaaane/) left out, but for the French cards missing elsewhere), in
// French and in each language of CardSheet.ImageLanguages (English):
// - the cards beside the Block of an online game, each in two WebP files of
//   src/Olomoc.Shared/wwwroot/img/offblock/[{language}/] (emptied first): {name}.webp, small, shown in
//   the page, and hd/[{language}/]{name}.webp, loaded only when the card is hovered (enlarged beside
//   it, js/olomoc.js). Names: CardDecks (Source: the card's file in the ZIP), the propaganda cards and
//   the « Sur nos vies » one; the activation card of each cog of the French catalog (R{number}.jpg;
//   R13_23.jpg: both Robert Kadlec), only in French (no text but a name). The artefacts turned a
//   quarter left: upright as in the module (the logo's place on the card gives where a hostile comes in);
// - the front of each cog, equipment and boon of the French catalog, full size, as JPEG, into
//   img/cards/[{language}/]{id}.jpg (the builder: the card sheet printed, the equipment panel):
//   R{number}_recto.jpg (in English, R24 to R26: R{number}_recto_en.jpg), E{number}.jpg, D{number}.jpg.
// A card missing in a language: its French image there (listed), so that every path exists.

if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/CardImport -- <cards.zip> [repository]");
    return 1;
}
var root = args.Length > 1 ? args[1] : FindRoot(Directory.GetCurrentDirectory());
if (root is null)
{
    Console.Error.WriteLine("Repository not found (Olomoc.slnx): give its path as second argument.");
    return 1;
}
var web = Path.Combine(root, "src", "Olomoc.Shared", "wwwroot");
var offblock = Path.Combine(web, CardDecks.Images.TrimEnd('/'));
var cardsDir = Path.Combine(web, "img", "cards");

// Widths in px: the small one twice the largest shown (9rem, the column beside the Block), the big
// one twice the hovered card's (23.4rem), at most the image's own. JPEG of the builder's cards: full
// size (printed at 300 dpi), quality as the images imported before (about 150 KB each).
const int SmallWidth = 300, BigWidth = 750, WebpQuality = 80, JpegQuality = 88;
// Bicubic (Mitchell): sharp text without halos when shrinking.
var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);

// ---- Where each card is in the ZIP, by language ----

// French: the ZIP's Profils/ numbers R02 to R04 otherwise than the cards (R02: Jana Alena Novak…);
// its Equipements/E35 to E39 are the English cards: the French ones of its bwaaaane/ copy, except
// E37 (« Sur nos vies »), older there than its errata: left as it is in img/cards (null).
var frenchCards = new Dictionary<string, string?>
{
    ["2R02"] = "R04_recto.jpg", ["1R03"] = "R02_recto.jpg", ["2R04"] = "R03_recto.jpg",
    ["E35"] = "bwaaaane/Equipements/E35.jpg", ["E36"] = "bwaaaane/Equipements/E36.jpg", ["E37"] = null,
    ["E38"] = "bwaaaane/Equipements/E38.jpg", ["E39"] = "bwaaaane/Equipements/E39.jpg",
};
// English: the Parasite's profile under another name; the propaganda posters numbered otherwise
// (Pro_05 to Pro_08: posters without a French one, left out); no « Sur nos vies » poster.
var englishNames = new Dictionary<string, string>
{
    ["H03_recto.jpg"] = "Parasite_EN-01.jpg", ["H03_verso.jpg"] = "Parasite_EN-02.jpg",
    ["Propagande03.jpg"] = "Pro_03.jpg", ["Propagande04.jpg"] = "Pro_04.jpg",
    ["Propagande02.jpg"] = "Pro_02.jpg", ["Propagande01.jpg"] = "Pro_01.jpg",
};

using var zip = ZipFile.OpenRead(args[0]);
static bool In(ZipArchiveEntry e, string folder) => Regex.IsMatch(e.FullName, $"(^|/){folder}/", RegexOptions.IgnoreCase);
// The cards of a language by file name: French, all but EN/ and the bwaaaane/ copies; English, EN/.
Dictionary<string, ZipArchiveEntry> Index(Func<ZipArchiveEntry, bool> keep)
{
    var groups = zip.Entries.Where(e => e.Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && keep(e))
        .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    foreach (var same in groups.Where(g => g.Count() > 1))
        Console.WriteLine($"Several {same.Key}: {string.Join(", ", same.Select(e => e.FullName))} (the first one taken)");
    return groups.ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
}
var french = Index(e => !In(e, "EN") && !In(e, "bwaaaane"));
var english = Index(e => In(e, "EN"));

var missing = new List<string>();
var texts = JsonNode.Parse(File.ReadAllText(Path.Combine(web, "i18n", "fr", "cards.json")))!;
var cogs = texts["cogs"]!.AsObject().Select(kv => kv.Key).ToList();
var equipment = texts["equipment"]!.AsObject().Select(kv => kv.Key).ToList();
// The cog's number: 1R23 => 23.
static string Number(string cogId) => cogId[(cogId.IndexOf('R') + 1)..];

// ---- Cards beside the Block (CardDecks): small and big WebP into img/offblock/ ----
if (Directory.Exists(offblock)) Directory.Delete(offblock, recursive: true);
var (count, bytes) = (0, 0L);
foreach (var language in new string?[] { null }.Concat(CardSheet.ImageLanguages))
{
    var kept = new List<string>();
    Directory.CreateDirectory(Path.Combine(offblock, CardSheet.ImageFolder(language)));
    Directory.CreateDirectory(Path.Combine(offblock, "hd", CardSheet.ImageFolder(language)));
    // From the language's file, else the French image already written (kept).
    void Card(string? source, string target, string frenchTarget, bool quarterLeft = false)
    {
        var entry = language is null ? Entry(french, source) : Entry(english, source is null ? null : englishNames.GetValueOrDefault(source, source));
        if (entry is not null) Webp(entry, target, quarterLeft);
        else if (language is null) missing.Add(source ?? target);
        else
        {
            foreach (var (path, from) in new[] { (target, frenchTarget), (CardDecks.Zoom(target), CardDecks.Zoom(frenchTarget)) })
                File.Copy(Path.Combine(web, from), Path.Combine(web, path), overwrite: true);
            kept.Add(Path.GetFileNameWithoutExtension(target));
        }
    }
    foreach (var m in CardDecks.Ministries) Card(m.Source, CardDecks.Image(m.Id, language), CardDecks.Image(m.Id));
    foreach (var a in CardDecks.Artifacts) Card(a.Source, CardDecks.Image(a.Id, language), CardDecks.Image(a.Id), quarterLeft: true);
    foreach (var h in CardDecks.Hostiles)
    {
        Card(h.Front, CardDecks.Front(h, language), CardDecks.Front(h));
        Card(h.Back, CardDecks.Back(h, language), CardDecks.Back(h));
    }
    // Propaganda cards: the posters in the module's order (umbrella, eye, pill, helmet), not the
    // ZIP's; the one of « Sur nos vies » (in the ZIP's Activation/ folder).
    string[] propaganda = ["Propagande03.jpg", "Propagande04.jpg", "Propagande02.jpg", "Propagande01.jpg"];
    for (var n = 1; n <= CardDecks.PropagandaImages; n++) Card(propaganda[n - 1], CardDecks.Propaganda(n, language), CardDecks.Propaganda(n));
    Card("Sur nos vies.jpg", CardDecks.PropagandaImage(CardDecks.SurNosVies, language), CardDecks.PropagandaImage(CardDecks.SurNosVies));
    if (language is null)
    {
        // Activation cards, the same in every language: R{number}.jpg, or R{a}_{b}.jpg for two cogs.
        var activations = french.Keys
            .Select(name => (Name: name, Match: Regex.Match(name, @"^R(\d\d)(?:_(\d\d))?\.jpg$", RegexOptions.IgnoreCase)))
            .Where(x => x.Match.Success)
            .SelectMany(x => x.Match.Groups.Values.Skip(1).Where(g => g.Success).Select(g => (Number: g.Value, x.Name)))
            .ToDictionary(x => x.Number, x => x.Name);
        foreach (var id in cogs)
        {
            if (Entry(french, activations.GetValueOrDefault(Number(id))) is { } entry) Webp(entry, CardDecks.Activation(id));
            else missing.Add($"activation of {id}");
        }
    }
    if (kept.Count > 0) Console.WriteLine($"Beside the Block, in {language}: in French ({string.Join(", ", kept)}).");
}
Console.WriteLine($"Cards beside the Block: {count} images, {bytes / 1024} KB (small: {SmallWidth} px wide, big: {BigWidth} px in hd/).");

// ---- Builder's cards: the front of each cog, equipment and boon, full size, into img/cards/ ----
(count, bytes) = (0, 0L);
var left = new List<string>();
foreach (var id in cogs.Concat(equipment))
{
    var cog = cogs.Contains(id);
    if (frenchCards.TryGetValue(id, out var frenchSource) && frenchSource is null) left.Add(id);
    else if (Entry(french, frenchSource ?? (cog ? $"R{Number(id)}_recto.jpg" : $"{id}.jpg")) is { } entry) Jpeg(entry, Path.Combine(cardsDir, id + ".jpg"));
    else missing.Add($"{frenchSource} ({id})");
}
Console.WriteLine($"Builder's cards: {count} images, {bytes / 1024} KB (left as they were: {string.Join(", ", left)}).");
foreach (var language in CardSheet.ImageLanguages)
{
    (count, bytes) = (0, 0L);
    var folder = Path.Combine(cardsDir, language);
    if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    Directory.CreateDirectory(folder);
    var kept = new List<string>();
    foreach (var id in cogs.Concat(equipment))
    {
        var cog = cogs.Contains(id);
        var entry = cog ? Entry(english, $"R{Number(id)}_recto.jpg") ?? Entry(english, $"R{Number(id)}_recto_en.jpg") : Entry(english, $"{id}.jpg");
        if (entry is not null) Jpeg(entry, Path.Combine(folder, id + ".jpg"));
        else
        {
            File.Copy(Path.Combine(cardsDir, id + ".jpg"), Path.Combine(folder, id + ".jpg"), overwrite: true);
            kept.Add(id);
        }
    }
    Console.WriteLine($"Builder's cards in {language}: {count} images, {bytes / 1024} KB{(kept.Count > 0 ? $" (in French: {string.Join(", ", kept)})" : "")}.");
}

if (missing.Count > 0) Console.WriteLine($"Missing: {string.Join(", ", missing)}");
return missing.Count > 0 ? 2 : 0;

// A card's file: by its name in a language's cards, or by its path's end ("bwaaaane/Equipements/E35.jpg").
ZipArchiveEntry? Entry(Dictionary<string, ZipArchiveEntry> cards, string? source) =>
    source is null ? null
    : source.Contains('/') ? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/" + source, StringComparison.OrdinalIgnoreCase))
    : cards.GetValueOrDefault(source);

SKBitmap Load(ZipArchiveEntry entry)
{
    using var stream = entry.Open();
    using var memory = new MemoryStream();
    stream.CopyTo(memory);
    return SKBitmap.Decode(memory.ToArray());
}

// The ZIP's image as the small `target` and its big copy in hd/.
void Webp(ZipArchiveEntry entry, string target, bool quarterLeft = false)
{
    using var decoded = Load(entry);
    using var image = quarterLeft ? QuarterLeft(decoded) : decoded.Copy();
    foreach (var (path, width) in new[] { (CardDecks.Zoom(target), BigWidth), (target, SmallWidth) })
    {
        var w = Math.Min(width, image.Width);
        using var resized = image.Resize(new SKImageInfo(w, (int)Math.Round(image.Height * (double)w / image.Width)), sampling);
        using var data = SKImage.FromBitmap(resized).Encode(SKEncodedImageFormat.Webp, WebpQuality);
        Write(Path.Combine(web, path.Replace('/', Path.DirectorySeparatorChar)), data);
    }
}

// The ZIP's image, full size, as a JPEG file.
void Jpeg(ZipArchiveEntry entry, string file)
{
    using var image = Load(entry);
    using var data = SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
    Write(file, data);
}

void Write(string file, SKData data)
{
    File.WriteAllBytes(file, data.ToArray());
    bytes += data.Size;
    count++;
}

// The image turned a quarter left (anticlockwise).
static SKBitmap QuarterLeft(SKBitmap source)
{
    var turned = new SKBitmap(source.Height, source.Width);
    using var canvas = new SKCanvas(turned);
    canvas.Translate(0, source.Width);
    canvas.RotateDegrees(-90);
    using var image = SKImage.FromBitmap(source);
    canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));      // a quarter turn: pixels moved, not resampled
    return turned;
}

static string? FindRoot(string? dir)
{
    for (; dir is not null; dir = Path.GetDirectoryName(dir))
        if (File.Exists(Path.Combine(dir, "Olomoc.slnx"))) return dir;
    return null;
}
