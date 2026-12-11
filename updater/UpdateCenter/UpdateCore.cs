using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kuro.UpdateCenter;

public sealed class UpdaterState
{
    public string Repo { get; set; } = "tnphongdayy/KURO-Lyrics";
    public string InstalledVersion { get; set; } = "";
    public string InstalledPackageDir { get; set; } = "";
    public string InstalledSha { get; set; } = "";
}
public sealed record ReleaseAsset(string Name, string Url, string Digest, long Size);
public sealed record ReleaseInfo(string Tag, string Name, string Notes, DateTimeOffset? Published,
    ReleaseAsset Zip, ReleaseAsset? Updater, string PageUrl);
public sealed record TransferProgress(double Percent, string Message, string Detail, bool CancelAllowed = true);

public sealed class UpdateCore : IDisposable
{
    private const long MaxZipBytes = 256L * 1024 * 1024;
    private const long MaxExpandedBytes = 512L * 1024 * 1024;
    private const int MaxEntries = 1500;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly Regex HashLine = new(@"^([a-fA-F0-9]{64})  (.+)$", RegexOptions.Compiled);
    private static readonly Regex RepoPattern = new(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
    private static readonly Regex DigestPattern = new(@"^sha256:([a-fA-F0-9]{64})$", RegexOptions.Compiled);
    private static readonly Regex ZipPattern = new(@"^KURO_.+\.zip$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KURO-Lyrics", "Updater");
    public static readonly string AppFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KURO-Lyrics", "UpdateCenter");
    private readonly string _downloadFolder = Path.Combine(DataFolder, "VerifiedDownloads");
    private readonly string _packageFolder = Path.Combine(DataFolder, "Packages");
    private readonly string _statePath = Path.Combine(DataFolder, "update-center-state.json");
    private readonly string _logPath = Path.Combine(DataFolder, "update-center.log");

    public UpdaterState State { get; private set; }
    public event Action<string>? Logged;

    public UpdateCore()
    {
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(_downloadFolder);
        Directory.CreateDirectory(_packageFolder);
        _http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            MaxAutomaticRedirections = 8
        }) { Timeout = TimeSpan.FromMinutes(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("KURO-UpdateCenter/2.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        State = ReadState();
    }

    private UpdaterState ReadState()
    {
        try
        {
            if (File.Exists(_statePath))
                return JsonSerializer.Deserialize<UpdaterState>(File.ReadAllText(_statePath), _jsonOptions) ?? new();
        }
        catch (Exception ex) { Log("Không thể đọc cấu hình mới: " + ex.Message); }
        // Migrate the old one-file PowerShell updater without dropping rollback data.
        var legacy = Path.Combine(DataFolder, "settings.json");
        try
        {
            if (File.Exists(legacy))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(legacy));
                var root = doc.RootElement;
                var migrated = new UpdaterState
                {
                    Repo = ReadString(root, "repo", "tnphongdayy/KURO-Lyrics"),
                    InstalledVersion = ReadString(root, "installedVersion"),
                    InstalledPackageDir = ReadString(root, "installedPackageDir"),
                    InstalledSha = ReadString(root, "installedSha")
                };
                if (!RepoPattern.IsMatch(migrated.Repo)) migrated.Repo = "tnphongdayy/KURO-Lyrics";
                Log("Đã nhập cấu hình và dữ liệu hoàn tác từ Updater cũ.");
                return migrated;
            }
        }
        catch (Exception ex) { Log("Không thể nhập cấu hình cũ: " + ex.Message); }
        return new();
    }

