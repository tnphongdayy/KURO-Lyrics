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
        var input = Normalize(title) + "|" + Normalize(artist) + "|" + (durationMs / 1000);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    public async Task<LyricsResult> GetAsync(string title, string artist, string album, long durationMs, CancellationToken ct)
    {
        var path = Path.Combine(_cache, CacheKey(title, artist, durationMs) + ".json");
        try
        {
            if (File.Exists(path))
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

    private static string Query(params (string key, string value)[] items) => string.Join("&", items
        .Where(p => !string.IsNullOrWhiteSpace(p.value))
        .Select(p => Uri.EscapeDataString(p.key) + "=" + Uri.EscapeDataString(p.value)));

    private async Task<LyricsResult> SearchAsync(string title, string artist, string album, long durationMs, CancellationToken ct)
    {
        string root = "https://lrclib.net/api/";
        var duration = durationMs > 0 ? Math.Round(durationMs / 1000d).ToString(CultureInfo.InvariantCulture) : "";
        var queries = new[] {
            root + "get?" + Query(("track_name", title), ("artist_name", artist), ("album_name", album), ("duration", duration)),
            root + "search?" + Query(("track_name", title), ("artist_name", artist)),
            root + "search?" + Query(("q", title + " " + artist))
        };
        bool anyResponse = false;
        foreach (var url in queries)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { anyResponse = true; continue; }
                if (!response.IsSuccessStatusCode) continue;
                anyResponse = true;
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 32 }, ct);
                var results = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.EnumerateArray().Select(x => x.Clone()).ToArray()
                    : new[] { doc.RootElement.Clone() };
                foreach (var item in results)
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string rTitle = GetText(item, "trackName");
                    string rArtist = GetText(item, "artistName");
                    if (Normalize(rTitle) != Normalize(title)) continue;
                    if (string.IsNullOrWhiteSpace(rArtist) ||
                        (Normalize(rArtist) != Normalize(artist) &&
                        !Normalize(rArtist).Contains(Normalize(artist), StringComparison.Ordinal) &&
                        !Normalize(artist).Contains(Normalize(rArtist), StringComparison.Ordinal))) continue;
                    if (item.TryGetProperty("duration", out var d) && d.TryGetDouble(out var seconds) && durationMs > 0 &&
                        Math.Abs(seconds - durationMs / 1000d) > 9) continue;
                    string raw = GetText(item, "syncedLyrics");
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var lines = ParseLrc(raw);
                    if (lines.Length > 0) return new LyricsResult { Status = "OK", Source = "LRCLIB", Lines = lines };
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (HttpRequestException) { /* Try next source. */ }
            catch (JsonException) { /* Don't consume invalid response. */ }
            catch (IOException) { /* Transient network problem. */ }
        }
        return new LyricsResult { Status = anyResponse ? "NOT_FOUND" : "ERROR", Source = "LRCLIB" };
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
