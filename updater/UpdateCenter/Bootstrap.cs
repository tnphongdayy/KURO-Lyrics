using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Kuro.UpdateCenter;

public static class Bootstrap
{
    private static string InstalledExe => Path.Combine(UpdateCore.AppFolder, "KURO_UpdateCenter.exe");
    private static readonly string DesktopShortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "KURO Updater.lnk");

    public static bool CopyAndLaunchStable(string[] args)
    {
        var running = Environment.ProcessPath ?? "";
        if (string.IsNullOrWhiteSpace(running) ||
            !running.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(running), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        var portable = args.Contains("--portable", StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(UpdateCore.AppFolder);
        var isStable = string.Equals(Path.GetFullPath(running), Path.GetFullPath(InstalledExe),
            StringComparison.OrdinalIgnoreCase);
        if (portable) return false;
        if (!isStable)
        {
            // Install once to a durable location. Every update to KURO itself uses
            // this same permanent shortcut; no new updater file is required.
            var copy = true;
            if (File.Exists(InstalledExe))
            {
                using var currentFile = File.OpenRead(InstalledExe);
                using var incomingFile = File.OpenRead(running);
                var oldHash = SHA256.HashData(currentFile);
                var newHash = SHA256.HashData(incomingFile);
                copy = !oldHash.SequenceEqual(newHash);
            }
            if (copy) File.Copy(running, InstalledExe, true);
            CreateDesktopShortcut();
            Process.Start(new ProcessStartInfo
            {
                FileName = InstalledExe,
                WorkingDirectory = UpdateCore.AppFolder,
                UseShellExecute = true
            });
            return true;
        }
        CreateDesktopShortcut();
        return false;
    }

    public static void CreateDesktopShortcut()
    {
        if (string.IsNullOrWhiteSpace(DesktopShortcut)) return;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t is null) return;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic shortcut = shell.CreateShortcut(DesktopShortcut);
            shortcut.TargetPath = InstalledExe;
            shortcut.WorkingDirectory = UpdateCore.AppFolder;
            shortcut.Description = "KURO Update Center — luôn dùng một ứng dụng cố định";
            shortcut.IconLocation = InstalledExe + ",0";
            shortcut.Save();
        }
        catch { /* Shell shortcut creation should not prevent the updater. */ }
    }

    // A separate ephemeral PowerShell process waits for the GUI to close, swaps
    // its executable, then restarts the same persistent app. It leaves no second
    // persistent updater application on disk.
    public static void ReplaceSelfAfterExit(string verifiedExe)
    {
        if (!File.Exists(verifiedExe)) throw new FileNotFoundException("Thiếu ứng dụng đã xác minh.", verifiedExe);
        Directory.CreateDirectory(UpdateCore.AppFolder);
        var target = InstalledExe;
        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), "kuro-updater-" + Guid.NewGuid().ToString("N") + ".ps1");
        var script = @"param([int]$ParentPid,[string]$Source,[string]$Target)
$ErrorActionPreference='Stop'
try {
  try { Wait-Process -Id $ParentPid -Timeout 45 -ErrorAction Stop } catch {}
  $installed=$false
  for ($i=0;$i -lt 80;$i++) {
    try {
      Copy-Item -LiteralPath $Source -Destination $Target -Force -ErrorAction Stop
      $installed=$true
      break
    } catch {
      Start-Sleep -Milliseconds 350
    }
  }
  if (!$installed) { throw 'Could not replace KURO Update Center after GUI exited.' }
  Start-Process -FilePath $Target -WorkingDirectory (Split-Path -Parent $Target)
} finally {
  Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
}
";
        File.WriteAllText(scriptPath, script, new UTF8Encoding(true));
        var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        var p = new ProcessStartInfo { FileName = ps, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
        p.ArgumentList.Add("-NoProfile");
        p.ArgumentList.Add("-ExecutionPolicy");
        p.ArgumentList.Add("RemoteSigned");
        p.ArgumentList.Add("-File");
        p.ArgumentList.Add(scriptPath);
        p.ArgumentList.Add("-ParentPid");
        p.ArgumentList.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        p.ArgumentList.Add("-Source");
        p.ArgumentList.Add(verifiedExe);
        p.ArgumentList.Add("-Target");
        p.ArgumentList.Add(target);
        if (Process.Start(p) is null) throw new IOException("Không mở được trình tự nâng cấp ứng dụng.");
    }
}
