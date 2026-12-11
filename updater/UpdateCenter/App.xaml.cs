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
