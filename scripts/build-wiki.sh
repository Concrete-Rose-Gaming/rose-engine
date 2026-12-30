#!/usr/bin/env bash
# Build the wiki (wiki/, docs/ and the reference from the code) into wiki/_site. A link that leads nowhere fails it.
#   scripts/build-wiki.sh            build it
#   scripts/build-wiki.sh --serve    build it, and show it on http://localhost:8080
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet tool restore >/dev/null
rm -rf wiki/obj/api wiki/_site
dotnet docfx metadata wiki/docfx.json
dotnet docfx build wiki/docfx.json --warningsAsErrors
[[ "${1:-}" == "--serve" ]] && exec dotnet docfx serve wiki/_site
exit 0
