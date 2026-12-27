# Builds the ChronoArkAP mod and assembles the native mod folder layout in the game.
# Usage: ./build.ps1 [-GameDir "E:\Steam\steamapps\common\Chrono Ark"] [-Configuration Release]

param(
    [string]$GameDir = "E:\Steam\steamapps\common\Chrono Ark",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $PSScriptRoot "src\ChronoArkAP\ChronoArkAP.csproj"
$modName = "ChronoArkAP"
$dest = Join-Path $GameDir "ChronoArk_Data\StreamingAssets\Mod\$modName"

if (-not (Test-Path (Join-Path $PSScriptRoot "src\ChronoArkAP\libs\0Harmony.dll"))) {
    Write-Host "0Harmony.dll missing - run fetch-deps.ps1 first"
    exit 1
}

dotnet build $proj -c $Configuration -p:GameDir="$GameDir"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$outDir = Join-Path $PSScriptRoot "src\ChronoArkAP\bin\$Configuration"
New-Item -ItemType Directory -Force -Path (Join-Path $dest "Assemblies") | Out-Null
Copy-Item (Join-Path $outDir "ChronoArkAP.dll") (Join-Path $dest "Assemblies\ChronoArkAP.dll") -Force
Copy-Item (Join-Path $PSScriptRoot "src\ChronoArkAP\libs\0Harmony.dll") (Join-Path $dest "Assemblies\0Harmony.dll") -Force
Copy-Item (Join-Path $PSScriptRoot "src\ChronoArkAP\libs\Archipelago.MultiClient.Net.dll") (Join-Path $dest "Assemblies\Archipelago.MultiClient.Net.dll") -Force
Copy-Item (Join-Path $PSScriptRoot "src\ChronoArkAP\libs\websocket-sharp.dll") (Join-Path $dest "Assemblies\websocket-sharp.dll") -Force
Copy-Item (Join-Path $PSScriptRoot "src\ChronoArkAP\ChronoArkMod.json") (Join-Path $dest "ChronoArkMod.json") -Force
if (Test-Path (Join-Path $PSScriptRoot "src\ChronoArkAP\Cover.png")) {
    Copy-Item (Join-Path $PSScriptRoot "src\ChronoArkAP\Cover.png") (Join-Path $dest "Cover.png") -Force
}
# User assets (Progression.png etc.) go to ModDir\Assets so they can be
# hot-swapped without rebuilding: PlaceholderIcons loads them from disk first.
$srcAssets = Join-Path $PSScriptRoot "src\ChronoArkAP\assets"
if (Test-Path $srcAssets) {
    New-Item -ItemType Directory -Force -Path (Join-Path $dest "Assets") | Out-Null
    Copy-Item (Join-Path $srcAssets "*.png") (Join-Path $dest "Assets") -Force
}
# Native-mod gdata entries (loaded by the game's ModGDEInfo at startup).
$gdataAdd = Join-Path $PSScriptRoot "src\ChronoArkAP\gdata\Add"
if (Test-Path $gdataAdd) {
    New-Item -ItemType Directory -Force -Path (Join-Path $dest "gdata\Add") | Out-Null
    Copy-Item (Join-Path $gdataAdd "*.json") (Join-Path $dest "gdata\Add") -Force
}

Write-Host "Mod installed to: $dest"