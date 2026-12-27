# Downloads 0Harmony.dll (Lib.Harmony NuGet) into mod/libs/
param(
    [string]$Version = "2.4.2"
)

$ErrorActionPreference = "Stop"
$libs = Join-Path $PSScriptRoot "src\ChronoArkAP\libs"
New-Item -ItemType Directory -Force -Path $libs | Out-Null

$nupkg = Join-Path $env:TEMP "Lib.Harmony.$Version.nupkg"
$url = "https://www.nuget.org/api/v2/package/Lib.Harmony/$Version"

Write-Host "Downloading Lib.Harmony $Version ..."
Invoke-WebRequest -Uri $url -OutFile $nupkg -UseBasicParsing

# nupkg is a zip; extract the net47 assembly
$extract = Join-Path $env:TEMP "harmony-extract"
if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::ExtractToDirectory($nupkg, $extract)

$candidate = Get-ChildItem -Path $extract -Recurse -Filter "0Harmony.dll" |
    Where-Object { $_.FullName -match "net4|net35|netstandard2.0" } |
    Select-Object -First 1
if (-not $candidate) { throw "0Harmony.dll not found in nupkg" }

Copy-Item $candidate.FullName (Join-Path $libs "0Harmony.dll") -Force
Write-Host "0Harmony.dll -> $libs"