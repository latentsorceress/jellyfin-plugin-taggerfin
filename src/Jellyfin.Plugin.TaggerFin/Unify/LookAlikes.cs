namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>One spelling of an album artist, and how many albums use it.</summary>
public sealed class Spelling
{
    public string Name { get; set; } = string.Empty;

    public int Albums { get; set; }
}

/// <summary>Album artist names Jellyfin keeps as separate artists although they look like one.</summary>
public sealed class LookAlikeGroup
{
    /// <summary>"same": equal apart from case, accents, punctuation and spaces. "near": a letter or two apart.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The spellings, most used first.</summary>
    public List<Spelling> Names { get; set; } = [];
}

/// <summary>Finds look-alike album artist names.</summary>
public static class LookAlikes
{
    /// <summary>
    /// Groups names that share a key (always the same artist to Jellyfin's eye but not to its database),
    /// then pairs of groups whose keys are one edit apart (two for long names). Short keys are not
    /// paired as near misses: "Ghost" and "Host" are different bands.
    /// </summary>
    public static List<LookAlikeGroup> Find(IEnumerable<(string Name, int Albums)> names)
    {
        var byKey = names
            .Where(n => !string.IsNullOrWhiteSpace(n.Name))
            .GroupBy(n => n.Name, StringComparer.Ordinal)
            .Select(g => new Spelling { Name = g.Key, Albums = g.Sum(x => x.Albums) })
            .GroupBy(s => NameNormalizer.Key(s.Name), StringComparer.Ordinal)
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.Albums).ThenBy(s => s.Name, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

        var groups = byKey.Where(kv => kv.Value.Count > 1)
            .Select(kv => new LookAlikeGroup { Kind = "same", Names = kv.Value })
            .ToList();

        var keys = byKey.Keys.Where(k => k.Length >= 6).OrderBy(k => k, StringComparer.Ordinal).ToList();
        for (var i = 0; i < keys.Count; i++)
        {
            for (var j = i + 1; j < keys.Count; j++)
            {
                var a = keys[i];
                var b = keys[j];
                var max = Math.Min(a.Length, b.Length) >= 12 ? 2 : 1;
                if (Math.Abs(a.Length - b.Length) > max || Distance(a, b, max) > max || IsNumberedSibling(a, b))
                {
                    continue;
                }

                groups.Add(new LookAlikeGroup
                {
                    Kind = "near",
                    Names = [.. byKey[a].Concat(byKey[b]).OrderByDescending(s => s.Albums).ThenBy(s => s.Name, StringComparer.Ordinal)],
                });
            }
        }

        return groups
            .OrderBy(g => g.Kind == "same" ? 0 : 1)
            .ThenByDescending(g => g.Names.Sum(n => n.Albums))
            .ToList();
    }

    /// <summary>"blink182" and "blink183", "boyz2men"…: keys differing only in a digit are left apart.</summary>
    private static bool IsNumberedSibling(string a, string b) =>
        a.Length == b.Length && a.Zip(b).Where(p => p.First != p.Second).All(p => char.IsDigit(p.First) && char.IsDigit(p.Second));

    /// <summary>Edit distance, giving up (returns max + 1) once it is past <paramref name="max"/>.</summary>
    internal static int Distance(string a, string b, int max)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var best = cur[0];
            for (var j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                best = Math.Min(best, cur[j]);
            }

            if (best > max)
            {
                return max + 1;
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }
}
