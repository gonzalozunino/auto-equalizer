# Takes the Store screenshots into a folder. For GitHub's Windows runners: it changes the screen resolution.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
if (Get-Command Set-DisplayResolution -ErrorAction SilentlyContinue) {
    Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null
}
$build = Join-Path ([IO.Path]::GetTempPath()) "store-screenshots"
dotnet build (Join-Path $root "tools/StoreScreenshots") -c Release -v q -nologo -o $build
if ($LASTEXITCODE -ne 0) { throw "The screenshot tool didn't build." }
& (Join-Path $build "StoreScreenshots.exe") $Out
if ($LASTEXITCODE -ne 0) { throw "The screenshots failed." }
$missing = Get-Content (Join-Path $PSScriptRoot "screenshots.json") -Raw | ConvertFrom-Json |
    Where-Object { -not (Test-Path (Join-Path $Out $_.file)) }
if ($missing) { throw "Missing screenshots: $($missing.file -join ', ')" }
