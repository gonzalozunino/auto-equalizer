#!/usr/bin/env bash
# Releases a new version: GitHub release + Microsoft Store update, with fresh screenshots and notes.
#   ./release.sh patch              fixes: 0.3.0 -> 0.3.1
#   ./release.sh minor              new features: 0.3.0 -> 0.4.0
#   ./release.sh minor --dry-run    try it without publishing anything
# The work happens in GitHub Actions; this starts it and waits. Works in Git Bash. Needs GitHub CLI, signed in once
# with "gh auth login".
set -euo pipefail
repo=gonzalozunino/auto-equalizer
fail() { echo "$*" >&2; exit 1; }

bump=${1:-} dry_run=false
case $bump in patch | minor | major) ;; *) fail "Usage: ./release.sh patch|minor|major [--dry-run]" ;; esac
case ${2:-} in '') ;; --dry-run) dry_run=true ;; *) fail "I don't know the option $2. The only one is --dry-run." ;; esac
[ $# -le 2 ] || fail "Too many options."
command -v gh >/dev/null || fail "GitHub CLI is missing. Install it with: winget install GitHub.cli   Then open a new terminal and run: gh auth login"

newest() { gh run list -R "$repo" --workflow release.yml --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId'; }
before=$(newest) || fail "Couldn't reach GitHub. Are you signed in? Run: gh auth login"
gh workflow run release.yml -R "$repo" --ref main -f bump="$bump" -f dry_run="$dry_run" || fail "GitHub didn't start the release."

# GitHub takes a few seconds to list the new run.
id=$before
for _ in {1..30}; do
    sleep 2
    id=$(newest) || id=$before
    [ "$id" = "$before" ] || break
done
[ "$id" != "$before" ] || fail "The release started but isn't listed yet. See https://github.com/$repo/actions"

echo "https://github.com/$repo/actions/runs/$id"
gh run watch "$id" -R "$repo" --exit-status || fail "The release failed, or this lost sight of it. See the link above, or run: gh run view $id -R $repo --log-failed"
if $dry_run; then
    echo "Dry run finished. Nothing was published."
else
    echo "Done. The GitHub release is public. If the Store credential is set up, the update is now in certification."
fi
