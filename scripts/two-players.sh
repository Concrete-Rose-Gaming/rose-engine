#!/usr/bin/env bash
# The M3 gate on one machine, with the release binaries: a dedicated AOT server and two AOT clients
# (bots that walk and wave) join with connect tokens and must each see both players.
# Needs scripts/publish-server.sh and scripts/publish-sandbox.sh first. Headless Linux needs Xvfb + lavapipe.
#   scripts/two-players.sh [rid] [seconds] [rooms|accounts]
# "rooms" runs the server with private rooms: alice creates one, bob joins it with the code alice was given.
# "accounts" has each make an account on the server and sign in, instead of being given a token; afterwards the
# server's own commands list, ban and delete them.
# ROSE_SERVER and ROSE_CLIENT point it at executables somewhere else (scripts/smoke-package.sh does).
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
seconds="${2:-8}"
mode="${3:-zone}"
[[ "$mode" == zone || "$mode" == rooms || "$mode" == accounts ]] || { echo "usage: $0 [rid] [seconds] [rooms|accounts]" >&2; exit 2; }
server="${ROSE_SERVER:-artifacts/sandbox-server-$rid/sandbox-server}"
client="${ROSE_CLIENT:-artifacts/sandbox-$rid/Sandbox}"
work="$(mktemp -d)"
trap 'kill $(jobs -p) 2>/dev/null || true; rm -rf "$work"' EXIT
port=$((20000 + RANDOM % 20000))

"$server" keygen --out "$work/server.key" >/dev/null
server_flags=() # expanded with ${x[@]+...} below: macOS bash 3.2 calls an empty array unset
[[ "$mode" == rooms ]] && server_flags=(--rooms 4)
[[ "$mode" == accounts ]] && server_flags=(--accounts "$work/accounts")
"$server" run --key "$work/server.key" --port "$port" --bind 127.0.0.1 ${server_flags[@]+"${server_flags[@]}"} >"$work/server.log" 2>&1 &
sleep 0.5

run_client() {
  local name="$1"
  shift
  local join
  if [[ "$mode" == accounts ]]; then join=(--connect "127.0.0.1:$port#$code" --new-account "$name")
  else join=(--connect "127.0.0.1:$port" --token "$("$server" token --key "$work/server.key" --hours 1)"); fi
  local cmd=("$client" "${join[@]}" --bot --seconds "$seconds" --size 640x360 --net-loss 0.05 --net-delay 30 "$@")
  if [[ "$(uname)" == Linux && -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
    xvfb-run -a -s "-screen 0 640x360x24" "${cmd[@]}" >"$work/$name.log" 2>&1 &
  else
    "${cmd[@]}" >"$work/$name.log" 2>&1 &
  fi
}
if [[ "$mode" == rooms ]]; then
  run_client alice --name Alice --create-room
  code=""
  for _ in $(seq 50); do
    code="$(sed -n 's/.*Room \([B-Z2-9]\{5\}\):.*/\1/p' "$work/alice.log" 2>/dev/null | head -n 1)"
    [[ -n "$code" ]] && break
    sleep 0.1
  done
  [[ -n "$code" ]] || { echo "FAIL alice got no room code"; cat "$work/alice.log" "$work/server.log"; exit 1; }
  echo "alice's room is $code"
  run_client bob --name Bob --room "$code"
else
  if [[ "$mode" == accounts ]]; then
    export ROSE_PASSWORD="correct horse battery"
    for _ in $(seq 50); do
      code="$(sed -n 's/.*this server>:[0-9]*#\([0-9A-Z]*\).*/\1/p' "$work/server.log")"
      [[ -n "$code" ]] && break
      sleep 0.1
    done
    [[ -n "$code" ]] || { echo "FAIL the server printed no code"; cat "$work/server.log"; exit 1; }
  fi
  run_client alice
  run_client bob
fi
wait $(jobs -p | tail -n 2) || true
if [[ "$mode" == accounts ]]; then
  # From another process, while the server runs.
  accounts() { "$server" accounts --accounts "$work/accounts" "$@"; }
  accounts --ban alice --reason "testing" && accounts --delete bob && accounts | tee "$work/list"
  # Of a deleted account an empty file stays, so that a server that still has its player doesn't save them again: only what has something in it counts.
  # -eq, not ==: the Mac's wc puts spaces before the number.
  [[ $(find "$work/accounts/saves" -type f -size +0 | wc -l) -eq 1 && -z $(find "$work/accounts/saves" -name '*.deleted' -size +0) ]] || { echo "FAIL alice should have something saved, and bob nothing"; ls "$work/accounts/saves"; exit 1; }
  if grep -q "alice.*BANNED testing" "$work/list" && grep -q "^1 account" "$work/list"; then echo "PASS accounts were listed, banned and deleted"; else echo "FAIL accounts"; exit 1; fi
fi
kill %1 2>/dev/null || true
wait %1 2>/dev/null || true

ok=0
if [[ "$mode" == accounts ]] && ! grep -q "Signed in as alice" "$work/alice.log"; then echo "FAIL alice did not sign in"; ok=1; fi
for name in alice bob; do
  echo "--- $name"; grep -E "Joined|Signed in|Room|Players in view|net:|Session|error|Disconnected" "$work/$name.log" | tail -n 6 || true
  if grep -q "Players in view: 2" "$work/$name.log" && grep -Eq "waves [1-9]" "$work/$name.log"; then echo "PASS $name saw both players and their waves"; else echo "FAIL $name"; ok=1; fi
done
echo "--- server"; grep -E "Connected|account|[Rr]oom|joined|left|error|warn" "$work/server.log" | tail -n 8 || true
exit $ok
