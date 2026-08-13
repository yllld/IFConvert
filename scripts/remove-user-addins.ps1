$ErrorActionPreference = 'Stop'

$removed = @()
foreach ($version in 2021..2026) {
    foreach ($manifestName in @('IFConvert.addin', 'ConverterIFC.addin')) {
        $manifest = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$version\$manifestName"
        if (Test-Path -LiteralPath $manifest) {
            Remove-Item -LiteralPath $manifest -Force
            $removed += $manifest
        }
    }
}

if ($removed.Count -eq 0) {
    Write-Output 'IFConvert manifests were not found.'
} else {
    Write-Output 'Removed per-user manifests:'
    $removed | ForEach-Object { Write-Output $_ }
}
