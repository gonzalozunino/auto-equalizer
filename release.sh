#!/usr/bin/env bash
# Releases a new version: GitHub release + Microsoft Store update, with fresh screenshots and notes.
#   Add --tour or --no-tour to answer the in-app tour question without prompting.
#   ./release.sh patch              fixes: 0.3.0 -> 0.3.1
#   ./release.sh minor              new features: 0.3.0 -> 0.4.0
#   ./release.sh minor --dry-run    try it without publishing anything
# The work happens in GitHub Actions; this starts it and waits. Works in Git Bash. Needs GitHub CLI, signed in once
# with "gh auth login".
set -euo pipefail
repo=gonzalozunino/auto-equalizer
fail() { echo "$*" >&2; exit 1; }

bump=${1:-} dry_run=false tour=
case $bump in patch | minor | major) ;; *) fail "Usage: ./release.sh patch|minor|major [--dry-run] [--tour|--no-tour]" ;; esac
shift
for option in "$@"; do
    case $option in
        --dry-run) dry_run=true ;;
        --tour|--no-tour)
            [ -z "$tour" ] || fail "Choose only one of --tour and --no-tour."
            if [ "$option" = --tour ]; then tour=yes; else tour=no; fi ;;
        *) fail "Unknown option: $option" ;;
    esac
done
while [ -z "$tour" ]; do
    printf "Include a new in-app What's New tour in this release? [y/n] " >&2
    IFS= read -r answer || fail "No answer. Use --tour or --no-tour. Nothing was started."
    answer=${answer%$'\r'}
    case ${answer,,} in
        y|yes|s|si|sí) tour=yes ;;
        n|no) tour=no ;;
        *) echo "Please answer yes or no." >&2 ;;
    esac
done
echo "New in-app tour: $tour. The workflow checks the steps on main. Store notes are separate."
command -v gh >/dev/null || fail "GitHub CLI is missing. Install it with: winget install GitHub.cli   Then open a new terminal and run: gh auth login"

newest() { gh run list -R "$repo" --workflow release.yml --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId'; }
before=$(newest) || fail "Couldn't reach GitHub. Are you signed in? Run: gh auth login"
gh workflow run release.yml -R "$repo" --ref main -f bump="$bump" -f dry_run="$dry_run" -f tour="$tour" || fail "GitHub didn't start the release."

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
