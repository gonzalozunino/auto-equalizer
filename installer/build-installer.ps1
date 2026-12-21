# Builds dist\AutoEqualizer-Setup.exe. Expects publish\AutoEqualizer.exe to exist already.
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$redist = Join-Path $PSScriptRoot "redist"
New-Item -ItemType Directory -Force $redist | Out-Null

$apo = Join-Path $redist "EqualizerAPO-x64.exe"
if (-not (Test-Path $apo)) {
    # SourceForge sends a direct download (not its HTML page) to wget-like clients.
    Invoke-WebRequest -UserAgent "Wget/1.21" -MaximumRedirection 10 -OutFile $apo `
        "https://sourceforge.net/projects/equalizerapo/files/1.4.2/EqualizerAPO-x64-1.4.2.exe/download"
}
$head = [System.IO.File]::ReadAllBytes($apo)[0..1]
if ([char]$head[0] -ne 'M' -or [char]$head[1] -ne 'Z') { throw "Equalizer APO download is not an .exe" }
# Pinned so a tampered mirror download can never end up inside our installer.
$expected = "7403BE7427BBE1936A40DDED082829B6E217FC4F5990FEE5CBA501F0AE055AFA"
$actual = (Get-FileHash $apo -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw "Equalizer APO installer hash mismatch: $actual" }

$gpl = Join-Path $redist "gpl-2.0.txt"
if (-not (Test-Path $gpl)) {
    # gnu.org sometimes times out on CI runners: retry, then fall back to SPDX's copy of the same license text.
    $sources = @("https://www.gnu.org/licenses/old-licenses/gpl-2.0.txt", "https://www.gnu.org/licenses/old-licenses/gpl-2.0.txt",
                 "https://raw.githubusercontent.com/spdx/license-list-data/main/text/GPL-2.0-only.txt")
    foreach ($url in $sources) {
        try { Invoke-WebRequest -OutFile $gpl -TimeoutSec 30 $url; break }
        catch { Write-Warning "GPL download from $url failed: $($_.Exception.Message)"; Start-Sleep -Seconds 5 }
    }
    if (-not (Test-Path $gpl) -or (Get-Item $gpl).Length -lt 10000) { throw "Couldn't download the GPL-2.0 license text" }
}

$iscc = Get-Command iscc.exe -ErrorAction SilentlyContinue
if (-not $iscc) {
    $candidate = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    if (-not (Test-Path $candidate)) { choco install innosetup -y --no-progress | Out-Host }
    $iscc = $candidate
} else { $iscc = $iscc.Source }

& $iscc "/DAppVersion=$Version" (Join-Path $PSScriptRoot "AutoEqualizer.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
