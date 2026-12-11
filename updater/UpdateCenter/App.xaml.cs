using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Kuro.UpdateCenter;

public partial class App : Application
{
    private Mutex? _mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var core = new UpdateCore();
                if (string.IsNullOrWhiteSpace(core.State.Repo)) throw new InvalidOperationException("Missing repository.");
                var window = new MainWindow();
                window.Measure(new Size(980, 710));
                window.Arrange(new Rect(0, 0, 980, 710));
                window.UpdateLayout();
                if (window.FindName("Petals") is not PetalField petals ||
                    window.FindName("MotionToggle") is not System.Windows.Controls.CheckBox ||
                    window.FindName("LogoRings") is not System.Windows.Shapes.Path ||
                    window.FindName("DownloadProgressBar") is not System.Windows.Controls.ProgressBar progress)
                    throw new InvalidOperationException("Monochrome visual tree missing required controls.");
                if (petals.IsHitTestVisible) throw new InvalidOperationException("Decorative petals must not intercept controls.");
                progress.ApplyTemplate();
                progress.Tag = "Busy";
                progress.Value = 60;
                progress.UpdateLayout();
                progress.Tag = null;
                petals.SetMotion(false);
                window.Close();
                Shutdown(0);
            }
            catch { Shutdown(1); }
            return;
        }
        try
        {
            if (Bootstrap.CopyAndLaunchStable(e.Args))
            {
                Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Không thể thiết lập ứng dụng cố định: " + ex.Message +
                "\nKURO Update Center sẽ chạy từ vị trí hiện tại.", "KURO Update Center",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        var created = false;
        _mutex = new Mutex(true, @"Local\KURO-UpdateCenter-V2", out created);
        if (!created)
        {
            MessageBox.Show("KURO Update Center đang mở.", "KURO Update Center",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
