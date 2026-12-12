using System.Text;
using System.Text.Json;

namespace Kuro.NativeHost;

internal sealed class SnapshotStore
{
    private readonly string _directory;
    private readonly string _snapshotPath;
    private readonly string _commandPath;
    private readonly string _logPath;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public SnapshotStore()
    {
        _directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KURO-Lyrics");
        Directory.CreateDirectory(_directory);
        _snapshotPath = Path.Combine(_directory, "native-current.json");
        _commandPath = Path.Combine(_directory, "native-command.txt");
        _logPath = Path.Combine(_directory, "native.log");
    }

    public string DataDirectory => _directory;
    public string CoverPath => Path.Combine(_directory, "native-cover.bin");

    public void Write(MediaSnapshot state)
    {
        state.Received = DateTimeOffset.UtcNow.ToString("O");
        state.Epoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var temp = Path.Combine(_directory, "native-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(_snapshotPath)) File.Move(temp, _snapshotPath, true);
            else File.Move(temp, _snapshotPath);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    public (string command, double argument)? ReadCommand()
    {
        if (!File.Exists(_commandPath)) return null;
        var claim = _commandPath + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.Move(_commandPath, claim);
            var text = File.ReadAllText(claim, Encoding.UTF8).Trim();
            var parts = text.Split('|', 2);
            var command = parts[0].Trim();
            double.TryParse(parts.Length > 1 ? parts[1] : "0", System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n);
            return (command, n);
        }
        catch (IOException) { return null; }
        finally { try { if (File.Exists(claim)) File.Delete(claim); } catch { } }
    }

    public void Log(string text)
    {
        try
        {
            var message = text.Replace('\r', ' ').Replace('\n', ' ');
            if (message.Length > 240) message = message[..240];
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 80_000) File.WriteAllText(_logPath, "", Encoding.UTF8);
            File.AppendAllText(_logPath, DateTimeOffset.UtcNow.ToString("O") + " " + message + "\n", Encoding.UTF8);
        }
        catch { /* Logs are best effort. */ }
    }
}
