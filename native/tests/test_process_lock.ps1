#requires -Version 5.1
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot '..\installer\NativeProcess.ps1')
$temp = Join-Path $env:TEMP ('KURO-LockTest-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temp)
$target = Join-Path $temp 'Kuro.NativeHost.exe'
Copy-Item -LiteralPath (Join-Path $env:SystemRoot 'System32\PING.EXE') -Destination $target -Force
$proc = $null
try {
    # This harmless test binary is named identically to the Native Host.
    $proc = Start-Process -FilePath $target -ArgumentList @('127.0.0.1','-t') -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds 350
    if ($proc.HasExited) { throw 'Lock regression test process exited too early.' }
    Stop-KuroNativeProcess -TargetExe $target -TimeoutSeconds 10
    $proc.Refresh()
    if (!$proc.HasExited) { throw 'KURO process was not fully stopped.' }
    # On Windows, overwriting a loaded executable fails until the process exits.
    Copy-Item -LiteralPath (Join-Path $env:SystemRoot 'System32\PING.EXE') -Destination $target -Force
    $stage = Join-Path $temp 'staged.new'
    Copy-Item -LiteralPath $target -Destination $stage
    [IO.File]::Replace($stage,$target,(Join-Path $temp 'backup.old'))
    Write-Host 'PASS: stopped the locked host, waited for exit, and replaced executable.'
} finally {
    if ($null -ne $proc) {
        try { if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() } } catch {}
        $proc.Dispose()
    }
    Remove-Item -LiteralPath $temp -Force -Recurse -ErrorAction SilentlyContinue
}
