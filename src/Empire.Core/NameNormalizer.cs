using System.Globalization;
using System.Text;

namespace Empire.Core;

/// <summary>
/// Canonical form used for duplicate detection and guess matching: case-insensitive,
/// with whitespace, punctuation and diacritics stripped ("Beyoncé" == "beyonce" == "B-E-Y-O-N-C-E").
/// </summary>
public static class NameNormalizer
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static bool AreEquivalent(string? a, string? b) => Normalize(a) == Normalize(b);
}
