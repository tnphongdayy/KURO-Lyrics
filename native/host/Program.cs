using System.Security.Principal;
using Windows.Media.Control;
using Windows.Media;
using Windows.Storage.Streams;

namespace Kuro.NativeHost;

internal static class Program
{
    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        var store = new SnapshotStore();
        if (args.Contains("--status"))
        {
            Console.WriteLine(Path.Combine(store.DataDirectory, "native-current.json"));
            return 0;
        }
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        using var mutex = new Mutex(true, "Local\\KURO-Native-v4-" + sid, out var newOwner);
        if (!newOwner) return 0;
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try { await new NativeLoop(store).RunAsync(cancel.Token); return 0; }
        catch (OperationCanceledException) { return 0; }
        catch (Exception ex) { store.Log("FATAL " + ex.GetType().Name); return 1; }
        finally { mutex.ReleaseMutex(); }
    }
}

internal sealed class NativeLoop
{
    private readonly SnapshotStore _store;
    private readonly LyricsClient _lyrics;
    private string _currentKey = "";
    private bool _refreshLyrics;
    private LyricsResult _result = new() { Status = "WAITING" };
    private Task<LyricsResult>? _pending;
    private CancellationTokenSource? _pendingCancellation;
    private string _coverPath = "";
    private string _title = "", _artist = "", _album = "";
    private DateTimeOffset _propsAt = DateTimeOffset.MinValue;
    private GlobalSystemMediaTransportControlsSessionMediaProperties? _props;

    internal NativeLoop(SnapshotStore store) { _store = store; _lyrics = new LyricsClient(store); }

    private static GlobalSystemMediaTransportControlsSession? GetSpotify(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        // Match the application that owns the session, not the generic current music session.
        return manager.GetSessions().FirstOrDefault(s =>
            s.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
    }

    private async Task ApplyCommandAsync(GlobalSystemMediaTransportControlsSession? session)
    {
        var command = _store.ReadCommand();
        if (command is null || session is null) return;
        try
        {
            switch (command.Value.command)
            {
                case "PlayPause": await session.TryTogglePlayPauseAsync(); break;
                case "Next": await session.TrySkipNextAsync(); break;
                case "Previous": await session.TrySkipPreviousAsync(); break;
                case "RefreshLyrics": _refreshLyrics = true; break;
                case "Seek":
                    if (command.Value.argument is >= 0 and <= 100)
                    {
                        var time = session.GetTimelineProperties();
                        var span = time.EndTime - time.StartTime;
                        var ticks = time.StartTime.Ticks + (long)(span.Ticks * (command.Value.argument / 100));
                        await session.TryChangePlaybackPositionAsync(ticks);
                    }
                    break;
            }
        }
        catch (Exception ex) { _store.Log("CONTROL " + ex.GetType().Name); }
    }

    private async Task<string> ReadCoverAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        try
        {
            if (props.Thumbnail is null) return "";
            using var input = await props.Thumbnail.OpenReadAsync();
            if (input.Size is 0 or > 3_000_000) return "";
            using var reader = new DataReader(input.GetInputStreamAt(0));
            uint requested = (uint)input.Size;
            var actual = await reader.LoadAsync(requested);
            if (actual != requested) return "";
            var data = new byte[(int)actual];
            reader.ReadBytes(data);
            // Image formats are supplied by the Windows media session; validate magic.
            bool png = data.Length > 8 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 });
            bool jpg = data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
            if (!png && !jpg) return "";
            var path = Path.Combine(_store.DataDirectory, "native-cover" + (png ? ".png" : ".jpg"));
            var temp = path + ".tmp";
            await File.WriteAllBytesAsync(temp, data);
            File.Move(temp, path, true);
            return path;
        }
        catch (Exception ex) { _store.Log("COVER " + ex.GetType().Name); return ""; }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        _store.Log("STARTED Native Windows Media Session v4 beta");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (manager is null) manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var session = GetSpotify(manager);
                await ApplyCommandAsync(session);
                if (session is null)
                {
                    ClearTrack();
                    _store.Write(new MediaSnapshot { Status = "WAITING" });
                    await Task.Delay(650, ct);
                    continue;
                }

                var now = DateTimeOffset.UtcNow;
                if (_props is null || now - _propsAt > TimeSpan.FromMilliseconds(850))
                {
                    _props = await session.TryGetMediaPropertiesAsync();
                    _propsAt = now;
                }
                if (_props is null) { await Task.Delay(400, ct); continue; }
                _title = _props.Title?.Trim() ?? "";
                _artist = _props.Artist?.Trim() ?? "";
                _album = _props.AlbumTitle?.Trim() ?? "";
                var timeline = session.GetTimelineProperties();
                var playback = session.GetPlaybackInfo();
                var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var paused = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
                var durationMs = Math.Max(0, (long)(timeline.EndTime - timeline.StartTime).TotalMilliseconds);
                var positionMs = Math.Max(0, (long)timeline.Position.TotalMilliseconds);
                if (playing && timeline.LastUpdatedTime > DateTimeOffset.MinValue)
                    positionMs += Math.Max(0, (long)(now - timeline.LastUpdatedTime).TotalMilliseconds);
                if (durationMs > 0) positionMs = Math.Min(positionMs, durationMs);

                var key = _artist + "\u001f" + _title + "\u001f" + durationMs.ToString();
                if (key != _currentKey || _refreshLyrics)
                {
                    bool forceRefresh = _refreshLyrics;
                    _refreshLyrics = false;
                    _pendingCancellation?.Cancel();
                    _pendingCancellation?.Dispose();
                    _pendingCancellation = new CancellationTokenSource();
                    _currentKey = key;
                    _result = new LyricsResult { Status = "LOADING" };
                    _coverPath = await ReadCoverAsync(_props);
                    if (!string.IsNullOrWhiteSpace(_title) && !string.IsNullOrWhiteSpace(_artist))
                        _pending = _lyrics.GetAsync(_title, _artist, _album, durationMs, _pendingCancellation.Token, forceRefresh);
                    else _pending = null;
                }

                if (_pending is { IsCompleted: true })
                {
                    try { _result = await _pending; }
                    catch (OperationCanceledException) { /* A new song will take over. */ }
                    catch (Exception ex) { _store.Log("LYRICS " + ex.GetType().Name); _result = new LyricsResult { Status = "ERROR" }; }
                    _pending = null;
                }
                var snap = new MediaSnapshot
                {
                    SourceAppId = session.SourceAppUserModelId,
                    Title = _title, Artist = _artist, Album = _album,
                    DurationMs = durationMs, PositionMs = positionMs,
                    State = playing ? 1 : paused ? 2 : 0,
                    Cover = _coverPath,
                    Status = _result.Status,
                    LyricsSource = _result.Source,
                    Lines = _result.Lines
                };
                _store.Write(snap);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _store.Log("SESSION " + ex.GetType().Name);
                // Handle audio service or session manager restarting.
                manager = null;
                _props = null;
                _propsAt = DateTimeOffset.MinValue;
                _store.Write(new MediaSnapshot { Status = "ERROR" });
                await Task.Delay(1500, ct);
            }
            await Task.Delay(320, ct);
        }
    }

    private void ClearTrack()
    {
        _pendingCancellation?.Cancel();
        _pendingCancellation?.Dispose();
        _pendingCancellation = null;
        _pending = null;
        _currentKey = "";
        _props = null;
        _result = new LyricsResult { Status = "WAITING" };
        _coverPath = "";
        _title = _artist = _album = "";
    }
}
