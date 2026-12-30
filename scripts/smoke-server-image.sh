#!/usr/bin/env bash
# Runs the image that scripts/server-image.sh built, as README says to, and fills it with bots.
#   scripts/smoke-server-image.sh [name]      (name: rose-server)
set -euo pipefail
name="${1:-rose-server}"
box="rose-smoke-$$"
trap 'docker rm -f "$box" >/dev/null 2>&1 || true; docker volume rm "$box" >/dev/null 2>&1 || true' EXIT
docker run --rm -v "$box:/data" "$name" keygen --out server.key
docker run -d --name "$box" -v "$box:/data" --read-only "$name" run --key server.key --accounts accounts --backups backups --status 0.0.0.0:7780 >/dev/null
sleep 2
docker exec "$box" /sandbox-server bots --key server.key --count 20 --seconds 8
docker exec "$box" /sandbox-server backup --accounts accounts --backups backups
docker stop "$box" >/dev/null
docker logs "$box" 2>&1 | tail -n 4
# Not with grep -q: it stops at the first match, and "docker logs" then fails because nobody reads the rest.
docker logs "$box" 2>&1 | grep "Backup made" >/dev/null || { echo "FAIL the server made no backup"; exit 1; }
[[ "$(docker inspect "$box" --format '{{.State.ExitCode}}')" == 0 ]] || { echo "FAIL the server did not stop well"; exit 1; }
echo "PASS the server runs in a container"
