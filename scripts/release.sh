#!/usr/bin/env bash
# Put the archives CI built on the repository's latest-build release: scripts/release.sh FOLDER
# Only those in the folder are replaced; a system that was not built, or did not pass, is not there, and keeps its last good file.
# Needs gh with GH_TOKEN and GH_REPO, and the commit in SHA.
set -euo pipefail
cd "${1:?usage: scripts/release.sh FOLDER}"
files=() new="" old=""
add() { # built file, published file, system
  if [[ -f "$1" ]]; then
    mv "$1" "$2"
    files+=("$2")
    new+="${new:+, }$3"
  else
    old+="${old:+, }$3"
  fi
}
add rose-win-x64.zip RoseEngine-Windows.zip Windows
add rose-macos.zip RoseEngine-Mac.zip Mac
add rose-linux-x64.tar.gz RoseEngine-Linux.tar.gz Linux
[[ ${#files[@]} -gt 0 ]] || { echo "no system built and passed: nothing to publish" >&2; exit 1; }
notes="$new: built from $SHA."
[[ -z "$old" ]] || notes+=" $old: not part of this build, so the file here is from an earlier version."
notes+=" Unpack the whole file, then open the folder: the programs are at the top, with a READ ME."
if gh release view latest-build >/dev/null 2>&1; then
  gh api -X PATCH "repos/$GH_REPO/git/refs/tags/latest-build" -f sha="$SHA" -F force=true >/dev/null
  gh release upload latest-build --clobber "${files[@]}"
  gh release edit latest-build --notes "$notes"
else
  gh release create latest-build --target "$SHA" --title "Rose Engine, latest build" --notes "$notes" "${files[@]}"
fi
