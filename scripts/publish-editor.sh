#!/usr/bin/env bash
# Release build of Rose Editor, with the player that exported games are made from. Self-contained single files (no .NET
# install needed); they compile and load scripts at run time, so they are not Native AOT, and any system can build them
# for any other.
#   scripts/publish-editor.sh [win-x64|linux-x64|osx-arm64] [OUTPUT FOLDER]
# For Windows it adds Microsoft's C++ runtime, from Visual Studio or from the folder in ROSE_VC_RUNTIME.
# The editor's content must be compiled already: scripts/build-editor-content.sh.
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
out="${2:-artifacts/editor-$rid}"
[[ -f src/Rose.Editor/Built/manifest.bin ]] || { echo "src/Rose.Editor/Built is missing: run scripts/build-editor-content.sh first" >&2; exit 1; }
rm -rf "$out"
publish() { # project, output, system
  # One at a time per project folder: the two share the engine's projects.
  dotnet publish "$1" -c Release -r "$3" -p:MixerRid="$3" --self-contained -p:PublishSingleFile=true -p:RoseTools=false -o "$2" -nologo -v q
}
publish src/Rose.Editor "$out" "$rid"
publish src/Rose.Player "$out/Built/Editor/Player" "$rid"
# The same program for the systems that servers run on. A server draws nothing, so it is all it needs.
for server in linux-x64 linux-arm64; do
  [[ "$server" == "$rid" ]] && continue
  publish src/Rose.Player "$out/Built/Editor/Servers/$server" "$server"
  find "$out/Built/Editor/Servers/$server" -type f ! -name RosePlayer -delete
done
rm -f "$out"/forge.*
# The NuGet package's symbolic links arrive as copies; programs load the plain name.
find "$out" -name 'libSDL3.so.*' -delete
# Built/Editor/Reference keeps its .xml files: they are what a code editor says about the engine.
find "$out" \( -name '*.pdb' -o -name '*.dbg' -o -name '*.xml' \) ! -path '*/Reference/*' -delete
[[ -f "$out/Built/Editor/Reference/Rose.Scenes.dll" && -f "$out/Built/Editor/Reference/Rose.Scenes.xml" ]] || { echo "the descriptions of the engine are missing from $out" >&2; exit 1; }
if [[ "$rid" == win-* ]]; then
  # SDL and ImGui need Microsoft's C++ runtime, which a fresh Windows doesn't have. It may be shipped beside a program,
  # and exported games get it from the player's folder.
  runtime="$(ls -d "${PROGRAMFILES:-/none}"/Microsoft\ Visual\ Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT 2>/dev/null | tail -1)" || true
  runtime="${ROSE_VC_RUNTIME:-$runtime}"
  if [[ -n "$runtime" ]]; then
    for folder in "$out" "$out/Built/Editor/Player"; do cp "$runtime"/vcruntime140.dll "$runtime"/vcruntime140_1.dll "$folder/"; done
  else
    echo "warning: no Visual C++ runtime found to put beside the editor; set ROSE_VC_RUNTIME to a folder with vcruntime140.dll" >&2
  fi
fi
du -sh "$out"