    private static string ReadString(JsonElement obj, string key, string fallback = "")
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var node) &&
           node.ValueKind == JsonValueKind.String ? node.GetString() ?? fallback : fallback;

    public async Task SaveStateAsync()
    {
        await _stateLock.WaitAsync();
        try
        {
            var temp = _statePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(State, _jsonOptions),
                new UTF8Encoding(false));
            File.Move(temp, _statePath, true);
        }
        finally { _stateLock.Release(); }
    }

    public void Log(string message)
    {
        var line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                   "] " + message;
        try
        {
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 4 * 1024 * 1024)
                File.Move(_logPath, _logPath + ".old", true);
            File.AppendAllText(_logPath, line + Environment.NewLine, new UTF8Encoding(false));
        }
        catch { /* Logs must never block a successful update. */ }
        Logged?.Invoke(line);
    }

    public string LogPath => _logPath;
    public bool CanRollback => !string.IsNullOrWhiteSpace(State.InstalledPackageDir) &&
        File.Exists(Path.Combine(State.InstalledPackageDir, "Install-Visual.ps1"));

    public async Task<ReleaseInfo> GetLatestReleaseAsync(CancellationToken ct)
    {
        if (!RepoPattern.IsMatch(State.Repo) || State.Repo.Contains("..", StringComparison.Ordinal))
            throw new InvalidDataException("Nguồn GitHub phải ở dạng owner/repo.");
        var api = "https://api.github.com/repos/" + State.Repo + "/releases/latest";
        using var response = await _http.GetAsync(api, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub trả về {(int)response.StatusCode} {response.ReasonPhrase}.",
                null, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var data = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = data.RootElement;
        var assets = root.GetProperty("assets").EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
            .Select(x =>
            {
                var name = ReadString(x, "name");
                var url = ReadString(x, "browser_download_url");
                var digest = ReadString(x, "digest");
                var size = x.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long v) ? v : 0;
                return new ReleaseAsset(name, url, digest, size);
            }).ToArray();

        var zips = assets.Where(x => ZipPattern.IsMatch(x.Name)).ToArray();
        if (zips.Length != 1) throw new InvalidDataException("GitHub Release phải có đúng một gói KURO_*.zip.");
        ValidateAsset(zips[0], isZip: true);
        ReleaseAsset? updater = assets.FirstOrDefault(x =>
            string.Equals(x.Name, "KURO_UpdateCenter.exe", StringComparison.OrdinalIgnoreCase));
        if (updater is not null) ValidateAsset(updater, isZip: false);
        DateTimeOffset? when = null;
        if (root.TryGetProperty("published_at", out var published) && published.ValueKind == JsonValueKind.String &&
            published.TryGetDateTimeOffset(out var date)) when = date;
        var page = ReadString(root, "html_url");
        if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com")
            page = "https://github.com/" + State.Repo + "/releases";
        return new ReleaseInfo(ReadString(root, "tag_name"), ReadString(root, "name"),
            ReadString(root, "body"), when, zips[0], updater, page);
    }

    private void ValidateAsset(ReleaseAsset asset, bool isZip)
    {
        var match = DigestPattern.Match(asset.Digest);
        if (!match.Success) throw new InvalidDataException("Bản phát hành thiếu mã SHA-256 do GitHub cung cấp.");
        if (asset.Size <= 0 || asset.Size > (isZip ? MaxZipBytes : MaxExpandedBytes))
            throw new InvalidDataException("Dung lượng bản phát hành vượt giới hạn bảo vệ.");
        if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com" ||
            !uri.AbsolutePath.StartsWith("/" + State.Repo + "/releases/download/",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Địa chỉ tải không thuộc GitHub Release được cấu hình.");
    }

    public static string FriendlySize(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct = default)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = await SHA256.HashDataAsync(file, ct);
        return Convert.ToHexStringLower(bytes);
    }

    public async Task<string> DownloadAsync(ReleaseAsset asset, IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        ValidateAsset(asset, asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        var hex = asset.Digest[7..].ToLowerInvariant();
        var suffix = Path.GetExtension(asset.Name).ToLowerInvariant();
        var verified = Path.Combine(_downloadFolder, hex + suffix);
        var partial = verified + ".part";
        if (File.Exists(verified))
        {
            progress?.Report(new(70, "Đang kiểm tra gói đã tải trước đó…", FriendlySize(new FileInfo(verified).Length)));
            if (string.Equals(await Sha256Async(verified, ct), hex, StringComparison.OrdinalIgnoreCase))
            {
                Log("Dùng lại tệp đã xác minh SHA-256, không cần tải lại.");
                progress?.Report(new(75, "Đã dùng lại bản tải hợp lệ", "SHA-256 verified"));
                return verified;
            }
            File.Delete(verified);
        }
        if (File.Exists(partial) && new FileInfo(partial).Length > asset.Size)
            File.Delete(partial);
        var existing = File.Exists(partial) ? new FileInfo(partial).Length : 0L;
        bool retryFull = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var req = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            if (existing > 0 && !retryFull) req.Headers.Range = new RangeHeaderValue(existing, null);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
            {
                if (string.Equals(await Sha256Async(partial, ct), hex, StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(partial, verified, true);
                    return verified;
                }
                File.Delete(partial);
                existing = 0;
                retryFull = true;
                continue;
            }
            resp.EnsureSuccessStatusCode();
            var resumed = resp.StatusCode == HttpStatusCode.PartialContent && existing > 0 && !retryFull;
            if (resumed && resp.Content.Headers.ContentRange?.From != existing)
                throw new InvalidDataException("Máy chủ trả về vị trí nối tiếp tải không khớp.");
            var position = resumed ? existing : 0;
            var total = resumed ? existing + (resp.Content.Headers.ContentLength ?? asset.Size - existing)
                : resp.Content.Headers.ContentLength ?? asset.Size;
            if (total > MaxZipBytes && suffix == ".zip")
                throw new InvalidDataException("Tệp tải vượt giới hạn dung lượng.");
            var sw = Stopwatch.StartNew();
            long lastBytes = position;
            long lastTick = 0;
            await using (var target = new FileStream(partial, resumed ? FileMode.Append : FileMode.Create,
                FileAccess.Write, FileShare.None, 128 * 1024, true))
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            {
                var buffer = new byte[128 * 1024];
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    position += n;
                    if (position > (suffix == ".zip" ? MaxZipBytes : MaxExpandedBytes))
                        throw new InvalidDataException("Tệp tải vượt giới hạn bảo vệ.");
                    await target.WriteAsync(buffer.AsMemory(0, n), ct);
                    if (sw.ElapsedMilliseconds - lastTick > 180)
                    {
                        var rate = (position - lastBytes) / Math.Max(0.001, (sw.ElapsedMilliseconds - lastTick) / 1000.0);
                        lastBytes = position;
                        lastTick = sw.ElapsedMilliseconds;
                        progress?.Report(new(5 + Math.Min(63, position * 63.0 / Math.Max(1, total)),
                            "Đang tải " + asset.Name,
                            $"{FriendlySize(position)} / {FriendlySize(total)}  ·  {FriendlySize((long)rate)}/s"));
                    }
                }
                await target.FlushAsync(ct);
            }
            break;
        }
        progress?.Report(new(70, "Đang xác minh SHA-256…", "Bảo vệ tính toàn vẹn gói cập nhật"));
        if (!string.Equals(await Sha256Async(partial, ct), hex, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(partial);
            throw new InvalidDataException("SHA-256 không khớp với GitHub. Gói tải đã bị loại bỏ.");
        }
        File.Move(partial, verified, true);
        progress?.Report(new(76, "Tải thành công", "Đã xác minh SHA-256"));
        Log("Đã tải và xác minh SHA-256: " + asset.Name);
        return verified;
    }

    public async Task InstallReleaseAsync(ReleaseInfo release, IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        var zip = await DownloadAsync(release.Zip, progress, ct);
        await InstallZipAsync(zip, release.Zip.Digest[7..], release.Tag, progress, ct);
    }

    public async Task InstallZipAsync(string zip, string? expectedHash, string version,
        IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        if (!File.Exists(zip)) throw new FileNotFoundException("Không tìm thấy tệp ZIP", zip);
        var zipSize = new FileInfo(zip).Length;
        if (zipSize <= 0 || zipSize > MaxZipBytes) throw new InvalidDataException("Dung lượng ZIP không hợp lệ.");
        progress?.Report(new(77, "Đang kiểm tra tệp cập nhật…", "SHA-256"));
        var hash = await Sha256Async(zip, ct);
        if (!string.IsNullOrWhiteSpace(expectedHash) &&
            !string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 gói cập nhật không khớp GitHub Release.");

        var stage = Path.Combine(_packageFolder,
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
            Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stage);
        try
        {
            await Task.Run(() => ExtractZip(zip, stage, ct), ct);
            progress?.Report(new(86, "Đang xác minh các tệp bên trong…", "Kiểm tra manifest"));
            var root = FindPackageRoot(stage);
            await VerifyManifestAsync(root, ct);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new(93, "Đang cài đặt KURO…", "Không đóng ứng dụng trong bước này", false));
            Log("Đang gọi bộ cài đã xác minh: " + root);
            var exit = await RunPowerShellAsync(Path.Combine(root, "Install-Visual.ps1"), "Apply");
            if (exit != 0) throw new InvalidOperationException(
                $"Bộ cài KURO trả về mã lỗi {exit}. Xem nhật ký để biết bước cài bị lỗi.");
            State.InstalledVersion = version;
            State.InstalledPackageDir = root;
            State.InstalledSha = hash;
            await SaveStateAsync();
            PrunePackages();
            PruneDownloads();
            progress?.Report(new(100, "KURO đã cập nhật thành công!", "Có thể mở Spotify như bình thường", false));
            Log("Cài thành công: " + version);
        }
        catch
        {
            Log("Bản cập nhật thất bại; giữ nguyên thư mục staging: " + stage);
            throw;
        }
    }

    private static void ValidateZipPath(string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName) || entryName.StartsWith('/') ||
            entryName.StartsWith('\\') || entryName.Contains('\\') || entryName.Contains(':') ||
            entryName.Contains('\0'))
            throw new InvalidDataException("ZIP chứa đường dẫn không an toàn.");
        foreach (var part in entryName.Split('/'))
        {
            if (part is "." or ".." || part.TrimEnd(' ', '.') != part ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("ZIP có đường dẫn không được phép.");
        }
    }

    public static void ExtractZip(string zipPath, string destination, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("ZIP có quá nhiều tệp.");
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long sum = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = entry.FullName;
            ValidateZipPath(name);
            var rel = name.Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(destination, rel));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP cố thoát khỏi thư mục giải nén.");
            if (!names.Add(dest)) throw new InvalidDataException("ZIP có đường dẫn trùng.");
            var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixType == 0xA000) throw new InvalidDataException("Không cho phép symbolic link trong ZIP.");
            sum += entry.Length;
            if (sum > MaxExpandedBytes) throw new InvalidDataException("ZIP vượt giới hạn giải nén.");
            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var input = entry.Open();
            using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write);
            input.CopyTo(output);
        }
    }

    public static string FindPackageRoot(string stage)
    {
        var candidates = Directory.EnumerateFiles(stage, "Install-Visual.ps1",
            SearchOption.AllDirectories).Where(p =>
            File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "skin", "Pure.ini")) &&
            File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "skin", "@Resources", "Engine.lua")))
            .ToArray();
        if (candidates.Length != 1)
            throw new InvalidDataException("Gói KURO cần một Install-Visual.ps1 và skin/Pure.ini hợp lệ.");
        return Path.GetDirectoryName(candidates[0])!;
    }

    public static async Task VerifyManifestAsync(string root, CancellationToken ct = default)
    {
        var shaPath = Path.Combine(root, "SHA256SUMS.txt");
        if (!File.Exists(shaPath)) throw new InvalidDataException("Gói ZIP thiếu SHA256SUMS.txt.");
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in await File.ReadAllLinesAsync(shaPath, ct))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var m = HashLine.Match(line);
            if (!m.Success) throw new InvalidDataException("Định dạng SHA256SUMS.txt sai.");
            var relative = m.Groups[2].Value.Replace('\\', '/');
            ValidateZipPath(relative);
            if (!all.TryAdd(relative, m.Groups[1].Value.ToLowerInvariant()))
                throw new InvalidDataException("Manifest chứa tệp trùng tên.");
        }
        if (all.Count < 8) throw new InvalidDataException("Manifest KURO thiếu dữ liệu.");
        foreach (var (relative, expected) in all)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                throw new InvalidDataException("Manifest trỏ tới tệp thiếu hoặc không hợp lệ.");
            if (!string.Equals(await Sha256Async(full, ct), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Tệp không vượt qua kiểm tra SHA-256: " + relative);
        }
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (string.Equals(path, shaPath, StringComparison.OrdinalIgnoreCase)) continue;
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!all.ContainsKey(relative))
                throw new InvalidDataException("Tệp không có trong manifest: " + relative);
        }
    }

    public async Task RollbackAsync(IProgress<TransferProgress>? progress)
    {
        if (!CanRollback) throw new InvalidOperationException("Chưa có gói cập nhật đã quản lý để hoàn tác.");
        progress?.Report(new(50, "Đang hoàn tác KURO…", "Phục hồi từ bản sao lưu", false));
        var exit = await RunPowerShellAsync(Path.Combine(State.InstalledPackageDir, "Install-Visual.ps1"), "Restore");
        if (exit != 0) throw new InvalidOperationException("Bộ hoàn tác KURO báo lỗi: " + exit);
        State.InstalledVersion = "";
        State.InstalledSha = "";
        State.InstalledPackageDir = "";
        await SaveStateAsync();
        progress?.Report(new(100, "Đã hoàn tác.", "Refresh Rainmeter để áp dụng", false));
        Log("Đã hoàn tác cấu hình KURO.");
    }

    private async Task<int> RunPowerShellAsync(string installer, string action)
    {
        if (!File.Exists(installer)) throw new FileNotFoundException("Thiếu bộ cài được xác minh", installer);
        var root = Path.GetDirectoryName(installer)!;
        // The legacy Native wrapper uses Start-Process -Wait, which can wait
        // for the long-lived NativeHost descendant. Invoke the verified Native
        // entry point itself instead of the compatibility wrapper.
        var nativeScript = Path.Combine(root,
            action == "Restore" ? "Restore-Native.ps1" : "Install-Native.ps1");
        var native = File.Exists(nativeScript) &&
            File.Exists(Path.Combine(root, "NativeHost", "Kuro.NativeHost.exe")) &&
            File.Exists(Path.Combine(root, "Rainmeter", "NativeAdapter.lua"));
        var target = native ? nativeScript : installer;
        var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var p = new ProcessStartInfo
        {
            FileName = ps, WorkingDirectory = root,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        p.ArgumentList.Add("-NoProfile");
        p.ArgumentList.Add("-STA");
        p.ArgumentList.Add("-ExecutionPolicy");
        p.ArgumentList.Add("RemoteSigned");
        p.ArgumentList.Add("-File");
        p.ArgumentList.Add(target);
        if (!native)
        {
            p.ArgumentList.Add("-Action");
            p.ArgumentList.Add(action);
        }
        else if (action == "Apply")
        {
            // Reuse the installed Native skin, avoiding an unnecessary modal
            // file picker when multiple KURO skins are present.
            var stateFile = Path.Combine(Path.GetDirectoryName(DataFolder)!, "Native", "install-state.json");
            try
            {
                if (File.Exists(stateFile))
                {
                    using var stateDoc = JsonDocument.Parse(File.ReadAllText(stateFile));
                    var skin = ReadString(stateDoc.RootElement, "skin");
                    if (Path.IsPathFullyQualified(skin) &&
                        File.Exists(Path.Combine(skin, "Pure.ini")) &&
                        File.Exists(Path.Combine(skin, "@Resources", "Profile.lua")))
                    {
                        p.ArgumentList.Add("-SkinPath");
                        p.ArgumentList.Add(skin);
                    }
                }
            }
            catch (Exception ex) { Log("Không thể đọc vị trí skin đã cài: " + ex.Message); }
        }

        // Wait ONLY for the direct installer PID. WaitForExitAsync and the
        // parameterless WaitForExit may additionally await redirected pipe EOF,
        // which a running descendant can keep open indefinitely.
        var stdoutDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var process = new Process { StartInfo = p };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) stdoutDone.TrySetResult(true);
            else if (!string.IsNullOrWhiteSpace(e.Data)) Log("[cài đặt] " + e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) stderrDone.TrySetResult(true);
            else if (!string.IsNullOrWhiteSpace(e.Data)) Log("[PowerShell] " + e.Data);
        };
        if (!process.Start()) throw new IOException("Không mở được bộ cài PowerShell.");
        Log("Bộ cài PID " + process.Id + " — " + Path.GetFileName(target));
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var timer = Stopwatch.StartNew();
        long nextNotice = 15000;
        while (!process.HasExited)
        {
            await Task.Delay(250);
            if (timer.ElapsedMilliseconds >= nextNotice)
            {
                Log("Bộ cài vẫn đang chạy (" + (int)timer.Elapsed.TotalSeconds +
                    " giây). Kiểm tra cửa sổ chọn Pure.ini bằng Alt+Tab nếu cần.");
                nextNotice += 15000;
            }
        }
        var exitCode = process.ExitCode;
        // Allow final log lines a bounded opportunity to arrive, but never
        // allow a background audio host to hold the installer UI open.
        await Task.WhenAny(Task.WhenAll(stdoutDone.Task, stderrDone.Task), Task.Delay(1000));
        try { process.CancelOutputRead(); } catch (InvalidOperationException) { }
        try { process.CancelErrorRead(); } catch (InvalidOperationException) { }
        Log("Bộ cài đã thoát, mã " + exitCode + ".");
        return exitCode;
    }

    private void PrunePackages()
    {
        try
        {
            var stages = new DirectoryInfo(_packageFolder).EnumerateDirectories()
                .OrderByDescending(d => d.CreationTimeUtc).ToArray();
            var kept = 0;
            foreach (var dir in stages)
            {
                var isCurrent = State.InstalledPackageDir.StartsWith(dir.FullName + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
                if (kept < 2 || isCurrent) { kept++; continue; }
                try { dir.Delete(true); } catch { /* Retain if files are busy. */ }
            }
        }
        catch { }
    }

    private void PruneDownloads()
    {
        try
        {
            var files = new DirectoryInfo(_downloadFolder).EnumerateFiles("*.zip")
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(3);
            foreach (var file in files) { try { file.Delete(); } catch { } }
        }
        catch { }
    }

    public void Dispose()
    {
        _http.Dispose();
        _stateLock.Dispose();
    }
}
