#requires -Version 5.1
# KURO Native compatibility entrypoint for existing KURO Update Center.
# This file does not install the old Studio skin contained as package markers.
[CmdletBinding()]
param(
    [ValidateSet('Apply','Restore')]
    [string]$Action='Apply'
)
$ErrorActionPreference='Stop'
try {
    $entry = if ($Action -eq 'Apply') { 'Install-Native.ps1' } else { 'Restore-Native.ps1' }
    $scriptFile = Join-Path $PSScriptRoot $entry
    if (-not (Test-Path -LiteralPath $scriptFile)) { throw ('Native installer missing: ' + $entry) }
    if ($Action -eq 'Apply' -and -not (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'NativeHost\Kuro.NativeHost.exe'))) {
        throw 'NativeHost executable missing.'
    }
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $args = '-NoProfile -STA -ExecutionPolicy RemoteSigned -File "' + $scriptFile + '"'
    $proc = Start-Process -FilePath $powershell -ArgumentList $args -NoNewWindow -Wait -PassThru
    if ($null -eq $proc) { throw 'Could not launch the KURO Native installer.' }
    $code = [int]$proc.ExitCode
    if ($code -ne 0) { throw ('Native ' + $Action + ' failed with exit code ' + $code) }
    exit 0
} catch {
    Write-Host ('KURO Native ' + $Action + ' failed: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
