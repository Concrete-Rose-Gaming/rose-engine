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
  # Once more with the pause menu open from the start, because nobody is here to press Escape.
  "$python" -B - "$work/exports/$game/Game/Scenes/main.scene" <<'OPEN'
import sys
path = sys.argv[1]
text = open(path, encoding='utf-8').read()
assert text.count('"Escape": true') == 1, 'the starter has no pause menu'
open(path, 'w', encoding='utf-8').write(text.replace('"Escape": true', '"Escape": true, "OpenAtStart": true'))
OPEN
  show "$work/exports/$game/$game$exe" $flags --capture "$frames/menu-$kind.png"
done
# The bigger example, as far as its title screen. AdventureTests plays the rest.
show "$editor" "$work/projects/Smoke Adventure" --new Adventure --export "$work/exports" $flags
show "$work/exports/Smoke Adventure/Smoke Adventure$exe" $flags --capture "$frames/game-Adventure.png" 2>&1 | tee "$work/log.txt"
! grep -q "\[warn \]\|\[error\]" "$work/log.txt" || { echo "the example adventure has something to complain about" >&2; exit 1; }
if [[ "$(uname)" != Darwin ]]; then
  # A shader of the project's own is compiled by the editor, which needs its compilers beside it. There are none for the Mac.
  shaders="$work/projects/Smoke 2D/Content/Shaders"
  mkdir -p "$shaders"
  cat > "$shaders/Gray.frag.hlsl" <<'SHADER'
Texture2D<float4> Picture : register(t0, space2);
SamplerState PictureSampler : register(s0, space2);
float4 main(float2 uv : TEXCOORD0) : SV_Target0 { return Picture.SampleLevel(PictureSampler, uv, 0).gggg; }
SHADER
  show "$editor" "$work/projects/Smoke 2D" $flags
  ls "$work/projects/Smoke 2D/.rose/Built"/*.rshader > /dev/null || { echo "the editor did not compile a shader" >&2; exit 1; }
  echo "PASS editor: compiles a shader"
fi
# A plugin with a component and a tool that uses it: the editor compiles both, runs the tool, and the game has what it made.
plugin="$work/projects/Smoke 2D/Plugins/Smoke"
mkdir -p "$plugin/Scripts" "$plugin/Tools"
echo '{ "name": "Smoke", "version": "1.0" }' > "$plugin/plugin.rose"
echo 'namespace Smoke; public partial class Mark : Behaviour { public int Number; }' > "$plugin/Scripts/Mark.cs"
echo 'namespace Smoke; public partial class PutMark : EditorTool { public override void Run() => Editor.Scene.Add("Marked by a tool").Add(new Mark { Number = ImGui.GetVersionS().Length }); }' > "$plugin/Tools/PutMark.cs"
show "$editor" "$work/projects/Smoke 2D" --tool PutMark --export "$work/exports" $flags
grep -q "Marked by a tool" "$work/exports/Smoke 2D/Game/Scenes/main.scene" || { echo "the tool of a plugin did not run" >&2; exit 1; }
show "$work/exports/Smoke 2D/Smoke 2D$exe" $flags 2>&1 | tee "$work/log.txt"
! grep -q "Smoke.Mark" "$work/log.txt" || { echo "the exported game lacks the plugin's component" >&2; exit 1; }
echo "PASS editor: runs the tool of a plugin"
# Other code editors have to understand the project too: what .NET itself makes of it is what they show. With a plugin and tools in it.
dotnet build "$work/projects/Smoke 2D" -nologo -v q
code="$work/projects/Smoke 2D/.rose"
[[ -f "$code/Code/Scripts/bin/Debug/net10.0/Scripts.dll" && -f "$code/Code/Tools/bin/Debug/net10.0/Tools.dll" ]] || { echo "the solution of a project did not build its scripts and tools" >&2; exit 1; }
[[ -f "$code/Engine/Rose.Scenes.xml" ]] || { echo "a project lacks the descriptions of the engine" >&2; exit 1; }
echo "PASS editor: the project's solution builds, with the engine's descriptions beside it"
# A game online: a server and another player's window start beside the editor, and everybody meets. Then the exported server.
online="--seconds 25 --size 1280x720 ${ROSE_FLAGS:-}"
show "$editor" "$work/projects/Smoke Online" --new Online --play --players 2 --export-server "$work/exports" $online 2>&1 | tee "$work/log.txt"
grep -q "^.*Player 2: Joined as client" "$work/log.txt" && grep -q "Joined as client" <(grep -v "Player 2" "$work/log.txt") || { echo "two players did not meet on the editor's server" >&2; exit 1; }
server="$work/exports/Smoke Online Server/Server$exe"
"$server" keygen --out "$work/server.key"
"$server" run --key "$work/server.key" --port 0 --ticks 30 2>&1 | tee "$work/log.txt"
grep -q "Stopped after 30 ticks" "$work/log.txt" || { echo "the exported server did not run" >&2; exit 1; }
# A server for a Raspberry Pi: the program has to be one for its processor (183 in the file's header).
show "$editor" "$work/projects/Smoke Online" --export-server "$work/pi" --server-for linux-arm64 --frames 3 ${ROSE_FLAGS:-}
[[ "$(od -An -tu1 -j18 -N1 "$work/pi/Smoke Online Server/Server" | tr -d ' ')" == 183 ]] || { echo "the server for a Raspberry Pi is not one" >&2; exit 1; }
echo "PASS editor: two players on a server, an exported one, and one for a Raspberry Pi"
# The same games with their scripts in Lua: played in the editor, exported, and on an exported server.
lua="tests/Rose.Tests/Lua"
for kind in 2D Online; do
  game="Smoke Lua $kind"
  show "$editor" "$work/projects/$game" --new "$kind" --frames 3 ${ROSE_FLAGS:-}
  rm "$work/projects/$game/Scripts"/*.cs
  cp "$lua/$kind"/*.lua "$work/projects/$game/Scripts/"
done
show "$editor" "$work/projects/Smoke Lua 2D" --play --export "$work/exports" $flags 2>&1 | tee "$work/log.txt"
show "$work/exports/Smoke Lua 2D/Smoke Lua 2D$exe" $flags --capture "$frames/game-Lua.png" 2>&1 | tee -a "$work/log.txt"
show "$editor" "$work/projects/Smoke Lua Online" --play --players 2 --export-server "$work/exports" $online 2>&1 | tee -a "$work/log.txt"
grep -q "Player 2: Joined as client" "$work/log.txt" || { echo "two players did not meet in a game with scripts in Lua" >&2; exit 1; }
"$work/exports/Smoke Lua Online Server/Server$exe" run --key "$work/server.key" --port 0 --ticks 30 2>&1 | tee -a "$work/log.txt"
grep -q "Stopped after 30 ticks" "$work/log.txt" || { echo "the exported server with scripts in Lua did not run" >&2; exit 1; }
! grep -E "\[error\]|stopped:|\.lua" "$work/log.txt" || { echo "scripts in Lua went wrong" >&2; exit 1; }
dotnet build "$work/projects/Smoke Lua 2D" -nologo -v q
echo "PASS editor: scripts in Lua, in the editor, an exported game and an exported server"
"$python" -B scripts/check-frame.py editor2d "$frames/editor-2D.png" game2d "$frames/game-2D.png" game2d "$frames/game-Lua.png" game3d "$frames/game-3D.png" menu "$frames/menu-2D.png" menu "$frames/menu-3D.png" adventure "$frames/game-Adventure.png"
rm -rf "$work"
