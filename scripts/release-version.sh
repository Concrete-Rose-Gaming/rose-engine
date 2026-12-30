#!/usr/bin/env bash
# Publish the archives as the release of the version in Directory.Build.props, which stays as it is from then on:
#   scripts/release-version.sh FOLDER
# Run after scripts/release.sh, which gives the files their names. Needs gh with GH_TOKEN and GH_REPO, and the commit in SHA.
set -euo pipefail
cd "$(dirname "$0")/.."
folder="${1:?usage: scripts/release-version.sh FOLDER}"
version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props)"
notes="$(awk -v v="## $version" '$0 == v { on = 1; next } /^## / { on = 0 } on' CHANGELOG.md)"
[[ -n "${notes//[[:space:]]/}" ]] || { echo "CHANGELOG.md says nothing about $version" >&2; exit 1; }
if gh release view "v$version" >/dev/null 2>&1; then
  echo "$version is published already. Give Directory.Build.props the next number." >&2
  exit 1
fi
files=("$folder"/RoseEngine-{Windows.zip,Mac.zip,Linux.tar.gz})
for file in "${files[@]}"; do
  [[ -f "$file" ]] || { echo "$(basename "$file") was not built or did not pass, and a numbered release has every system" >&2; exit 1; }
done
gh release create "v$version" --target "$SHA" --title "Rose Engine $version" --notes "$notes" "${files[@]}"
