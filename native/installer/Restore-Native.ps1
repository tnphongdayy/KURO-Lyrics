#requires -Version 5.1
$ErrorActionPreference='Stop'
$install=Join-Path $env:LOCALAPPDATA 'KURO-Lyrics\Native'
$manifestPath=Join-Path $install 'install-state.json'
if (!(Test-Path -LiteralPath $manifestPath)) { Write-Host 'Khong tim thay sao luu KURO Native.'; exit 1 }
try {
 $state=ConvertFrom-Json ([IO.File]::ReadAllText($manifestPath,[Text.Encoding]::UTF8))
 $skin=[string]$state.skin;$backup=[string]$state.backup
 if (!(Test-Path -LiteralPath $backup)) { throw 'Thu muc sao luu khong ton tai.' }
 $processes=@(Get-CimInstance Win32_Process -Filter "Name = 'Kuro.NativeHost.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($install,[StringComparison]::OrdinalIgnoreCase) })
 foreach ($proc in $processes) { Stop-Process -Id $proc.ProcessId -Force -ErrorAction SilentlyContinue }
 $key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
 if ($null -eq $state.oldRun -or $state.oldRun -eq '') { Remove-ItemProperty -LiteralPath $key -Name 'KURO-Native' -ErrorAction SilentlyContinue }
 else { Set-ItemProperty -LiteralPath $key -Name 'KURO-Native' -Value ([string]$state.oldRun) }
 Get-ChildItem -LiteralPath $backup -Recurse -File | ForEach-Object {
  $relative=$_.FullName.Substring($backup.Length).TrimStart('\')
  $dest=Join-Path $skin $relative
  [void][IO.Directory]::CreateDirectory((Split-Path $dest -Parent))
  Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
 }
 if (!(Test-Path -LiteralPath (Join-Path $backup '@Resources\NativeAdapter.lua'))) {
  $adapter=Join-Path $skin '@Resources\NativeAdapter.lua'
  if (Test-Path -LiteralPath $adapter) { Remove-Item -LiteralPath $adapter -Force }
 }
 Write-Host 'XONG: Khoi phuc KURO Studio cu. Refresh Rainmeter Pure.ini va Player.ini.' -ForegroundColor Green
} catch { Write-Host ('LOI: '+$_.Exception.Message) -ForegroundColor Red;exit 1 }
