using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Olomoc.Online;
using SkiaSharp;

// Imports the cards from Occicat's HD card images for Vassal (a ZIP of JPEGs, 744 × 1051 px, in
// folders: Profils, Equipements, Dons, ministeres, Artefacts, Activation, Propagande…; its EN/ folder
// and its copies (bwaaaane/) left out, but for the French cards missing elsewhere, see French):
// - the cards beside the Block of an online game, each in two WebP files of
//   src/Olomoc.Shared/wwwroot/img/offblock/ (emptied first): {name}.webp, small, shown in the page,
//   and hd/{name}.webp, loaded only when the card is hovered (enlarged beside it, js/olomoc.js).
//   Names: CardDecks (Source: the card's file in the ZIP), the activation card of each cog of the
//   French catalog (R{number}.jpg; R13_23.jpg: both Robert Kadlec), the propaganda cards and the
//   « Sur nos vies » one. The artefacts turned a quarter left: upright as in the module (the logo's
//   place on the card gives where a hostile comes in);
// - the front of each cog, equipment and boon of the French catalog, full size, as JPEG, into
//   img/cards/{id}.jpg (the builder: the card sheet printed, the equipment panel): R{number}_recto.jpg,
//   E{number}.jpg, D{number}.jpg.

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

// The ZIP's Equipements/E35 to E39 are the English cards: the French ones of its bwaaaane/ copy,
// except E37 (« Sur nos vies »), older there than its errata (the propaganda card replaced): left as
// it is in img/cards (null).
var french = new Dictionary<string, string?>
{
    ["E35"] = "bwaaaane/Equipements/E35.jpg",
    ["E36"] = "bwaaaane/Equipements/E36.jpg",
    ["E37"] = null,
    ["E38"] = "bwaaaane/Equipements/E38.jpg",
    ["E39"] = "bwaaaane/Equipements/E39.jpg",
};

using var zip = ZipFile.OpenRead(args[0]);
// The French cards by file name (the EN/ folder and the bwaaaane/ copies left out).
var entries = zip.Entries
    .Where(e => e.Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
    .Where(e => !Regex.IsMatch(e.FullName, @"(^|/)(EN|bwaaaane)/", RegexOptions.IgnoreCase))
    .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
foreach (var (name, same) in entries.Where(e => e.Value.Count > 1))
    Console.WriteLine($"Several {name}: {string.Join(", ", same.Select(e => e.FullName))} (the first one taken)");
var missing = new List<string>();
var texts = JsonNode.Parse(File.ReadAllText(Path.Combine(web, "i18n", "fr", "cards.json")))!;
var cogs = texts["cogs"]!.AsObject().Select(kv => kv.Key).ToList();
var equipment = texts["equipment"]!.AsObject().Select(kv => kv.Key).ToList();

// ---- Cards beside the Block (CardDecks): small and big WebP into img/offblock/ ----
if (Directory.Exists(offblock)) Directory.Delete(offblock, recursive: true);
Directory.CreateDirectory(Path.Combine(offblock, "hd"));
var (count, bytes) = (0, 0L);
foreach (var m in CardDecks.Ministries) Webp(m.Source, CardDecks.Image(m.Id));
foreach (var a in CardDecks.Artifacts) Webp(a.Source, CardDecks.Image(a.Id), quarterLeft: true);
foreach (var h in CardDecks.Hostiles)
{
    Webp(h.Front, CardDecks.Front(h));
    Webp(h.Back, CardDecks.Back(h));
}
// Activation cards: R{number}.jpg, or R{a}_{b}.jpg for two cogs (the cog's id: {rank}R{number}).
var activations = entries.Keys
    .Select(name => (Name: name, Match: Regex.Match(name, @"^R(\d\d)(?:_(\d\d))?\.jpg$", RegexOptions.IgnoreCase)))
    .Where(x => x.Match.Success)
    .SelectMany(x => x.Match.Groups.Values.Skip(1).Where(g => g.Success).Select(g => (Number: g.Value, x.Name)))
    .ToDictionary(x => x.Number, x => x.Name);
foreach (var id in cogs)
    Webp(activations.GetValueOrDefault(Number(id)), CardDecks.Activation(id), what: $"activation of {id}");
// Propaganda cards: the posters in the module's order (umbrella, eye, pill, helmet), not the ZIP's;
// the one of « Sur nos vies » (in the ZIP's Activation/ folder).
string[] propaganda = ["Propagande03.jpg", "Propagande04.jpg", "Propagande02.jpg", "Propagande01.jpg"];
for (var n = 1; n <= CardDecks.PropagandaImages; n++) Webp(propaganda[n - 1], CardDecks.Propaganda(n));
Webp("Sur nos vies.jpg", CardDecks.PropagandaImage(CardDecks.SurNosVies));
Console.WriteLine($"Cards beside the Block: {count} images, {bytes / 1024} KB (small: {SmallWidth} px wide, big: {BigWidth} px in hd/).");

// ---- Builder's cards: the front of each cog, equipment and boon, full size, into img/cards/ ----
(count, bytes) = (0, 0L);
var kept = new List<string>();
foreach (var id in cogs) Jpeg($"R{Number(id)}_recto.jpg", id);
foreach (var id in equipment)
{
    if (!french.TryGetValue(id, out var source)) Jpeg($"{id}.jpg", id);
    else if (source is null) kept.Add(id);
    else Jpeg(source, id);
}
Console.WriteLine($"Builder's cards: {count} images, {bytes / 1024} KB (left as they were: {string.Join(", ", kept)}).");

if (missing.Count > 0) Console.WriteLine($"Missing: {string.Join(", ", missing)}");
return missing.Count > 0 ? 2 : 0;

// The cog's number: 1R23 => 23.
static string Number(string cogId) => cogId[(cogId.IndexOf('R') + 1)..];

// The ZIP's image: by file name, or by its path's end ("bwaaaane/Equipements/E35.jpg"); null if missing.
SKBitmap? Load(string? source)
{
    var entry = source is null ? null
        : source.Contains('/') ? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/" + source, StringComparison.OrdinalIgnoreCase))
        : entries.TryGetValue(source, out var found) ? found[0] : null;
    if (entry is null) return null;
    using var stream = entry.Open();
    using var memory = new MemoryStream();
    stream.CopyTo(memory);
    return SKBitmap.Decode(memory.ToArray());
}

// The ZIP's image `source` as the small `target` and its big copy in hd/.
void Webp(string? source, string target, bool quarterLeft = false, string? what = null)
{
    using var decoded = Load(source);
    if (decoded is null)
    {
        missing.Add(what ?? source ?? target);
        return;
    }
    using var image = quarterLeft ? QuarterLeft(decoded) : decoded.Copy();
    foreach (var (path, width) in new[] { (CardDecks.Zoom(target), BigWidth), (target, SmallWidth) })
    {
        var w = Math.Min(width, image.Width);
        using var resized = image.Resize(new SKImageInfo(w, (int)Math.Round(image.Height * (double)w / image.Width)), sampling);
        using var data = SKImage.FromBitmap(resized).Encode(SKEncodedImageFormat.Webp, WebpQuality);
        Write(Path.Combine(web, path.Replace('/', Path.DirectorySeparatorChar)), data);
    }
}

// The ZIP's image `source`, full size, as img/cards/{id}.jpg.
void Jpeg(string source, string id)
{
    using var image = Load(source);
    if (image is null)
    {
        missing.Add($"{source} ({id})");
        return;
    }
    using var data = SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
    Write(Path.Combine(cardsDir, id + ".jpg"), data);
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
