#requires -Version 5.1
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot '..\installer\NativeRegistry.ps1')
$path = Join-Path 'HKCU:\Software' ('KURO-Lyrics-NativeTest-' + [guid]::NewGuid().ToString('N'))
$name = 'KURO-Native'
try {
    if ($null -ne (Get-KuroAutorunValue -KeyPath $path -ValueName $name)) {
        throw 'Absent registry key must return null'
    }
    New-Item -Path $path -Force | Out-Null
    if ($null -ne (Get-KuroAutorunValue -KeyPath $path -ValueName $name)) {
        throw 'Absent autorun value must return null'
    }
    $expected = 'C:\KURO Test\Kuro.NativeHost.exe'
    Set-ItemProperty -LiteralPath $path -Name $name -Value $expected
    if ((Get-KuroAutorunValue -KeyPath $path -ValueName $name) -cne $expected) {
        throw 'Existing autorun value must round-trip exactly'
    }
    Write-Host 'PASS: missing key, missing KURO-Native value, existing value'
} finally {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force -Recurse }
}
