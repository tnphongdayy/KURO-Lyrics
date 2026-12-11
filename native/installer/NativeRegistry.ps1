#requires -Version 5.1
# Read a per-user autorun entry safely when its value or parent key does not exist.
function Get-KuroAutorunValue {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$KeyPath,
        [Parameter(Mandatory = $true)][string]$ValueName
    )

    $values = Get-ItemProperty -LiteralPath $KeyPath -ErrorAction SilentlyContinue
    if ($null -eq $values) { return $null }
    foreach ($entry in $values.PSObject.Properties) {
        if ($entry.Name -eq $ValueName) { return [string]$entry.Value }
    }
    return $null
}
