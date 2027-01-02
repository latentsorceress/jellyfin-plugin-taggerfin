namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>One manual rule as the Rules page shows it.</summary>
public sealed class ManualRule
{
    public string Variant { get; set; } = string.Empty;

    public string Canonical { get; set; } = string.Empty;

    /// <summary>The loose key the left side matches on, so the page can show what it covers.</summary>
    public string Key { get; set; } = string.Empty;
}

/// <summary>
/// Edits the manual rules text (one <c>variant =&gt; canonical</c> per line) without disturbing
/// comments, blank lines or the order of the other rules.
/// </summary>
public static class RuleText
{
    public static List<ManualRule> List(string? text) =>
        ArtistResolver.ParseManualRules(text)
            .Select(r => new ManualRule { Variant = r.Variant, Canonical = r.Canonical, Key = NameNormalizer.Key(r.Variant) })
            .ToList();

    /// <summary>
    /// Adds a rule, or replaces the rule whose left side matches the same names.
    /// <paramref name="replacing"/> names an existing rule being edited, whose left side may differ.
    /// </summary>
    public static string Upsert(string? text, string variant, string canonical, string? replacing = null)
    {
        variant = Clean(variant);
        canonical = Clean(canonical);
        if (NameNormalizer.Key(variant).Length == 0 || canonical.Length == 0)
        {
            throw new ArgumentException("Both sides of a rule need a name.");
        }

        var newLine = $"{variant} => {canonical}";
        var lines = Lines(text);
        var keys = new[] { NameNormalizer.Key(variant), NameNormalizer.Key(replacing) }.Where(k => k.Length > 0).ToHashSet();
        var at = lines.FindIndex(l => keys.Contains(LineKey(l)));
        lines.RemoveAll(l => keys.Contains(LineKey(l)));
        if (at < 0 || at > lines.Count)
        {
            // Keep a tidy file: no run of blank lines before the new rule.
            while (lines.Count > 0 && lines[^1].Trim().Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            lines.Add(newLine);
        }
        else
        {
            lines.Insert(at, newLine);
        }

        return string.Join('\n', lines);
    }

    /// <summary>Removes the rule whose left side matches <paramref name="variant"/>'s names.</summary>
    public static string Remove(string? text, string variant)
    {
        var key = NameNormalizer.Key(variant);
        var lines = Lines(text);
        lines.RemoveAll(l => key.Length > 0 && LineKey(l) == key);
        return string.Join('\n', lines);
    }

    /// <summary>Every line that is not a rule, a note (#) or blank, with a 1-based line number.</summary>
    public static List<(int Line, string Message)> Problems(string? text)
    {
        var problems = new List<(int, string)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var lines = Lines(text);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var at = line.IndexOf("=>", StringComparison.Ordinal);
            if (at < 0)
            {
                problems.Add((i + 1, "No \"=>\": write old spelling => new name"));
                continue;
            }

            var left = line[..at].Trim();
            var right = line[(at + 2)..].Trim();
            if (NameNormalizer.Key(left).Length == 0)
            {
                problems.Add((i + 1, "Nothing to match on the left of =>"));
            }
            else if (right.Length == 0)
            {
                problems.Add((i + 1, "No name on the right of =>"));
            }
            else if (right.Contains("=>", StringComparison.Ordinal))
            {
                problems.Add((i + 1, "More than one => on the line"));
            }
            else if (seen.TryGetValue(NameNormalizer.Key(left), out var first))
            {
                problems.Add((i + 1, $"Catches the same names as line {first}; only one can apply"));
            }
            else
            {
                seen[NameNormalizer.Key(left)] = i + 1;
            }
        }

        return problems;
    }

    private static List<string> Lines(string? text) =>
        string.IsNullOrEmpty(text) ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();

    /// <summary>The key of a rule line's left side; empty for comments, blanks and malformed lines.</summary>
    private static string LineKey(string line)
    {
        var rule = ArtistResolver.ParseManualRules(line).FirstOrDefault();
        return rule.Variant is null ? string.Empty : NameNormalizer.Key(rule.Variant);
    }

    // A line break or "=>" inside a name would break the line format.
    private static string Clean(string s) =>
        s.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)
         .Replace("=>", "=", StringComparison.Ordinal).Trim();
}
