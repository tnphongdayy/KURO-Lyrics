using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Controls.Primitives;

namespace Kuro.UpdateCenter;

public partial class MainWindow : Window
{
    private readonly UpdateCore _core = new();
    private ReleaseInfo? _latest;
    private CancellationTokenSource? _cancellation;
    private bool _busy;
    private bool _installCritical;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute,
        ref int value, int size);

    public MainWindow(bool autoCheck = true)
    {
        InitializeComponent();
        MotionToggle.IsChecked = ReadMotionPreference();
        Loaded += (_, _) => { ApplyMotion(); RevealWindow(); };
        StateChanged += (_, _) => ApplyMotion();
        IsVisibleChanged += (_, _) => ApplyMotion();
        _core.Logged += OnLog;
        SourceInitialized += (_, _) =>
        {
            try
            {
                var dark = 1;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20,
                    ref dark, sizeof(int));
            }
            catch { }
        };
        RefreshInstalled();
        if (autoCheck) Loaded += async (_, _) => await CheckAsync(auto: true);
        Closing += OnClosing;
    }

    private bool MotionAllowed => MotionToggle.IsChecked == true &&
        IsVisible && WindowState != WindowState.Minimized;
    private static string MotionPreferencePath => Path.Combine(UpdateCore.AppFolder, "motion.txt");

    private static bool ReadMotionPreference()
    {
        try { return File.Exists(MotionPreferencePath)
                ? File.ReadAllText(MotionPreferencePath).Trim() != "0"
                : SystemParameters.ClientAreaAnimation; }
        catch { return SystemParameters.ClientAreaAnimation; }
    }

    private void MotionToggle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(UpdateCore.AppFolder);
            File.WriteAllText(MotionPreferencePath, MotionToggle.IsChecked == true ? "1" : "0");
        }
        catch { }
        ApplyMotion();
    }

    private void ApplyMotion()
    {
        if (Petals is null || LogoRings is null || MotionToggle is null) return;
        var active = MotionAllowed;
        Petals.SetMotion(active);
        if (MotionStatusText is not null) MotionStatusText.Text = active ? "Đang chuyển động" : MotionToggle.IsChecked == true ? "Tạm dừng" : "Đã tắt";
        DownloadProgressBar.Tag = active && _busy ? "Busy" : null;
        LogoRings.BeginAnimation(OpacityProperty, null);
        LogoRings.Opacity = 1;
        var rotation = new RotateTransform(0);
        LogoRings.RenderTransform = rotation;
        if (active) rotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(-4, 4, new Duration(TimeSpan.FromSeconds(3.5)))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        if (active)
            LogoRings.BeginAnimation(OpacityProperty, new DoubleAnimation(0.74, 1.0,
                new Duration(TimeSpan.FromSeconds(2.8)))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        if (!active)
            DownloadProgressBar.BeginAnimation(RangeBase.ValueProperty, null);
    }

    private void RevealWindow()
    {
        if (!MotionAllowed || Content is not FrameworkElement root) return;
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0,
            new Duration(TimeSpan.FromMilliseconds(330)))
        { FillBehavior = FillBehavior.Stop,
          EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void SetProgress(double value)
    {
        var target = Math.Clamp(value, 0, 100);
        var current = DownloadProgressBar.Value;
        DownloadProgressBar.BeginAnimation(RangeBase.ValueProperty, null);
        DownloadProgressBar.Value = target;
        if (MotionAllowed && target >= current && target - current > 0.01)
            DownloadProgressBar.BeginAnimation(RangeBase.ValueProperty,
                new DoubleAnimation(current, target, new Duration(TimeSpan.FromMilliseconds(220)))
                { FillBehavior = FillBehavior.Stop,
                  EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } },
                HandoffBehavior.SnapshotAndReplace);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_installCritical)
        {
            MessageBox.Show("KURO đang áp dụng bản cập nhật. Không đóng ứng dụng trong bước này.",
                "KURO Update Center", MessageBoxButton.OK, MessageBoxImage.Information);
            e.Cancel = true;
            return;
        }
        if (_busy) _cancellation?.Cancel();
        _core.Dispose();
    }

    private void OnLog(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLog(message));
            return;
        }
        FooterText.Text = message;
        if (_installCritical && _busy)
        {
            TransferText.Text = message;
        }
    }

    private void RefreshInstalled()
    {
        InstalledTextSidebar.Text = string.IsNullOrWhiteSpace(_core.State.InstalledVersion)
            ? "Chưa quản lý" : _core.State.InstalledVersion;
        SourceText.Text = _core.State.Repo;
        RollbackButton.IsEnabled = !_busy && _core.CanRollback;
        InstallButton.IsEnabled = !_busy && _latest is not null;
        if (_latest is not null)
        {
            var same = string.Equals(_core.State.InstalledVersion, _latest.Tag,
                StringComparison.OrdinalIgnoreCase);
            InstallButton.Content = same ? "↻  Cài lại" : "↓  Tải và cập nhật";
        }
    }

    private static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            (uri.Host != "github.com" && uri.Host != "api.github.com"))
            return;
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task> job)
    {
        if (_busy) return;
        _busy = true;
        ApplyMotion();
        _installCritical = false;
        _cancellation = new CancellationTokenSource();
        CheckButton.IsEnabled = false;
        InstallButton.IsEnabled = false;
        LocalZipButton.IsEnabled = false;
        RollbackButton.IsEnabled = false;
        SelfUpdateButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        try
        {
            await job(_cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Đã hủy thao tác. Dữ liệu tải dở được giữ để tiếp tục lần sau.";
            TransferText.Text = "Đã tạm dừng";
            _core.Log("Người dùng đã hủy thao tác tải/kiểm tra.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Thao tác chưa hoàn tất";
            TransferText.Text = ex.Message;
            _core.Log("LỖI: " + ex);
            MessageBox.Show(ex.Message + "\n\nCó thể mở Nhật ký để xem chi tiết.",
                "KURO Update Center", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _installCritical = false;
            _busy = false;
            ApplyMotion();
            _cancellation?.Dispose();
            _cancellation = null;
            CheckButton.IsEnabled = true;
            LocalZipButton.IsEnabled = true;
            SelfUpdateButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            RefreshInstalled();
        }
    }

    private IProgress<TransferProgress> NewProgress()
    {
        return new Progress<TransferProgress>(p =>
        {
            SetProgress(p.Percent);
            PercentText.Text = Math.Round(Math.Clamp(p.Percent, 0, 100)).ToString("0") + "%";
            StatusText.Text = p.Message;
            TransferText.Text = p.Detail;
            _installCritical = !p.CancelAllowed;
            CancelButton.IsEnabled = p.CancelAllowed;
        });
    }

    private async Task CheckAsync(bool auto = false)
    {
        await RunOperationAsync(async ct =>
        {
            StatusText.Text = "Đang kết nối GitHub…";
            TransferText.Text = "Kiểm tra bản phát hành mới nhất";
            var release = await _core.GetLatestReleaseAsync(ct);
            _latest = release;
            ReleaseVersionText.Text = release.Tag;
            ReleaseNameText.Text = release.Name;
            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(release.Notes)
                ? "Bản phát hành chưa có ghi chú thay đổi."
                : release.Notes.Length > 3500 ? release.Notes[..3500] + "…" : release.Notes;
            ReleaseDateText.Text = release.Published?.ToLocalTime().ToString("dd/MM/yyyy") ?? "GitHub";
            FileSizeText.Text = UpdateCore.FriendlySize(release.Zip.Size);
            if (string.Equals(_core.State.InstalledVersion, release.Tag, StringComparison.OrdinalIgnoreCase))
            {
                StatusText.Text = "Đã cài phiên bản mới nhất.";
                TransferText.Text = release.Tag;
                SetProgress(100);
                PercentText.Text = "100%";
            }
            else
            {
                StatusText.Text = "Đã tìm thấy bản " + release.Tag;
                TransferText.Text = "Có thể tải và cập nhật ngay trong ứng dụng.";
                SetProgress(0);
                PercentText.Text = "0%";
            }
            _core.Log("Release mới nhất: " + release.Tag);
        });
    }

    private async void CheckButton_Click(object sender, RoutedEventArgs e) => await CheckAsync();

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_latest is null) return;
        var beta = _latest.Tag.Contains("beta", StringComparison.OrdinalIgnoreCase);
        var message = "Cài " + _latest.Tag + " từ repository\n" + _core.State.Repo +
            "\n\nSHA-256 của gói sẽ được kiểm tra trước khi chạy bộ cài." +
            "\nỨng dụng có thể tạm dừng KURO Native Host để thay file." +
            (beta ? "\n\n⚠ Đây là phiên bản thử nghiệm (Beta)." : "") +
            "\n\nTiếp tục?";
        if (MessageBox.Show(message, "Xác nhận cập nhật", MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunOperationAsync(async ct =>
        {
            await _core.InstallReleaseAsync(_latest, NewProgress(), ct);
            RefreshInstalled();
            MessageBox.Show("Đã cập nhật KURO " + _latest.Tag +
                ".\nNếu Rainmeter chưa đổi, Refresh Pure.ini và Player.ini.",
                "KURO Update Center", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void LocalZipButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Chọn gói cập nhật KURO (.zip)",
            Filter = "Gói cập nhật KURO (*.zip)|*.zip",
            CheckFileExists = true,
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (picker.ShowDialog(this) != true) return;
        if (MessageBox.Show("Cài gói ZIP này? Chỉ chọn bản tải từ nguồn tin cậy.\n\n" + picker.FileName,
                "KURO Update Center", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        await RunOperationAsync(async ct =>
        {
            await _core.InstallZipAsync(picker.FileName, null,
                Path.GetFileNameWithoutExtension(picker.FileName), NewProgress(), ct);
            MessageBox.Show("Cài đặt ZIP thành công.", "KURO Update Center",
                MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void RollbackButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_core.CanRollback)
        {
            MessageBox.Show("Chưa có gói đã cài qua Updater để hoàn tác.", "KURO Update Center");
            return;
        }
        if (MessageBox.Show("Khôi phục KURO bằng bản sao lưu gốc?\n\nNếu đang dùng Native, Host có thể được dừng trong quá trình này.",
                "Hoàn tác", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        await RunOperationAsync(async _ => await _core.RollbackAsync(NewProgress()));
    }

    private void OpenRepoButton_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl(_latest?.PageUrl ?? "https://github.com/" + _core.State.Repo + "/releases");
    }

    private void LogButton_Click(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(_core.LogPath)!;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = true,
            ArgumentList = { folder }
        });
    }

    private async void SelfUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync(async ct =>
        {
            var release = _latest ?? await _core.GetLatestReleaseAsync(ct);
            if (release.Updater is null)
            {
                MessageBox.Show("Release hiện tại chưa cung cấp bản cập nhật ứng dụng KURO Update Center.",
                    "KURO Update Center", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
                throw new IOException("Không xác định được file Updater đang chạy.");
            var localSha = await UpdateCore.Sha256Async(currentExe, ct);
            var expected = release.Updater.Digest[7..].ToLowerInvariant();
            if (string.Equals(localSha, expected, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("KURO Update Center đã là phiên bản mới nhất.", "KURO Update Center");
                return;
            }
            if (MessageBox.Show("GitHub có bản KURO Update Center mới.\nCập nhật ứng dụng và mở lại?",
                    "Cập nhật trình Updater", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var exe = await _core.DownloadAsync(release.Updater, NewProgress(), ct);
            Bootstrap.ReplaceSelfAfterExit(exe);
            Application.Current.Shutdown();
        });
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_installCritical) _cancellation?.Cancel();
    }
}
