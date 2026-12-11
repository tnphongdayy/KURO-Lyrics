#requires -Version 5.1
# Stop KURO's own Native Host and make sure Windows has released the executable.
# This helper runs as the desktop user; no Administrator permissions are needed.
function Stop-KuroNativeProcess {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$TargetExe,
          [int]$TimeoutSeconds = 12)
    $fullTarget = [IO.Path]::GetFullPath($TargetExe)
    foreach ($proc in @(Get-Process -Name 'Kuro.NativeHost' -ErrorAction SilentlyContinue)) {
        $processPath = $null
        try { $processPath = $proc.Path } catch {}
        # If Windows denies Path, match the unique KURO executable name instead.
        if (![string]::IsNullOrWhiteSpace($processPath) -and
            ![string]::Equals([IO.Path]::GetFullPath($processPath),$fullTarget,
                [StringComparison]::OrdinalIgnoreCase)) { continue }
        try {
            if (!$proc.HasExited) {
                Write-Host ('Stopping KURO Native Host (PID ' + $proc.Id + ')...')
                $proc.Kill()
                if (!$proc.WaitForExit($TimeoutSeconds * 1000)) {
                    throw ('KURO Native Host PID ' + $proc.Id + ' did not exit.')
                }
            }
        } catch [System.InvalidOperationException] {
            # Already exited while being enumerated.
        } finally {
            $proc.Dispose()
        }
    }
    if (!(Test-Path -LiteralPath $fullTarget)) { return }
    $attempts = [Math]::Max(4,$TimeoutSeconds * 4)
    for ($attempt=0; $attempt -lt $attempts; $attempt++) {
        $handle = $null
        try {
            $handle = [IO.File]::Open($fullTarget,[IO.FileMode]::Open,
                [IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
            return
        } catch [IO.IOException] {
            if ($attempt -eq $attempts - 1) {
                throw ('Windows is still locking KURO Native Host: ' + $fullTarget)
            }
            Start-Sleep -Milliseconds 250
        } finally {
            if ($null -ne $handle) { $handle.Dispose() }
        }
    }
}
