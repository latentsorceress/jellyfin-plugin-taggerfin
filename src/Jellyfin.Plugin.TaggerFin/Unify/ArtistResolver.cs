namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>A MusicBrainz artist as the resolver needs it.</summary>
public sealed record CanonicalArtist(string Mbid, string Name, IReadOnlyList<string> Aliases);

/// <summary>Why a name resolved the way it did; used in the report.</summary>
public enum ResolveSource
{
    None,
    Manual,
    MusicBrainzId,
    Name,
    Alias,
}

public readonly record struct Resolution(string? Canonical, ResolveSource Source, string? Mbid);

/// <summary>
/// Maps artist name spellings to one canonical name. Pure logic: no Jellyfin or network calls.
/// </summary>
/// <remarks>
/// Order of trust:
/// 1. manual rules from the settings page;
/// 2. a MusicBrainz artist ID that belongs to the credit;
/// 3. the name's key matching exactly one artist's canonical name (or a library spelling that
///    MusicBrainz also lists for that artist);
/// 4. the key matching exactly one artist's MusicBrainz alias.
/// A key that points at two or more different artists is ambiguous and left alone.
/// </remarks>
public sealed class ArtistResolver
{
    private readonly Dictionary<string, CanonicalArtist> _byMbid = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _nameIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _aliasIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _manual = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _manualByMbid = new(StringComparer.OrdinalIgnoreCase);

    public ArtistResolver(
        IEnumerable<CanonicalArtist> artists,
        IEnumerable<(string Name, string Mbid)> observedPairs,
        IEnumerable<(string Variant, string Canonical)> manualRules,
        bool useAliases)
    {
        foreach (var a in artists)
        {
            if (string.IsNullOrWhiteSpace(a.Name))
            {
                continue;
            }

            _byMbid[a.Mbid] = a;
            Add(_nameIndex, a.Name, a.Mbid);
            if (useAliases)
            {
                foreach (var alias in a.Aliases)
                {
                    Add(_aliasIndex, alias, a.Mbid);
                }
            }
        }

        // A spelling the library pairs with an ID only counts when MusicBrainz agrees it is a name
        // of that artist. One mis-tagged album (Nobuo Uematsu credited with his side project's ID)
        // must not rename the artist everywhere else.
        foreach (var (name, mbid) in observedPairs)
        {
            if (_byMbid.TryGetValue(mbid, out var artist) && IsKnownNameOf(artist, NameNormalizer.Key(name)))
            {
                Add(_nameIndex, name, mbid);
            }
        }

        var rules = manualRules.ToList();
        foreach (var (variant, canonical) in rules)
        {
            var key = NameNormalizer.Key(variant);
            if (key.Length > 0 && !string.IsNullOrWhiteSpace(canonical))
            {
                _manual[key] = canonical.Trim();
            }
        }

        // A rule names a whole artist: if its left side is one MusicBrainz artist, every other
        // spelling of that artist (MusicBrainz's own name, its aliases, the ID in the tags) gets
        // the rule's name too. "Tarja Turunen => Tarja Turunen" also catches "Tarja".
        foreach (var (variant, canonical) in rules)
        {
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            var r = ResolveWithoutRules(NameNormalizer.Key(variant), null);
            if (r.Mbid is not null)
            {
                _manualByMbid[r.Mbid] = canonical.Trim();
            }
        }
    }

    /// <summary>Keys that point at more than one artist, with the artists' names.</summary>
    public IEnumerable<(string Key, IReadOnlyList<string> Names)> AmbiguousKeys =>
        _nameIndex
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => (kv.Key, (IReadOnlyList<string>)kv.Value.Select(m => $"{_byMbid[m].Name} [{m}]").ToList()));

    public CanonicalArtist? ByMbid(string mbid) => _byMbid.GetValueOrDefault(mbid);

    public Resolution Resolve(string name, string? mbid = null)
    {
        var key = NameNormalizer.Key(name);
        if (key.Length == 0)
        {
            return default;
        }

        if (_manual.TryGetValue(key, out var manual))
        {
            return new Resolution(manual, ResolveSource.Manual, ResolveWithoutRules(key, mbid).Mbid);
        }

        var result = ResolveWithoutRules(key, mbid);
        if (result.Mbid is not null && _manualByMbid.TryGetValue(result.Mbid, out var byRule))
        {
            return new Resolution(byRule, ResolveSource.Manual, result.Mbid);
        }

        return result;
    }

    private Resolution ResolveWithoutRules(string key, string? mbid)
    {
        if (key.Length == 0)
        {
            return default;
        }

        if (mbid is not null && _byMbid.TryGetValue(mbid, out var byId))
        {
            return new Resolution(byId.Name, ResolveSource.MusicBrainzId, byId.Mbid);
        }

        if (_nameIndex.TryGetValue(key, out var ids))
        {
            // Two artists sharing a name (the band vs the singer): leave it to the ID, if any.
            return ids.Count == 1 ? Hit(ids.First(), ResolveSource.Name) : default;
        }

        if (_aliasIndex.TryGetValue(key, out var aliasIds) && aliasIds.Count == 1)
        {
            return Hit(aliasIds.First(), ResolveSource.Alias);
        }

        return default;
    }

    private static bool IsKnownNameOf(CanonicalArtist artist, string key) =>
        key.Length > 0
        && (NameNormalizer.Key(artist.Name) == key || artist.Aliases.Any(a => NameNormalizer.Key(a) == key));

    private Resolution Hit(string mbid, ResolveSource source) =>
        new(_byMbid[mbid].Name, source, mbid);

    private static void Add(Dictionary<string, HashSet<string>> index, string name, string mbid)
    {
        var key = NameNormalizer.Key(name);
        if (key.Length == 0)
        {
            return;
        }

        if (!index.TryGetValue(key, out var set))
        {
            index[key] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        set.Add(mbid);
    }

    /// <summary>Parses the settings page's manual rules: one <c>variant =&gt; canonical</c> per line.</summary>
    public static IEnumerable<(string Variant, string Canonical)> ParseManualRules(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var at = line.IndexOf("=>", StringComparison.Ordinal);
            if (at <= 0)
            {
                continue;
            }

            var variant = line[..at].Trim();
            var canonical = line[(at + 2)..].Trim();
            if (variant.Length > 0 && canonical.Length > 0)
            {
                yield return (variant, canonical);
            }
        }
    }
}
