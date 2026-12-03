using System.Globalization;
using System.Text;

namespace Olomoc.Services;

/// <summary>Text without its accents ("Opérateur" → "Operateur"), for searches, name keys and file names.</summary>
public static class TextFold
{
    public static string RemoveDiacritics(string s) => Fold(s, ch => ch);

    /// <summary>Without accents, each remaining character through <paramref name="map"/>.</summary>
    public static string Fold(string s, Func<char, char> map)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(map(ch));
        return sb.ToString();
    }
}
