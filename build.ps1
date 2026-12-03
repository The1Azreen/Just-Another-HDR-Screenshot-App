# Builds dist\HDRScreenshot.exe
#   .\build.ps1                 single exe, needs the .NET 10 Desktop Runtime (small)
#   .\build.ps1 -SelfContained  single exe with the runtime bundled (no install needed, ~70 MB)
#   .\build.ps1 -Version 1.2.0  stamps the exe with that version (the release workflow passes the tag)
param([switch]$SelfContained, [string]$Version)

$ErrorActionPreference = 'Stop'
$sc = if ($SelfContained) { 'true' } else { 'false' }
$extra = @()
if ($Version) { $extra += "-p:Version=$Version" }
dotnet publish "$PSScriptRoot\src\HdrScreenshot\HdrScreenshot.csproj" -c Release -r win-x64 `
    --self-contained $sc -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$sc -p:DebugType=none -o "$PSScriptRoot\dist" @extra
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built $PSScriptRoot\dist\HDRScreenshot.exe"
