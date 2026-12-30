#!/usr/bin/env bash
# Run the executables scripts/package.sh made, on the platform they are for: the headless benchmark, a rendered frame
# from each app with its pixels checked, a game made, played and exported by the editor, and two clients meeting on the dedicated server.
#   scripts/smoke-package.sh win-x64|macos|linux-x64
set -euo pipefail
cd "$(dirname "$0")/.."
platform="${1:?usage: scripts/smoke-package.sh win-x64|macos|linux-x64}"
dir="artifacts/rose-$platform"
frames="artifacts/frames-$platform"
rm -rf "$frames"
mkdir -p "$frames"
exe=""
case "$platform" in
  macos) sandbox="$dir/Sandbox.app/Contents/MacOS/Sandbox"; viewer="$dir/ModelViewer.app/Contents/MacOS/ModelViewer"; server="$dir/sandbox-server"; editor="$dir/RoseEditor.app/Contents/MacOS/RoseEditor" ;;
  win-*) sandbox="$dir/Sandbox.exe"; viewer="$dir/ModelViewer.exe"; server="$dir/sandbox-server.exe"; editor="$dir/RoseEditor.exe"; exe=.exe ;;
  *) sandbox="$dir/Sandbox"; viewer="$dir/ModelViewer"; server="$dir/sandbox-server"; editor="$dir/RoseEditor" ;;
esac
# macOS shrinks a window that doesn't fit the screen, and CI's Mac screen is smaller than the frames we check. A hidden
# window keeps its size. (The two-player test below still draws to visible windows.)
hidden=""
[[ "$platform" == macos ]] && hidden=--hidden
python=python3
[[ "$platform" == win-* ]] && python=python
show() { # run something that opens a window
  if [[ "$(uname)" == Linux && -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
    xvfb-run -a -s "-screen 0 1280x720x24" "$@"
  else
    "$@"
  fi
}

echo "== headless benchmark"
"$sandbox" --headless --ticks 200 --unpaced --net-loss 0.2 --net-delay 100
if [[ "$platform" == macos ]]; then
  echo "== headless benchmark, Intel half (Rosetta)"
  arch -x86_64 "$sandbox" --headless --ticks 200 --unpaced --net-loss 0.2 --net-delay 100
fi
echo "== rendered frames"
show "$sandbox" --frames 30 --fixed-delta 0.0166667 --size 1280x720 $hidden --capture "$frames/sandbox.png"
show "$viewer" --frames 30 --fixed-delta 0.0166667 --size 1280x720 $hidden --yaw 200 --crowd 40 --capture "$frames/models.png"
"$python" -B scripts/check-frame.py sandbox "$frames/sandbox.png" models "$frames/models.png"
echo "== a game made, played and exported by the editor, then run"
ROSE_EDITOR="$editor" ROSE_EXE="$exe" ROSE_FLAGS="$hidden" scripts/smoke-editor.sh "$frames"
echo "== two players on the dedicated server"
ROSE_SERVER="$server" ROSE_CLIENT="$sandbox" scripts/two-players.sh "$platform" 8

echo "== the same with accounts"
ROSE_SERVER="$server" ROSE_CLIENT="$sandbox" scripts/two-players.sh "$platform" 8 accounts
