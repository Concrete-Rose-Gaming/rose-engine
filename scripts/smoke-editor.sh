#!/usr/bin/env bash
# Rose Editor end to end: make each starter project, play it in the editor, export it, then run the exported game.
#   scripts/smoke-editor.sh [FRAMES FOLDER]
# ROSE_EDITOR is the editor to test (default: what scripts/publish-editor.sh made for Linux), ROSE_EXE the ending of
# programs on this system, ROSE_FLAGS more flags for each run.
set -euo pipefail
cd "$(dirname "$0")/.."
frames="${1:-artifacts/frames-editor}"
editor="${ROSE_EDITOR:-artifacts/editor-linux-x64/RoseEditor}"
exe="${ROSE_EXE:-}"
flags="--frames 60 --fixed-delta 0.0166667 --size 1280x720 ${ROSE_FLAGS:-}"
work="artifacts/smoke-editor"
rm -rf "$work"
mkdir -p "$work" "$frames"
python=python3
[[ -n "$exe" ]] && python=python
show() { # run something that opens a window
  if [[ "$(uname)" == Linux && -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
    xvfb-run -a -s "-screen 0 1280x720x24" "$@"
  else
    "$@"
  fi
}
for kind in 2D 3D; do
  game="Smoke $kind" # with a space, as people name things
  show "$editor" "$work/projects/$game" --new "$kind" --play --export "$work/exports" $flags --capture "$frames/editor-$kind.png"
  show "$work/exports/$game/$game$exe" $flags --capture "$frames/game-$kind.png" 2>&1 | tee "$work/log.txt"
  # A test machine has no speakers, but the sound library still has to be there and start.
  grep -q "sound on [a-z]" "$work/log.txt" && ! grep -Eq "sound on nothing|no sound|cannot be played" "$work/log.txt" || { echo "the exported $kind game could not start sound" >&2; exit 1; }
done
"$python" -B scripts/check-frame.py editor2d "$frames/editor-2D.png" game2d "$frames/game-2D.png" game3d "$frames/game-3D.png"
rm -rf "$work"
