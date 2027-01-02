using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.TaggerFin.Unify;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TaggerFin.Discogs;

/// <summary>What Discogs says about one artist.</summary>
public sealed class DiscogsArtistRecord
{
    public string Id { get; set; } = string.Empty;

    /// <summary>The name, without Discogs's " (2)" disambiguation number.</summary>
    public string? Name { get; set; }

    public bool NotFound { get; set; }

    public DateTime FetchedUtc { get; set; }
}

/// <summary>
/// Reads artist names from the Discogs API, one request at a time (Discogs allows 25 a minute
/// without a token and 60 with one), and keeps them in a JSON cache in the plugin's data folder.
/// </summary>
public sealed partial class DiscogsClient
{
    private const string BaseUrl = "https://api.discogs.com";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DiscogsClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _cacheLock = new();
    private Dictionary<string, DiscogsArtistRecord>? _cache;
    private DateTime _lastRequestUtc = DateTime.MinValue;

    public DiscogsClient(IHttpClientFactory httpClientFactory, ILogger<DiscogsClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    private static string CachePath => Path.Combine(Plugin.Instance!.DataFolderPath, "discogs-artists.json");

    /// <summary>"Ghost (2)" → "Ghost". Discogs numbers artists who share a name.</summary>
    public static string StripNumber(string name) => NumberSuffix().Replace(name, string.Empty).Trim();

    /// <summary>The artist's Discogs name by Discogs ID, from the cache when fresh. Null if Discogs could not be reached.</summary>
    public async Task<DiscogsArtistRecord?> GetArtistAsync(string id, string? token, int delayMs, int cacheDays, CancellationToken cancellationToken)
    {
        var cached = Cached(id);
        if (cached is not null && cached.FetchedUtc > DateTime.UtcNow.AddDays(-cacheDays))
        {
            return cached;
        }

        using var doc = await GetJsonAsync($"{BaseUrl}/artists/{Uri.EscapeDataString(id)}", token, delayMs, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return cached;
        }

        var record = new DiscogsArtistRecord { Id = id, FetchedUtc = DateTime.UtcNow };
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("name", out var name))
        {
            record.NotFound = true;
        }
        else
        {
            record.Name = StripNumber(name.GetString() ?? string.Empty);
        }

        return Store(record);
    }

    /// <summary>
    /// The Discogs ID of the one artist whose name has this key, by searching (needs a token).
    /// Null when there is no token, no match, or more than one.
    /// </summary>
    public async Task<string?> SearchAsync(string name, string token, int delayMs, CancellationToken cancellationToken)
    {
        var url = $"{BaseUrl}/database/search?type=artist&per_page=10&q={Uri.EscapeDataString(name)}";
        using var doc = await GetJsonAsync(url, token, delayMs, cancellationToken).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("results", out var results))
        {
            return null;
        }

        var key = NameNormalizer.Key(name);
        var hits = results.EnumerateArray()
            .Where(r => r.TryGetProperty("title", out var t) && NameNormalizer.Key(StripNumber(t.GetString() ?? string.Empty)) == key)
            .Select(r => r.GetProperty("id").GetRawText())
            .Distinct()
            .ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    public void SaveCache()
    {
        lock (_cacheLock)
        {
            if (_cache is null)
            {
                return;
            }

            try
            {
                SafeFile.Write(CachePath, JsonSerializer.Serialize(_cache));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not save the Discogs cache to {Path}", CachePath);
            }
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, string? token, int delayMs, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            HttpResponseMessage? response = null;
            try
            {
                var wait = _lastRequestUtc.AddMilliseconds(Math.Max(delayMs, 0)) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("JellyfinTaggerFin", "1.0"));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (!string.IsNullOrWhiteSpace(token))
                {
                    request.Headers.TryAddWithoutValidation("Authorization", "Discogs token=" + token.Trim());
                }

                response = await _httpClientFactory.CreateClient(nameof(DiscogsClient)).SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                // The second is a timeout: one slow answer must not cancel the whole run.
                _logger.LogWarning(ex, "Could not reach Discogs");
                return null;
            }
            finally
            {
                _lastRequestUtc = DateTime.UtcNow;
                _gate.Release();
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return JsonDocument.Parse("null");
                }

                if ((int)response.StatusCode == 429 || response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15 * attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Discogs answered {Status} for {Url}", (int)response.StatusCode, url);
                    return null;
                }

                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    try
                    {
                        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "Discogs's answer was not JSON");
                        return null;
                    }
                }
            }
        }

        _logger.LogWarning("Discogs stayed busy for {Url}", url);
        return null;
    }

    private DiscogsArtistRecord? Cached(string id)
    {
        lock (_cacheLock)
        {
            return Load().GetValueOrDefault(id);
        }
    }

    private DiscogsArtistRecord Store(DiscogsArtistRecord record)
    {
        lock (_cacheLock)
        {
            Load()[record.Id] = record;
        }

        return record;
    }

    private Dictionary<string, DiscogsArtistRecord> Load()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        _cache = new Dictionary<string, DiscogsArtistRecord>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(CachePath))
            {
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, DiscogsArtistRecord>>(File.ReadAllText(CachePath)) ?? [])
                {
                    _cache[kv.Key] = kv.Value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "Ignoring unreadable Discogs cache at {Path}", CachePath);
        }

        return _cache;
    }

    [GeneratedRegex(@"\s*\(\d+\)$")]
    private static partial Regex NumberSuffix();
}
