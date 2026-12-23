# Releases a new version: GitHub release + Microsoft Store update, with fresh screenshots and notes.
#   ./release.ps1 patch            fixes: 0.3.0 -> 0.3.1
#   ./release.ps1 minor            new features: 0.3.0 -> 0.4.0
#   ./release.ps1 minor -DryRun    try it without publishing anything
# The work happens in GitHub Actions; this starts it and waits. Needs GitHub CLI, signed in once with "gh auth login".
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet("patch", "minor", "major")][string]$Bump,
    [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$repo = "gonzalozunino/auto-equalizer"
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI is missing. Install it with: winget install GitHub.cli   Then sign in with: gh auth login"
}

$newest = { gh run list -R $repo --workflow release.yml --event workflow_dispatch --limit 1 --json databaseId --jq ".[0].databaseId" }
$before = & $newest
if ($LASTEXITCODE -ne 0) { throw "Couldn't reach GitHub. Are you signed in? Run: gh auth login" }

gh workflow run release.yml -R $repo --ref main -f bump=$Bump -f dry_run=$($DryRun.ToString().ToLower())
if ($LASTEXITCODE -ne 0) { throw "GitHub didn't start the release." }

# GitHub takes a few seconds to list the new run.
$id = $before
for ($i = 0; $i -lt 30 -and $id -eq $before; $i++) { Start-Sleep 2; $id = & $newest }
if ($id -eq $before) { throw "The release started but isn't listed yet. See https://github.com/$repo/actions" }

Write-Host "https://github.com/$repo/actions/runs/$id"
gh run watch $id -R $repo --exit-status
if ($LASTEXITCODE -ne 0) { throw "The release failed. Reason: gh run view $id -R $repo --log-failed" }
if ($DryRun) { Write-Host "Dry run finished. Nothing was published." }
else { Write-Host "Done. The GitHub release is public. If the Store credential is set up, the update is now in certification." }
