using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.MusicBrainz;

public sealed class MbArtistRecord
{
    public string Mbid { get; set; } = string.Empty;

    /// <summary>The ID MusicBrainz answered with; differs from <see cref="Mbid"/> when artists were merged.</summary>
    public string? CurrentMbid { get; set; }

    public string? Name { get; set; }

    public string? SortName { get; set; }

    public List<string> Aliases { get; set; } = [];

    public List<string> Genres { get; set; } = [];

    /// <summary>The artist's English (or other Latin-script) name, from its aliases, when its main name is in another script.</summary>
    public string? LatinName { get; set; }

    /// <summary>The artist's Discogs ID, from the Discogs page MusicBrainz links to (format 3 and later).</summary>
    public string? DiscogsId { get; set; }

    /// <summary>Cache record format. 2 added <see cref="LatinName"/>, 3 added <see cref="DiscogsId"/>.</summary>
    public int Version { get; set; }

    public bool NotFound { get; set; }

    public DateTime FetchedUtc { get; set; }
}

/// <summary>
/// Reads artists from the MusicBrainz web service, one request at a time at the configured pace,
/// and keeps what it read in a JSON cache in the plugin's data folder.
/// </summary>
public sealed class MusicBrainzClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<MusicBrainzClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _cacheLock = new();
    private Dictionary<string, MbArtistRecord>? _cache;
    private DateTime _lastRequestUtc = DateTime.MinValue;
    private int _unsaved;

    public MusicBrainzClient(IHttpClientFactory httpClientFactory, ILogger<MusicBrainzClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public const int CurrentVersion = 3;

    /// <summary>True when the name has at least one Latin letter ("Joe Hisaishi" yes, "久石譲" no).</summary>
    public static bool HasLatinLetters(string? name) =>
        name is not null && name.Any(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '\u00C0' and <= '\u024F'));

    private static string CachePath =>
        Path.Combine(Plugin.Instance!.DataFolderPath, "musicbrainz-artists.json");

    public bool IsFresh(string mbid, int cacheDays, bool needDiscogs = false)
    {
        var cache = LoadCache();
        lock (_cacheLock)
        {
            // Older records are only refetched when they lack something this run needs: the Latin
            // name (format 2) for non-Latin names, the Discogs link (format 3) when names come from Discogs.
            return cache.TryGetValue(mbid, out var r)
                && r.FetchedUtc > DateTime.UtcNow.AddDays(-cacheDays)
                && (r.NotFound || r.Version >= CurrentVersion
                    || (!needDiscogs && (r.Version >= 2 || HasLatinLetters(r.Name))));
        }
    }

    public MbArtistRecord? GetCached(string mbid)
    {
        var cache = LoadCache();
        lock (_cacheLock)
        {
            return cache.GetValueOrDefault(mbid);
        }
    }

    /// <summary>Returns the artist, from the cache when fresh. Null when MusicBrainz could not be reached.</summary>
    public async Task<MbArtistRecord?> GetArtistAsync(
        string mbid, string baseUrl, int delayMs, int cacheDays, CancellationToken cancellationToken, bool needDiscogs = false)
    {
        if (IsFresh(mbid, cacheDays, needDiscogs))
        {
            return GetCached(mbid);
        }

        var url = $"{baseUrl.TrimEnd('/')}/ws/2/artist/{Uri.EscapeDataString(mbid)}?inc=aliases+genres+url-rels&fmt=json";
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var response = await SendPacedAsync(url, delayMs, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return GetCached(mbid);
            }

            if (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.BadRequest)
            {
                return Store(new MbArtistRecord { Mbid = mbid, NotFound = true, FetchedUtc = DateTime.UtcNow });
            }

            if (response.StatusCode == HttpStatusCode.ServiceUnavailable || (int)response.StatusCode == 429)
            {
                // MusicBrainz is busy: back off and try again.
                var wait = TimeSpan.FromSeconds(Math.Pow(2, attempt) * 2);
                _logger.LogDebug("MusicBrainz busy for {Mbid}, retrying in {Wait}", mbid, wait);
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("MusicBrainz answered {Status} for artist {Mbid}", (int)response.StatusCode, mbid);
                return GetCached(mbid);
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                MbArtistDto? dto;
                try
                {
                    dto = await JsonSerializer.DeserializeAsync<MbArtistDto>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "MusicBrainz's answer for artist {Mbid} was not JSON", mbid);
                    return GetCached(mbid);
                }

                if (dto?.Name is null)
                {
                    return GetCached(mbid);
                }

                return Store(new MbArtistRecord
                {
                    Mbid = mbid,
                    CurrentMbid = dto.Id,
                    Name = dto.Name,
                    SortName = dto.SortName,
                    Aliases = dto.Aliases?.Select(a => a.Name).OfType<string>().Distinct().ToList() ?? [],
                    Genres = dto.Genres?.OrderByDescending(g => g.Count).Select(g => g.Name).OfType<string>().ToList() ?? [],
                    LatinName = PickLatinName(dto),
                    DiscogsId = dto.Relations?.Where(r => r.Type == "discogs").Select(r => DiscogsIdFromUrl(r.Url?.Resource))
                        .FirstOrDefault(id => id is not null),
                    Version = CurrentVersion,
                    FetchedUtc = DateTime.UtcNow,
                });
            }
        }

        _logger.LogWarning("MusicBrainz stayed busy; skipping artist {Mbid} this run", mbid);
        return GetCached(mbid);
    }

    public void SaveCache()
    {
        Dictionary<string, MbArtistRecord> snapshot;
        lock (_cacheLock)
        {
            if (_cache is null)
            {
                return;
            }

            snapshot = new Dictionary<string, MbArtistRecord>(_cache, StringComparer.OrdinalIgnoreCase);
            _unsaved = 0;
        }

        try
        {
            SafeFile.Write(CachePath, JsonSerializer.Serialize(snapshot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save the MusicBrainz cache to {Path}", CachePath);
        }
    }

    private async Task<HttpResponseMessage?> SendPacedAsync(string url, int delayMs, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = _lastRequestUtc.AddMilliseconds(Math.Max(delayMs, 0)) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            var client = _httpClientFactory.CreateClient(nameof(MusicBrainzClient));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            // MusicBrainz asks every client to identify itself.
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("JellyfinTaggerFin", "1.0.0"));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("(self-hosted Jellyfin plugin)"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            try
            {
                return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                // The second is a timeout: one slow answer must not cancel the whole run.
                _logger.LogWarning(ex, "Could not reach MusicBrainz at {Url}", url);
                return null;
            }
            finally
            {
                _lastRequestUtc = DateTime.UtcNow;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private MbArtistRecord Store(MbArtistRecord record)
    {
        LoadCache();
        bool save;
        lock (_cacheLock)
        {
            _cache![record.Mbid] = record;
            save = ++_unsaved >= 25;
        }

        if (save)
        {
            SaveCache();
        }

        return record;
    }

    private Dictionary<string, MbArtistRecord> LoadCache()
    {
        lock (_cacheLock)
        {
            if (_cache is not null)
            {
                return _cache;
            }

            _cache = new Dictionary<string, MbArtistRecord>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(CachePath))
                {
                    var loaded = JsonSerializer.Deserialize<Dictionary<string, MbArtistRecord>>(File.ReadAllText(CachePath));
                    if (loaded is not null)
                    {
                        foreach (var kv in loaded)
                        {
                            _cache[kv.Key] = kv.Value;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Ignoring unreadable MusicBrainz cache at {Path}", CachePath);
            }

            return _cache;
        }
    }

    private static string? PickLatinName(MbArtistDto dto)
    {
        if (HasLatinLetters(dto.Name) || dto.Aliases is null)
        {
            return null;
        }

        var latin = dto.Aliases
            .Where(a => HasLatinLetters(a.Name) && !string.Equals(a.Type, "Search hint", StringComparison.OrdinalIgnoreCase))
            .ToList();
        static bool En(MbNameDto a) => a.Locale?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;
        return (latin.FirstOrDefault(a => En(a) && a.Primary == true)
                ?? latin.FirstOrDefault(En)
                ?? latin.FirstOrDefault(a => a.Primary == true)
                ?? latin.FirstOrDefault())?.Name;
    }

    /// <summary>"https://www.discogs.com/artist/12345-Name" → "12345".</summary>
    internal static string? DiscogsIdFromUrl(string? url)
    {
        if (url is null)
        {
            return null;
        }

        var at = url.IndexOf("/artist/", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return null;
        }

        var id = new string(url[(at + 8)..].TakeWhile(char.IsAsciiDigit).ToArray());
        return id.Length > 0 ? id : null;
    }

    private sealed class MbRelationDto
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("url")]
        public MbUrlDto? Url { get; set; }
    }

    private sealed class MbUrlDto
    {
        [JsonPropertyName("resource")]
        public string? Resource { get; set; }
    }

    private sealed class MbArtistDto
    {
        [JsonPropertyName("relations")]
        public List<MbRelationDto>? Relations { get; set; }

        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("sort-name")]
        public string? SortName { get; set; }

        [JsonPropertyName("aliases")]
        public List<MbNameDto>? Aliases { get; set; }

        [JsonPropertyName("genres")]
        public List<MbGenreDto>? Genres { get; set; }
    }

    private sealed class MbNameDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("locale")]
        public string? Locale { get; set; }

        [JsonPropertyName("primary")]
        public bool? Primary { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    private sealed class MbGenreDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("count")]
        public int Count { get; set; }
    }
}
