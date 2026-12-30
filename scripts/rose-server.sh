#!/usr/bin/env bash
# Run the Sandbox zone server as a service on any systemd Linux box: a Raspberry Pi, a cloud VM, a spare PC.
# Copy this script and the sandbox-server binary for the machine (linux-arm64 for a Pi, linux-x64 otherwise)
# to it, then:
#
#   sudo ./rose-server.sh install ./sandbox-server [port]   install or update; makes the key once; starts on boot
#
# After that the script is installed as `rose-server`:
#
#   rose-server token [hours]    mint a connect token for one player (default 24 h)
#   sudo rose-server accounts on [--new-accounts no]   let players make accounts and sign in, on TCP with the same port
#   sudo rose-server accounts off
#   rose-server backup                       accounts and what players have, as one file in this folder (one is also kept each day)
#   sudo rose-server restore FILE            put a backup back; the accounts there are now are set aside
#   rose-server accounts [--ban NAME [--reason TEXT] | --unban NAME | --new-password NAME | --delete NAME]   or list them
#   rose-server status           is it running, plus the last few log lines
#   rose-server logs             follow the log: joins, leaves, tick stats every 10 s (Ctrl+C stops following)
#   rose-server restart | stop | start
#   rose-server uninstall        remove the service, the binary and the key (old tokens stop working). If there are player
#                                accounts it stops and says so; uninstall --delete-accounts removes them too
#
# Everything lives in /opt/rose (binary) and /var/lib/rose (server.key, accounts, and options for the server), run by a `rose` system user.
set -euo pipefail

bin=/opt/rose/sandbox-server
home=/var/lib/rose
key="$home/server.key"
unit=/etc/systemd/system/rose-zone.service

as_root() { if [[ $EUID -eq 0 ]]; then "$@"; else sudo "$@"; fi; }
need_install() { [[ -x "$bin" ]] || { echo "not installed yet: sudo $0 install ./sandbox-server" >&2; exit 1; }; }

cmd="${1:-help}"
shift || true
case "$cmd" in
  install)
    src="${1:-}"
    port="${2:-7777}"
    [[ -f "$src" ]] || { echo "usage: sudo $0 install ./sandbox-server [port]" >&2; exit 2; }
    [[ "$port" =~ ^[0-9]+$ && "$port" -ge 1 && "$port" -le 65535 ]] || { echo "port must be 1 to 65535" >&2; exit 2; }
    [[ $EUID -eq 0 ]] || { echo "run install with sudo" >&2; exit 1; }
    machine="$(uname -m)"
    file_arch="$(od -An -t x1 -j 18 -N 2 "$src" | tr -d ' ')"   # ELF e_machine: 3e00 x86-64, b700 aarch64
    case "$machine:$file_arch" in
      x86_64:3e00 | aarch64:b700) ;;
      aarch64:3e00) echo "$src is the x64 build; this machine needs linux-arm64" >&2; exit 1 ;;
      x86_64:b700) echo "$src is the arm64 build; this machine needs linux-x64" >&2; exit 1 ;;
      armv7l:* | armv6l:*) echo "this is a 32-bit OS; the server needs a 64-bit one (Raspberry Pi OS 64-bit)" >&2; exit 1 ;;
      *) echo "warning: could not match $src to this $machine machine; trying anyway" >&2 ;;
    esac
    id rose >/dev/null 2>&1 || useradd --system --create-home --home-dir "$home" --shell /usr/sbin/nologin rose
    systemctl stop rose-zone 2>/dev/null || true
    if [[ -f "$bin" ]]; then cp -p "$bin" "$bin.before"; fi
    install -D -m 755 "$src" "$bin"
    if [[ ! -f "$key" ]]; then
      runuser -u rose -- "$bin" keygen --out "$key"
      chmod 600 "$key"
    fi
    [[ "$(realpath "$0")" == /usr/local/bin/rose-server ]] || install -m 755 "$0" /usr/local/bin/rose-server
    cat >"$unit" <<UNIT
[Unit]
Description=Rose Engine zone server
After=network-online.target
Wants=network-online.target

[Service]
User=rose
WorkingDirectory=$home
EnvironmentFile=-$home/options
ExecStart=$bin run --key $key --port $port --status 7780 \$ROSE_OPTIONS
Restart=always
RestartSec=2
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=$home
PrivateTmp=yes

