<#
.SYNOPSIS
    Builds the PrimeForge demo app: one self-contained executable that keeps its graph in a SQLite file beside it
    (data/graph.db) and opens its web interface in the browser. Nothing else needs to be installed to run it (no
    .NET, no database server).

.EXAMPLE
    ./scripts/publish-demo.ps1
    # artifacts/PrimeForge-0.1.0-demo-win-x64.zip, holding PrimeForge.exe and READ ME.txt

.EXAMPLE
    ./scripts/publish-demo.ps1 -Runtime linux-x64 -Version 0.2.0
#>
param(
    # A .NET runtime identifier: win-x64, win-arm64, linux-x64, osx-arm64 ...
    [string]$Runtime = "win-x64",
    [string]$Version = "0.1.0-demo"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root "artifacts"
$out = Join-Path $artifacts "PrimeForge-$Version-$Runtime"
$zip = "$out.zip"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
if (Test-Path $zip) { Remove-Item -Force $zip }

# PrimeForgeDemo=true bakes the demo switch into the app (see src/Demo/DemoMode.cs)
dotnet publish (Join-Path $root "PrimeForge.csproj") `
    --configuration Release `
    --runtime $Runtime `
    --self-contained true `
    --output $out `
    -p:PrimeForgeDemo=true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:IsTransformWebConfigDisabled=true `
    -p:DebugType=none `
    -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Only the app and its instructions go in the zip
Get-ChildItem $out | Where-Object { $_.Name -notmatch '^PrimeForge(\.exe)?$' } | Remove-Item -Recurse -Force
Copy-Item (Join-Path $PSScriptRoot "demo-readme.txt") (Join-Path $out "READ ME.txt")
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip

$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Built $zip ($size MB)"
