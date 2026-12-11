using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kuro.NativeHost;

internal sealed partial class LyricsClient
{
    private readonly SnapshotStore _store;
    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _cache;

    public LyricsClient(SnapshotStore store)
    {
        _store = store;
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("KURO-Lyrics/4.0 (https://github.com/tnphongdayy/KURO-Lyrics)");
        _cache = Path.Combine(store.DataDirectory, "NativeCache");
        Directory.CreateDirectory(_cache);
    }

    private static string Normalize(string input)
    {
        var raw = input.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        return new string(raw.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());
    }

    private static string CacheKey(string title, string artist, long durationMs)
    {
        var input = "search-v2|" + Normalize(title) + "|" + Normalize(artist) + "|" + (durationMs / 1000);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    public async Task<LyricsResult> GetAsync(string title, string artist, string album, long durationMs, CancellationToken ct, bool forceRefresh = false)
    {
        var path = Path.Combine(_cache, CacheKey(title, artist, durationMs) + ".json");
        try
        {
            if (!forceRefresh && File.Exists(path))
            {
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
                var cached = JsonSerializer.Deserialize<LyricsResult>(await File.ReadAllTextAsync(path, ct), JsonOptions);
                if (cached is not null && age < (cached.Status == "OK" ? TimeSpan.FromDays(14) : TimeSpan.FromHours(2))) return cached;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* Retry after malformed cache. */ }

        var result = await SearchAsync(title, artist, album, durationMs, ct);
        if (result.Status is "OK" or "NOT_FOUND")
        {
            try
            {
                var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(result, JsonOptions), ct);
                File.Move(tmp, path, true);
            }
            catch { /* Cache isn't required to play. */ }
        }
        return result;
    }

    // Spotify's Windows Media Session sometimes credits a compilation as the artist
    // while LRCLIB credits the performers. Compare exact base titles and durations,
    // then use artist and album identities to rank plausible candidates.
    private static string BaseTitle(string title)
    {
        string clean = Regex.Replace(title,
            @"\s*[\(\[]\s*(?:feat(?:uring)?|ft)\.?\s+[^\)\]]*[\)\]]",
            "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return clean.Trim();
    }

    private static string Query(params (string key, string value)[] items) => string.Join("&", items
        .Where(p => !string.IsNullOrWhiteSpace(p.value))
        .Select(p => Uri.EscapeDataString(p.key) + "=" + Uri.EscapeDataString(p.value)));

    // Exposed for the Windows CI regression test; lyrics are never accepted on
    // title similarity alone. A different artist needs an album match or an
    // exceptionally close duration (<=2.5 seconds).
    internal static int CandidateScore(
        string requestTitle, string requestArtist, string requestAlbum, long requestDurationMs,
        string foundTitle, string foundArtist, string foundAlbum, double foundDuration)
    {
        var target = Normalize(BaseTitle(requestTitle));
        if (target.Length < 2 || target != Normalize(BaseTitle(foundTitle))) return -1;
        var requestName = Normalize(requestArtist);
        var foundName = Normalize(foundArtist);
        bool artist = requestName.Length > 0 && foundName.Length > 0 &&
            (requestName == foundName || (requestName.Length >= 5 && foundName.Contains(requestName,
                StringComparison.Ordinal)) || (foundName.Length >= 5 && requestName.Contains(foundName,
                StringComparison.Ordinal)));
        var requestedAlbum = Normalize(requestAlbum);
        var candidateAlbum = Normalize(foundAlbum);
        bool album = requestedAlbum.Length >= 5 && candidateAlbum.Length >= 5 &&
            (requestedAlbum == candidateAlbum ||
             requestedAlbum.Contains(candidateAlbum, StringComparison.Ordinal) ||
             candidateAlbum.Contains(requestedAlbum, StringComparison.Ordinal));
        bool timed = requestDurationMs > 0 && foundDuration > 0;
        var delta = timed ? Math.Abs(requestDurationMs / 1000d - foundDuration) : 1000;
        // A different edit or live recording must not receive another version's timing.
        if (timed && delta > 9) return -1;
        if (!artist && !album && !(timed && delta <= 2.5)) return -1;
        int score = 100 + (artist ? 45 : 0) + (album ? 25 : 0);
        if (timed) score += (int)Math.Round(Math.Max(0, 25 - delta * 3));
        if (Normalize(requestTitle) == Normalize(foundTitle)) score += 10;
        return score;
    }

    private async Task<LyricsResult> SearchAsync(string title, string artist, string album, long durationMs, CancellationToken ct)
    {
        const string root = "https://lrclib.net/api/";
        var duration = durationMs > 0 ? Math.Round(durationMs / 1000d).ToString(CultureInfo.InvariantCulture) : "";
        var baseTitle = BaseTitle(title);
        // One exact query, one structured query, then a title-only search handles
        // "HÀO QUANG (feat...)" and compilation artists such as "ANH TRAI SAY HI".
        // Avoid repeated near-identical queries to respect LRCLIB's rate limits.
        var urls = new List<string> {
            root + "get?" + Query(("track_name", title), ("artist_name", artist),
                                   ("album_name", album), ("duration", duration)),
            root + "search?" + Query(("track_name", title), ("artist_name", artist))
        };
        if (Normalize(title) != Normalize(baseTitle))
            urls.Add(root + "search?" + Query(("track_name", baseTitle)));
        else
            urls.Add(root + "search?" + Query(("track_name", title)));
        bool anyResponse = false, sawUnsynced = false;
        int bestScore = -1;
        LyricLine[]? best = null;
        foreach (var url in urls.Distinct(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                    return new LyricsResult { Status = "RATE_LIMITED", Source = "LRCLIB" };
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    anyResponse = true;
                    continue;
                }
                if (!response.IsSuccessStatusCode) continue;
                anyResponse = true;
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 32 }, ct);
                var candidates = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.EnumerateArray().Select(x => x.Clone()).ToArray()
                    : new[] { doc.RootElement.Clone() };
                foreach (var item in candidates)
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var name = GetText(item, "trackName");
                    var performer = GetText(item, "artistName");
                    var release = GetText(item, "albumName");
                    var foundDuration = item.TryGetProperty("duration", out var d) &&
                        d.TryGetDouble(out var seconds) ? seconds : 0;
                    int score = CandidateScore(title, artist, album, durationMs,
                        name, performer, release, foundDuration);
                    if (score < 0) continue;
                    var raw = GetText(item, "syncedLyrics");
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        sawUnsynced = true;
                        continue;
                    }
                    var lines = ParseLrc(raw);
                    if (lines.Length == 0) { sawUnsynced = true; continue; }
                    if (score > bestScore)
                    {
                        best = lines;
                        bestScore = score;
                    }
                }
                if (bestScore >= 190) break;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // HttpClient's timeout is a transient failure, not a canceled track.
            }
            catch (OperationCanceledException) { throw; }
            catch (HttpRequestException) { /* Try next search. */ }
            catch (JsonException) { /* Unreadable LRCLIB response. */ }
            catch (IOException) { /* Transient network error. */ }
        }
        if (best is { Length: > 0 })
            return new LyricsResult { Status = "OK", Source = "LRCLIB", Lines = best };
        return new LyricsResult {
            Status = sawUnsynced ? "UNSYNCED" : anyResponse ? "NOT_FOUND" : "ERROR",
            Source = "LRCLIB"
        };
    }

    private static string GetText(JsonElement record, string key) => record.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
        ? p.GetString() ?? "" : "";

    private static LyricLine[] ParseLrc(string input)
    {
        var matches = new List<LyricLine>();
        foreach (var row in input.Split('\n'))
        {
            var groups = Timestamp().Matches(row);
            if (groups.Count == 0) continue;
            var text = Timestamp().Replace(row.TrimEnd('\r'), "").Trim();
            foreach (Match match in groups)
            {
                if (!long.TryParse(match.Groups[1].Value, out var mins) ||
                    !double.TryParse(match.Groups[2].Value.Replace(',', '.'), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var secs) || secs >= 60) continue;
                long millis = (long)(mins * 60_000 + secs * 1000);
                if (millis >= 0 && millis <= 86_400_000 && text.Length <= 4096)
                    matches.Add(new LyricLine { Ms = millis, Text = text });
            }
        }
        return matches.OrderBy(x => x.Ms).Take(3000).ToArray();
    }

    [GeneratedRegex(@"\[(\d+):(\d+(?:[.,]\d+)?)\]", RegexOptions.Compiled)]
    private static partial Regex Timestamp();
}
