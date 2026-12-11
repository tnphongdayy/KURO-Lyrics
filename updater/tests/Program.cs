using Kuro.UpdateCenter;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

var passed = 0;
var failed = 0;
var folder = Path.Combine(Path.GetTempPath(), "kuro-update-center-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);

void Check(string name, Action check)
{
    try { check(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}

void MustThrow<T>(Action action) where T: Exception
{
    try { action(); throw new Exception("Expected exception " + typeof(T).Name); }
    catch (T) { }
}

try
{
    Check("Friendly file sizes", () =>
    {
        if (UpdateCore.FriendlySize(1024 * 1024) != "1.0 MB") throw new Exception("size");
    });
    Check("ZIP rejects traversal", () =>
    {
        var zip = Path.Combine(folder, "bad.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("../danger.txt").Open()))
            writer.Write("danger");
        MustThrow<InvalidDataException>(() =>
            UpdateCore.ExtractZip(zip, Path.Combine(folder, "bad")));
    });
    Check("ZIP rejects duplicate case-insensitive paths", () =>
    {
        var zip = Path.Combine(folder, "dupe.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntry("KURO/HELLO.txt");
            archive.CreateEntry("KURO/hello.txt");
        }
        MustThrow<InvalidDataException>(() =>
            UpdateCore.ExtractZip(zip, Path.Combine(folder, "dupe")));
    });
    Check("Release ZIP + manifest accepted", () =>
    {
        var zip = Path.Combine(folder, "valid.zip");
        var name = "KURO_Test/";
        var content = new Dictionary<string, byte[]>();
        content["Install-Visual.ps1"] = Encoding.UTF8.GetBytes("param([string]$Action='Apply')\nexit 0\n");
        content["skin/Pure.ini"] = Encoding.UTF8.GetBytes("[Rainmeter]\n");
        content["skin/@Resources/Engine.lua"] = Encoding.UTF8.GetBytes("-- safe\n");
        for (int i=0; i<9; i++)
            content[$"payload/file{i}.txt"] = Encoding.UTF8.GetBytes("KURO-test-" + i);
        var manifest = string.Join("\n", content.OrderBy(k => k.Key).Select(k =>
            Convert.ToHexStringLower(SHA256.HashData(k.Value)) + "  " + k.Key)) + "\n";
        content["SHA256SUMS.txt"] = Encoding.ASCII.GetBytes(manifest);
        using (var z=ZipFile.Open(zip,ZipArchiveMode.Create))
        {
            foreach(var entry in content)
            {
                using var writer=z.CreateEntry(name + entry.Key).Open();
                writer.Write(entry.Value);
            }
        }
        var dest=Path.Combine(folder,"valid");
        UpdateCore.ExtractZip(zip,dest);
        var root=UpdateCore.FindPackageRoot(dest);
        UpdateCore.VerifyManifestAsync(root).GetAwaiter().GetResult();
        var sha=UpdateCore.Sha256Async(zip).GetAwaiter().GetResult();
        if (sha.Length != 64) throw new Exception("SHA256");
    });
    Check("Native-style nested PowerShell installer under GUI host", () =>
    {
        var scripts=Path.Combine(folder,"native-stub");
        Directory.CreateDirectory(scripts);
        var ps=Path.Combine(scripts,"NativeStub.ps1");
        var wrapper=Path.Combine(scripts,"Install-Visual.ps1");
        File.WriteAllText(ps,"Write-Host 'KURO Native stub successful'; exit 0",
            new UTF8Encoding(true));
        File.WriteAllText(wrapper, @"
param([string]$Action='Apply')
$psExe=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$child=Join-Path $PSScriptRoot 'NativeStub.ps1'
$arg='-NoProfile -ExecutionPolicy RemoteSigned -File ""' + $child + '""'
$p=Start-Process -FilePath $psExe -ArgumentList $arg -NoNewWindow -Wait -PassThru
exit [int]$p.ExitCode
",new UTF8Encoding(true));
        using var core=new UpdateCore();
        var method=typeof(UpdateCore).GetMethod("RunPowerShellAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if(method is null) throw new Exception("Missing native installer launcher");
        var task=(Task<int>)method.Invoke(core,new object[]{""+wrapper,"Apply"})!;
        if(!task.Wait(TimeSpan.FromSeconds(30))) throw new Exception("PowerShell child timeout");
        if(task.Result!=0) throw new Exception("PowerShell child exit="+task.Result);
    });
    Check("Native installer completes while background child stays alive", () =>
    {
        var scripts=Path.Combine(folder,"native-background");
        Directory.CreateDirectory(Path.Combine(scripts,"NativeHost"));
        Directory.CreateDirectory(Path.Combine(scripts,"Rainmeter"));
        File.WriteAllText(Path.Combine(scripts,"NativeHost","Kuro.NativeHost.exe"),"test marker");
        File.WriteAllText(Path.Combine(scripts,"Rainmeter","NativeAdapter.lua"),"-- test marker");
        var wrapper=Path.Combine(scripts,"Install-Visual.ps1");
        File.WriteAllText(wrapper,"exit 91",new UTF8Encoding(true));
        var native=Path.Combine(scripts,"Install-Native.ps1");
        var pidFile=Path.Combine(scripts,"child.pid");
        File.WriteAllText(native, @"
param([string]$SkinPath='')
$ErrorActionPreference='Stop'
$child=Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\ping.exe') -ArgumentList @('127.0.0.1','-t') -NoNewWindow -PassThru
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'child.pid'), [string]$child.Id)
Write-Host 'XONG: Native stub launched background host'
exit 0
",new UTF8Encoding(true));
        try
        {
            using var core=new UpdateCore();
            var method=typeof(UpdateCore).GetMethod("RunPowerShellAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var task=(Task<int>)method.Invoke(core,new object[]{wrapper,"Apply"})!;
            if(!task.Wait(TimeSpan.FromSeconds(20))) throw new Exception("Installer waited for background descendant/pipe EOF.");
            if(task.Result!=0) throw new Exception("Native direct entrypoint exit="+task.Result);
            using var child=System.Diagnostics.Process.GetProcessById(int.Parse(File.ReadAllText(pidFile)));
            if(child.HasExited) throw new Exception("Background host should remain alive");
        }
        finally
        {
            if(File.Exists(pidFile))
            {
                try
                {
                    using var child=System.Diagnostics.Process.GetProcessById(int.Parse(File.ReadAllText(pidFile)));
                    child.Kill();
                    child.WaitForExit(5000);
                }
                catch { }
            }
        }
    });
    Check("Tampered manifest refused", () =>
    {
        var file=Path.Combine(folder,"valid","KURO_Test","payload","file8.txt");
        File.AppendAllText(file,"tampered");
        MustThrow<InvalidDataException>(() =>
            UpdateCore.VerifyManifestAsync(Path.Combine(folder,"valid","KURO_Test"))
            .GetAwaiter().GetResult());
    });
}
finally
{
    try { Directory.Delete(folder,true); } catch { }
}
Console.WriteLine($"KURO Update Center: {passed} checks passed; {failed} failed");
return failed == 0 ? 0 : 1;
