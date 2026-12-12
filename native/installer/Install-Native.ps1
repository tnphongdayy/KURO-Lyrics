#requires -Version 5.1
# KURO Native v4 beta - non-admin, reversible installation.
[CmdletBinding()]
param([string]$SkinPath = '')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'NativeRegistry.ps1')
. (Join-Path $PSScriptRoot 'NativeProcess.ps1')
$source = $PSScriptRoot
$sourceHost = Join-Path $source 'NativeHost\Kuro.NativeHost.exe'
$sourceRainmeter = Join-Path $source 'Rainmeter'
$data = Join-Path $env:LOCALAPPDATA 'KURO-Lyrics'
$install = Join-Path $data 'Native'
$backupRoot = Join-Path $data 'NativeBackups'
$files = @('Pure.ini','Player\Player.ini','@Resources\Engine.lua','@Resources\Player.lua','@Resources\Studio.lua','@Resources\StudioMeasures.inc','@Resources\NativeAdapter.lua','Settings\Menu.ini')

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


function Set-LyricsMenuLabel {
    param([string]$MenuPath)
    if (!(Test-Path -LiteralPath $MenuPath)) { return }
    $bytes = [IO.File]::ReadAllBytes($MenuPath)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 255 -or $bytes[1] -ne 254) { return }
    $text = [IO.File]::ReadAllText($MenuPath,[Text.Encoding]::Unicode)
    if (!$text.Contains('[TabMotion]')) { return }
    $next = $text.Replace('Text=Chuyển động','Text=Lời nhạc')
    $next = $next.Replace('UIPageMotionTitle=Chuyển động','UIPageMotionTitle=Lời nhạc')
    $next = $next.Replace('UIPageMotionSubtitle=Nhịp cuộn, kích thước và khoảng cách giữa các câu.',
                          'UIPageMotionSubtitle=Chỉnh riêng chữ, khung, chuyển động và khoảng cách lyrics.')
    if ($next -ne $text) {
        [IO.File]::WriteAllText($MenuPath,$next,[Text.Encoding]::Unicode)
    }
}

