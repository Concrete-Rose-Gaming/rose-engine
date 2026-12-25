#!/usr/bin/env bash
# The M3 gate on one machine, with the release binaries: a dedicated AOT server and two AOT clients
# (bots that walk and wave) join with connect tokens and must each see both players.
# Needs scripts/publish-server.sh and scripts/publish-sandbox.sh first. Headless Linux needs Xvfb + lavapipe.
#   scripts/two-players.sh [rid] [seconds]
# ROSE_SERVER and ROSE_CLIENT point it at executables somewhere else (scripts/smoke-package.sh does).
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
seconds="${2:-8}"
server="${ROSE_SERVER:-artifacts/sandbox-server-$rid/sandbox-server}"
client="${ROSE_CLIENT:-artifacts/sandbox-$rid/Sandbox}"
work="$(mktemp -d)"
trap 'kill $(jobs -p) 2>/dev/null || true; rm -rf "$work"' EXIT
port=$((20000 + RANDOM % 20000))

"$server" keygen --out "$work/server.key" >/dev/null
"$server" run --key "$work/server.key" --port "$port" --bind 127.0.0.1 >"$work/server.log" 2>&1 &
sleep 0.5

run_client() {
  local name="$1" token
  token="$("$server" token --key "$work/server.key" --hours 1)"
  local cmd=("$client" --connect "127.0.0.1:$port" --token "$token" --bot --seconds "$seconds" --size 640x360 --net-loss 0.05 --net-delay 30)
  if [[ "$(uname)" == Linux && -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
    xvfb-run -a -s "-screen 0 640x360x24" "${cmd[@]}" >"$work/$name.log" 2>&1 &
  else
    "${cmd[@]}" >"$work/$name.log" 2>&1 &
  fi
}
run_client alice
run_client bob
wait $(jobs -p | tail -n 2) || true
kill %1 2>/dev/null || true
wait %1 2>/dev/null || true

ok=0
for name in alice bob; do
  echo "--- $name"; grep -E "Joined|Players in view|net:|Session|error|Disconnected" "$work/$name.log" | tail -n 6 || true
  if grep -q "Players in view: 2" "$work/$name.log" && grep -Eq "waves [1-9]" "$work/$name.log"; then echo "PASS $name saw both players and their waves"; else echo "FAIL $name"; ok=1; fi
done
echo "--- server"; grep -E "Connected|joined|left|error|warn" "$work/server.log" | tail -n 8 || true
exit $ok
