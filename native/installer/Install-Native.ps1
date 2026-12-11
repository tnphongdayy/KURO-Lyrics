#requires -Version 5.1
# KURO Native v4 beta - non-admin, reversible installation.
[CmdletBinding()]
param([string]$SkinPath = '')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'NativeRegistry.ps1')
$source = $PSScriptRoot
$sourceHost = Join-Path $source 'NativeHost\Kuro.NativeHost.exe'
$sourceRainmeter = Join-Path $source 'Rainmeter'
$data = Join-Path $env:LOCALAPPDATA 'KURO-Lyrics'
$install = Join-Path $data 'Native'
$backupRoot = Join-Path $data 'NativeBackups'
$files = @('Pure.ini','Player\Player.ini','@Resources\Engine.lua','@Resources\Player.lua','@Resources\Studio.lua','@Resources\StudioMeasures.inc','@Resources\NativeAdapter.lua')

function Find-Skin {
    param([string]$Provided)
    if (![string]::IsNullOrWhiteSpace($Provided)) {
        if ((Split-Path $Provided -Leaf) -ieq 'Pure.ini') { return (Split-Path $Provided -Parent) }
        return $Provided
    }
    $documents = @([Environment]::GetFolderPath('MyDocuments'),
        (Join-Path $env:USERPROFILE 'OneDrive\Documents'),
        (Join-Path $env:USERPROFILE 'Documents')) | Select-Object -Unique
    foreach ($doc in $documents) {
        $skins = Join-Path $doc 'Rainmeter\Skins'
        if (!(Test-Path -LiteralPath $skins)) { continue }
        $candidates = @(Get-ChildItem -LiteralPath $skins -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like 'KURO*' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'Pure.ini')) })
        if ($candidates.Count -eq 1) { return $candidates[0].FullName }
        if ($candidates.Count -gt 1) {
            $preference = @($candidates | Where-Object { $_.Name -match 'Pure_v16' })
            if ($preference.Count -eq 1) { return $preference[0].FullName }
        }
    }
    Add-Type -AssemblyName System.Windows.Forms
    $picker = New-Object Windows.Forms.OpenFileDialog
    $picker.Filter = 'KURO Pure.ini|Pure.ini'
    $picker.Title = 'Chon file Pure.ini cua KURO dang dung'
    if ($picker.ShowDialog() -ne [Windows.Forms.DialogResult]::OK) { throw 'Chua chon skin KURO.' }
    return Split-Path -Parent $picker.FileName
}
function Set-MediaProvider {
    param([string]$Path)
    if (!(Test-Path -LiteralPath $Path)) { return }
    $data = [IO.File]::ReadAllText($Path,[Text.Encoding]::Unicode)
    if ($data -match '(?m)^MediaProvider=') {
        $data = [regex]::Replace($data, '(?m)^MediaProvider=.*$', 'MediaProvider=native')
    } else {
        if ($data -notmatch '(?m)^\[Variables\]') { throw ('INI missing Variables: ' + $Path) }
        $data = [regex]::Replace($data, '(?m)^\[Variables\]', "[Variables]`r`nMediaProvider=native", 1)
    }
    # Native mode does not require WebNowPlaying. Replace its measures with
    # inert numeric placeholders; NativeAdapter.lua supplies the real values.
    $data = [regex]::Replace($data, 'Measure=Plugin\s*\r?\nPlugin=WebNowPlaying', "Measure=Calc`r`nFormula=0")
    [IO.File]::WriteAllText($Path, $data, [Text.Encoding]::Unicode)
}

try {
    if (!(Test-Path -LiteralPath $sourceHost)) { throw 'Thieu NativeHost\\Kuro.NativeHost.exe. Tai goi build Windows, khong phai source ZIP.' }
    foreach ($f in @('Engine.lua','Player.lua','Studio.lua','StudioMeasures.inc','NativeAdapter.lua')) {
        if (!(Test-Path -LiteralPath (Join-Path $sourceRainmeter $f))) { throw ('Missing Rainmeter module ' + $f) }
    }
    if (Test-Path -LiteralPath (Join-Path $install 'install-state.json')) {
        throw 'KURO Native beta da cai. Dung RESTORE_NATIVE.cmd truoc khi cai lai.'
    }
    $skin = Find-Skin $SkinPath
    $skin = [IO.Path]::GetFullPath($skin)
    $resources = Join-Path $skin '@Resources'
    if (!(Test-Path -LiteralPath (Join-Path $skin 'Pure.ini')) -or
        !(Test-Path -LiteralPath (Join-Path $resources 'Profile.lua'))) { throw 'Khong tim thay skin KURO Studio hop le.' }
    [void][IO.Directory]::CreateDirectory($backupRoot)
    [void][IO.Directory]::CreateDirectory($install)
    $backup = Join-Path $backupRoot ([DateTime]::UtcNow.ToString('yyyyMMdd_HHmmss_fff'))
    [void][IO.Directory]::CreateDirectory($backup)
    foreach ($relative in $files) {
        $target = Join-Path $skin $relative
        if (!(Test-Path -LiteralPath $target)) { continue }
        $dest = Join-Path $backup $relative
        [void][IO.Directory]::CreateDirectory((Split-Path $dest -Parent))
        Copy-Item -LiteralPath $target -Destination $dest -Force
    }
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $oldRun = Get-KuroAutorunValue -KeyPath $key -ValueName 'KURO-Native'
    $manifest = @{ skin=$skin; backup=$backup; oldRun=$oldRun; version='4.0.0-beta' } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText((Join-Path $install 'install-state.json'), $manifest, (New-Object Text.UTF8Encoding($true)))
    $running = @(Get-CimInstance Win32_Process -Filter "Name = 'Kuro.NativeHost.exe'" -ErrorAction SilentlyContinue | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($install,[StringComparison]::OrdinalIgnoreCase)
    })
    foreach ($process in $running) { Stop-Process -Id $process.ProcessId -Force -ErrorAction SilentlyContinue }
    Copy-Item -LiteralPath $sourceHost -Destination (Join-Path $install 'Kuro.NativeHost.exe') -Force
    foreach ($module in @('Engine.lua','Player.lua','Studio.lua','StudioMeasures.inc','NativeAdapter.lua')) {
        Copy-Item -LiteralPath (Join-Path $sourceRainmeter $module) -Destination (Join-Path $resources $module) -Force
    }
    Set-MediaProvider (Join-Path $skin 'Pure.ini')
    Set-MediaProvider (Join-Path $skin 'Player\Player.ini')
    $exe = Join-Path $install 'Kuro.NativeHost.exe'
    Set-ItemProperty -LiteralPath $key -Name 'KURO-Native' -Value ('"' + $exe + '"')
    Start-Process -FilePath $exe -WorkingDirectory $install -WindowStyle Hidden
    Write-Host ('XONG: KURO Native v4 beta. Skin: ' + $skin) -ForegroundColor Green
    Write-Host 'Mo Spotify goc va Rainmeter, sau do Refresh Pure.ini va Player.ini.'
    Write-Host 'Khong can Spicetify. Neu loi, dung RESTORE_NATIVE.cmd de quay ve ban cu.'
} catch {
    Write-Host ('CHUA HOAN TAT: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host 'Neu da copy file, chay RESTORE_NATIVE.cmd de khoi phuc.'
    exit 1
}