try {
    if (!(Test-Path -LiteralPath $sourceHost)) { throw 'Thieu NativeHost\\Kuro.NativeHost.exe. Tai goi build Windows, khong phai source ZIP.' }
    foreach ($f in @('Engine.lua','Player.lua','Studio.lua','StudioMeasures.inc','NativeAdapter.lua')) {
        if (!(Test-Path -LiteralPath (Join-Path $sourceRainmeter $f))) { throw ('Missing Rainmeter module ' + $f) }
    }
    $statePath = Join-Path $install 'install-state.json'
    $alreadyInstalled = Test-Path -LiteralPath $statePath
    $existing = $null
    if ($alreadyInstalled) {
        $existing = ConvertFrom-Json ([IO.File]::ReadAllText($statePath,[Text.Encoding]::UTF8))
    }
    $skin = Find-Skin $SkinPath
    $skin = [IO.Path]::GetFullPath($skin)
    $resources = Join-Path $skin '@Resources'
    if (!(Test-Path -LiteralPath (Join-Path $skin 'Pure.ini')) -or
        !(Test-Path -LiteralPath (Join-Path $resources 'Profile.lua'))) { throw 'Khong tim thay skin KURO Studio hop le.' }
    [void][IO.Directory]::CreateDirectory($backupRoot)
    [void][IO.Directory]::CreateDirectory($install)
    if ($alreadyInstalled) {
        if ([IO.Path]::GetFullPath([string]$existing.skin).TrimEnd('\') -ine $skin.TrimEnd('\')) {
            throw 'Skin dang chon khac skin duoc Native cai truoc do. Chon dung Pure.ini.'
        }
        $backup = [string]$existing.backup
        if (!(Test-Path -LiteralPath $backup)) { throw 'Khong tim thay backup ban dau. Dung Restore de kiem tra.' }
        # Preserve the original settings menu for full rollback. Older betas did
        # not back up this file, so include it only on first in-place upgrade.
        $menuRel = 'Settings\Menu.ini'
        $menuDest = Join-Path $backup $menuRel
        $menuSource = Join-Path $skin $menuRel
        if (!(Test-Path -LiteralPath $menuDest) -and (Test-Path -LiteralPath $menuSource)) {
            [void][IO.Directory]::CreateDirectory((Split-Path $menuDest -Parent))
            Copy-Item -LiteralPath $menuSource -Destination $menuDest -Force
        }
    } else {
        $backup = Join-Path $backupRoot ([DateTime]::UtcNow.ToString('yyyyMMdd_HHmmss_fff'))
        [void][IO.Directory]::CreateDirectory($backup)
        foreach ($relative in $files) {
            $target = Join-Path $skin $relative
            if (!(Test-Path -LiteralPath $target)) { continue }
            $dest = Join-Path $backup $relative
            [void][IO.Directory]::CreateDirectory((Split-Path $dest -Parent))
            Copy-Item -LiteralPath $target -Destination $dest -Force
        }
    }
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $oldRun = Get-KuroAutorunValue -KeyPath $key -ValueName 'KURO-Native'
    if (!$alreadyInstalled) {
        $manifest = @{ skin=$skin; backup=$backup; oldRun=$oldRun; version='4.0.0-beta' } | ConvertTo-Json -Depth 4
        [IO.File]::WriteAllText($statePath, $manifest, (New-Object Text.UTF8Encoding($true)))
    }
    # Stage the downloaded executable first, minimizing time without lyrics.
    $exe = Join-Path $install 'Kuro.NativeHost.exe'
    $stagedExe = Join-Path $install ('Kuro.NativeHost.' + [guid]::NewGuid().ToString('N') + '.new')
    $previousExe = Join-Path $install 'Kuro.NativeHost.exe.previous'
    Copy-Item -LiteralPath $sourceHost -Destination $stagedExe -Force -ErrorAction Stop
    try {
        Stop-KuroNativeProcess -TargetExe $exe -TimeoutSeconds 12
        $replaced = $false
        for ($tryReplace=0; $tryReplace -lt 6; $tryReplace++) {
            try {
                if ([IO.File]::Exists($exe)) {
                    [IO.File]::Replace($stagedExe,$exe,$previousExe)
                } else {
                    [IO.File]::Move($stagedExe,$exe)
                }
                $replaced=$true
                break
            } catch [IO.IOException] {
                if ($tryReplace -eq 5) { throw }
                Start-Sleep -Milliseconds 400
            }
        }
        if (!$replaced) { throw 'Could not replace KURO Native Host after retries.' }
    } finally {
        if (Test-Path -LiteralPath $stagedExe) {
            Remove-Item -LiteralPath $stagedExe -Force -ErrorAction SilentlyContinue
        }
    }
    foreach ($module in @('Engine.lua','Player.lua','Studio.lua','StudioMeasures.inc','NativeAdapter.lua')) {
        Copy-Item -LiteralPath (Join-Path $sourceRainmeter $module) -Destination (Join-Path $resources $module) -Force
    }
    Set-MediaProvider (Join-Path $skin 'Pure.ini')
    Set-MediaProvider (Join-Path $skin 'Player\Player.ini')
    Set-LyricsMenuLabel (Join-Path $skin 'Settings\Menu.ini')
    Set-ItemProperty -LiteralPath $key -Name 'KURO-Native' -Value ('"' + $exe + '"')
    Start-Process -FilePath $exe -WorkingDirectory $install -WindowStyle Hidden
    if (Test-Path -LiteralPath $previousExe) { Remove-Item -LiteralPath $previousExe -Force -ErrorAction SilentlyContinue }
    Write-Host (('XONG: KURO Native v4 beta ' + $(if ($alreadyInstalled) {'upgrade'} else {'installed'}) + '. Skin: ') + $skin) -ForegroundColor Green
    Write-Host 'Mo Spotify goc va Rainmeter, sau do Refresh Pure.ini va Player.ini.'
    Write-Host 'Khong can Spicetify. Neu loi, dung RESTORE_NATIVE.cmd de quay ve ban cu.'
} catch {
    Write-Host ('CHUA HOAN TAT: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host 'Neu da copy file, chay RESTORE_NATIVE.cmd de khoi phuc.'
    exit 1
}
