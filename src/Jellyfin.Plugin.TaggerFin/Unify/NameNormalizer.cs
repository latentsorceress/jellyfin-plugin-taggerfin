using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>
/// Reduces an artist name to a comparison key, so spellings that differ only in case,
/// accents, punctuation or spacing compare equal:
/// "(hed) pe", "(həd) p.e." and "Hed PE" all become "hedpe".
/// </summary>
public static class NameNormalizer
{
    public static string Key(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var decomposed = name.Trim().Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var raw in decomposed)
        {
            var c = raw;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            c = c switch
            {
                'ə' or 'Ə' or 'ǝ' or 'Ǝ' or '\u04D9' or '\u04D8' => 'e', // Latin and Cyrillic schwa
                'ø' or 'Ø' => 'o',
                'æ' or 'Æ' => 'a',
                'ß' => 's',
                'ł' or 'Ł' => 'l',
                'đ' or 'Đ' => 'd',
                '&' or '+' => '\u0001', // stands for "and"
                _ => c,
            };

            if (c == '\u0001')
            {
                sb.Append(" and ");
            }
            else if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(' ');
            }
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // "The Beatles" = "Beatles", but "The The" keeps its name.
        if (words.Count > 1 && words[0] == "the" && !words.Skip(1).All(w => w == "the"))
        {
            words.RemoveAt(0);
        }

        return string.Concat(words);
    }
}
