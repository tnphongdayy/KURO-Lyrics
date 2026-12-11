using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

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
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var window = new MainWindow(autoCheck: false)
                {
                    ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000, Top = -10000
                };
                if (window.FindName("Petals") is not PetalField petals ||
                    window.FindName("MotionToggle") is not CheckBox toggle ||
                    window.FindName("InstallButton") is not Button primary ||
                    window.FindName("SelfUpdateButton") is not Button ||
                    window.FindName("DownloadProgressBar") is not ProgressBar progress)
                    throw new InvalidOperationException("Zen visual tree missing required controls.");
                if (petals.IsHitTestVisible) throw new InvalidOperationException("Petal artwork must not intercept controls.");
                toggle.IsChecked = true;
                window.Show();
                window.UpdateLayout();
                primary.IsEnabled = true;
                primary.Content = "Cai dat";
                primary.ApplyTemplate();
                if (primary.Template.FindName("ButtonLabel", primary) is not TextBlock label ||
                    label.Foreground is not SolidColorBrush foreground ||
                    foreground.Color.R > 60 || label.Text != "Cai dat")
                    throw new InvalidOperationException("Primary button foreground or text is invalid.");
                if (petals.ActualWidth < 100 || petals.ActualHeight < 90)
                    throw new InvalidOperationException("Sakura viewport is too small.");
                progress.ApplyTemplate();
                progress.Tag = "Busy";
                progress.Value = 60;
                petals.SetMotion(true);
                PumpUi(450);
                if (!petals.MotionRunning || petals.MotionFrames < 2 || petals.MotionSeconds < .1)
                    throw new InvalidOperationException("Sakura animation did not advance.");
                petals.SetMotion(false);
                var frameCount = petals.MotionFrames;
                PumpUi(160);
                if (petals.MotionRunning || petals.MotionFrames != frameCount)
                    throw new InvalidOperationException("Reduced motion did not stop animation.");
                progress.Tag = null;
                window.Close();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "KURO-Updater-self-test.log"), ex.ToString()); } catch {}
                Shutdown(1);
            }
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

    private static void PumpUi(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
