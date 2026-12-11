using System.Text.Json.Serialization;

namespace Kuro.NativeHost;

internal sealed class LyricLine
{
    [JsonPropertyName("ms")] public long Ms { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

internal sealed class LyricsResult
{
    public string Status { get; set; } = "LOADING";
    public string Source { get; set; } = "";
    public LyricLine[] Lines { get; set; } = [];
}

internal sealed class MediaSnapshot
{
    [JsonPropertyName("provider")] public string Provider { get; set; } = "windows-media-session";
    [JsonPropertyName("sourceAppId")] public string SourceAppId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("artist")] public string Artist { get; set; } = "";
    [JsonPropertyName("album")] public string Album { get; set; } = "";
    [JsonPropertyName("positionMs")] public long PositionMs { get; set; }
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
    [JsonPropertyName("state")] public int State { get; set; }
    [JsonPropertyName("cover")] public string Cover { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "WAITING";
    [JsonPropertyName("lyricsSource")] public string LyricsSource { get; set; } = "";
    [JsonPropertyName("lines")] public LyricLine[] Lines { get; set; } = [];
    [JsonPropertyName("received")] public string Received { get; set; } = "";
    [JsonPropertyName("epoch")] public long Epoch { get; set; }
}