[Install]
WantedBy=multi-user.target
UNIT
    systemctl daemon-reload
    systemctl enable rose-zone >/dev/null 2>&1
    systemctl restart rose-zone
    sleep 1
    if systemctl is-active --quiet rose-zone; then
      echo "rose-zone is running on UDP $port. Mint a token per player with: rose-server token"
    else
      journalctl -u rose-zone -n 20 --no-pager >&2
      echo "rose-zone failed to start (log above)" >&2
      if [[ -f "$bin.before" ]]; then
        mv "$bin.before" "$bin"
        systemctl restart rose-zone
        echo "the build that was there before is back" >&2
      fi
      exit 1
    fi
    ;;

  token)
    need_install
    hours="${1:-24}"
    as_root runuser -u rose -- "$bin" token --key "$key" --hours "$hours"
    ;;

  accounts)
    need_install
    case "${1:-}" in
      on)
        shift
        as_root tee "$home/options" >/dev/null <<<"ROSE_OPTIONS=\"--accounts $home/accounts --backups $home/backups $*\""
        as_root systemctl restart rose-zone
        sleep 1
        as_root journalctl -u rose-zone -n 20 --no-pager | grep "Players sign in" | tail -n 1 || { echo "it did not start; see: rose-server logs" >&2; exit 1; }
        ;;
      off)
        as_root rm -f "$home/options"
        as_root systemctl restart rose-zone
        echo "accounts are off; those there are stay in $home/accounts"
        ;;
      *) as_root runuser -u rose -- "$bin" accounts --accounts "$home/accounts" "$@" ;;
    esac
    ;;

  backup)
    need_install
    as_root test -d "$home/accounts" || { echo "there are no accounts to back up; see: rose-server accounts on" >&2; exit 1; }
    made="$(as_root runuser -u rose -- "$bin" backup --accounts "$home/accounts" --backups "$home/backups")"
    to="$(basename "$made")"
    (umask 077; as_root cat "$made" >"$to")
    echo "$PWD/$to"
    echo "keep it on another machine too, and to yourself: it holds the players' accounts"
    ;;

  restore)
    need_install
    [[ -f "${1:-}" ]] || { echo "which backup? rose-server restore FILE" >&2; exit 2; }
    as_root systemctl stop rose-zone
    aside=""
    if as_root test -d "$home/accounts"; then
      aside="$home/accounts-until-$(date +%Y-%m-%d-%H%M%S)"
      as_root test ! -e "$aside" || { sleep 1; aside="$home/accounts-until-$(date +%Y-%m-%d-%H%M%S)"; }
      as_root mv -T "$home/accounts" "$aside"
    fi
    as_root install -o rose -g rose -m 600 "$1" "$home/restore.zip"
    if as_root runuser -u rose -- "$bin" restore --accounts "$home/accounts" --from "$home/restore.zip"; then
      [[ -z "$aside" ]] || echo "those that were there are in $aside"
    else
      as_root rm -rf "$home/accounts"
      [[ -z "$aside" ]] || as_root mv -T "$aside" "$home/accounts"
      echo "nothing was restored; everything is as it was" >&2
      failed=1
    fi
    as_root rm -f "$home/restore.zip"
    as_root systemctl start rose-zone
    [[ -z "${failed:-}" ]] || exit 1
    as_root test -f "$home/options" || echo "now let the players in: sudo rose-server accounts on"
    ;;

  status)
    systemctl is-active rose-zone || true
    as_root journalctl -u rose-zone -n 5 --no-pager
    echo "more, from your computer: ssh -L 7780:localhost:7780 $(id -un)@$(hostname), then open http://localhost:7780"
    ;;

  logs)
    as_root journalctl -u rose-zone -n 50 -f
    ;;

  restart | stop | start)
    as_root systemctl "$cmd" rose-zone
    ;;

  uninstall)
    if as_root test -d "$home/accounts" && [[ "${1:-}" != --delete-accounts ]]; then
      echo "players have accounts in $home/accounts. Copy them away first, then: rose-server uninstall --delete-accounts" >&2
      exit 1
    fi
    as_root systemctl disable --now rose-zone 2>/dev/null || true
    as_root rm -f "$unit" "$bin" /usr/local/bin/rose-server
    as_root rm -rf "$home" /opt/rose
    as_root userdel rose 2>/dev/null || true
    as_root systemctl daemon-reload
    echo "removed"
    ;;

  *)
    sed -n '2,22p' "$0"
    [[ "$cmd" == help || "$cmd" == -h || "$cmd" == --help ]] || exit 2
    ;;
esac
