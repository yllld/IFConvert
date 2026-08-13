param(
    [string]$OutputRoot = (Join-Path $PSScriptRoot '..\artifacts')
)

$ErrorActionPreference = 'Stop'
$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outputRootFull = [System.IO.Path]::GetFullPath($OutputRoot)
$packageDirectory = Join-Path $outputRootFull 'IFConvert'
$archivePath = Join-Path $outputRootFull 'IFConvert-portable-win-x64.zip'

if ($outputRootFull -eq $projectRoot -or -not $outputRootFull.StartsWith($projectRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputRoot must be located inside the project directory.'
}

$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCommand) {
    $dotnet = $dotnetCommand.Source
} else {
    $localSdk = Join-Path $env:LOCALAPPDATA 'CodexTools\dotnet-sdk\dotnet.exe'
    if (-not (Test-Path -LiteralPath $localSdk)) {
        throw '.NET 8 SDK was not found. Install .NET 8 SDK and rebuild.'
    }
    $dotnet = $localSdk
}

if (Test-Path -LiteralPath $packageDirectory) {
    $resolvedPackage = [System.IO.Path]::GetFullPath($packageDirectory)
    if (-not $resolvedPackage.StartsWith($outputRootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Unsafe package directory path.'
    }
    Remove-Item -LiteralPath $resolvedPackage -Recurse -Force
}
if (Test-Path -LiteralPath $archivePath) {
    Remove-Item -LiteralPath $archivePath -Force
}
New-Item -ItemType Directory -Force -Path $packageDirectory | Out-Null

& $dotnet test (Join-Path $projectRoot 'tests\ConverterIFC.Core.Tests\ConverterIFC.Core.Tests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

$versions = 2021..2026
foreach ($version in $versions) {
    $project = Join-Path $projectRoot "src\ConverterIFC.Revit\$version\ConverterIFC.Revit.$version.csproj"
    & $dotnet build $project -c Release
    if ($LASTEXITCODE -ne 0) { throw "Unable to build the Revit $version plugin." }
}

$appProject = Join-Path $projectRoot 'src\ConverterIFC.App\ConverterIFC.App.csproj'
& $dotnet publish $appProject `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $packageDirectory
if ($LASTEXITCODE -ne 0) { throw 'Unable to publish the launcher application.' }

foreach ($version in $versions) {
    $framework = if ($version -le 2024) { 'net48' } else { 'net8.0-windows' }
    $sourceDll = Join-Path $projectRoot "src\ConverterIFC.Revit\$version\bin\Release\$framework\ConverterIFC.Revit.$version.dll"
    $pluginDirectory = Join-Path $packageDirectory "Plugins\$version"
    New-Item -ItemType Directory -Force -Path $pluginDirectory | Out-Null
    Copy-Item -LiteralPath $sourceDll -Destination $pluginDirectory
}

Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination $packageDirectory
Copy-Item -LiteralPath (Join-Path $projectRoot 'THIRD-PARTY-NOTICES.txt') -Destination $packageDirectory
Copy-Item -LiteralPath (Join-Path $projectRoot 'scripts\remove-user-addins.ps1') -Destination $packageDirectory
Copy-Item -LiteralPath (Join-Path $projectRoot 'assets\branding\ifconvert-icon.png') -Destination (Join-Path $packageDirectory 'IFConvert-icon.png')

Compress-Archive -Path $packageDirectory -DestinationPath $archivePath -CompressionLevel Optimal
Write-Output "Portable package: $packageDirectory"
Write-Output "Archive: $archivePath"
