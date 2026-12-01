#!/usr/bin/env bash
# Run the Sandbox zone server on a Google Cloud e2-micro (the always-free VM). Needs the gcloud CLI, signed in
# (`gcloud init`), with a project that has billing turned on. Google Cloud Shell already has everything.
#
#   scripts/gcloud-server.sh create              make the VM (free-tier settings) and open the game port
#   scripts/gcloud-server.sh deploy [binary]     copy sandbox-server up, make the key once, (re)start the service
#   scripts/gcloud-server.sh token [hours]       mint a connect token for one player (default 24 h)
#   scripts/gcloud-server.sh address             the address players pass to --connect
#   scripts/gcloud-server.sh logs                follow the server log (Ctrl+C to stop following)
#   scripts/gcloud-server.sh status              is the VM running, and is the server up
#   scripts/gcloud-server.sh stop | start        stop the VM when nobody is testing (no IPv4 charge while stopped)
#   scripts/gcloud-server.sh delete              delete the VM, its disk and key, and the firewall rule
#
# Settings (environment variables):
#   ROSE_GCP_PROJECT  project id (default: gcloud's current project)
#   ROSE_GCP_ZONE     us-central1-a (free tier: a zone in us-central1, us-east1 or us-west1)
#   ROSE_VM           rose-zone
#   ROSE_PORT         7777 (UDP)
set -euo pipefail

zone="${ROSE_GCP_ZONE:-us-central1-a}"
vm="${ROSE_VM:-rose-zone}"
port="${ROSE_PORT:-7777}"
rule="rose-allow-udp-$port"
tag="rose-server"
project_flag=()
[[ -n "${ROSE_GCP_PROJECT:-}" ]] && project_flag=(--project "$ROSE_GCP_PROJECT")

case "${zone%-*}" in
  us-central1 | us-east1 | us-west1) ;;
  *) echo "warning: $zone is outside the free-tier regions (us-central1, us-east1, us-west1); the VM will be billed" >&2 ;;
esac

g() { gcloud ${project_flag[@]+"${project_flag[@]}"} "$@"; }
on_vm() { g compute ssh "$vm" --zone "$zone" --quiet --command "$1"; }

external_ip() {
  g compute instances describe "$vm" --zone "$zone" --format 'value(networkInterfaces[0].accessConfigs[0].natIP)'
}

cmd="${1:-help}"
shift || true
case "$cmd" in
  create)
    g services enable compute.googleapis.com
    if ! g compute firewall-rules describe "$rule" >/dev/null 2>&1; then
      g compute firewall-rules create "$rule" --network default --direction INGRESS --action ALLOW \
        --rules "udp:$port" --source-ranges 0.0.0.0/0 --target-tags "$tag" \
        --description "Rose Engine zone server (game traffic)"
    fi
    # Free tier: one e2-micro in us-central1/us-east1/us-west1 and 30 GB of *standard* persistent disk.
    # The console defaults to balanced disk, which is not free, so the disk type is spelled out here.
    g compute instances create "$vm" --zone "$zone" \
      --machine-type e2-micro \
      --image-family debian-12 --image-project debian-cloud \
      --boot-disk-type pd-standard --boot-disk-size 10GB \
      --tags "$tag"
    echo "VM $vm is up at $(external_ip). Next: scripts/gcloud-server.sh deploy"
    ;;

  deploy)
    binary="${1:-artifacts/sandbox-server-linux-x64/sandbox-server}"
    if [[ ! -f "$binary" ]]; then
      echo "no server binary at $binary: run scripts/publish-server.sh linux-x64 on Linux, or pass the path to a" >&2
      echo "sandbox-server from a release tarball (sandbox-server-linux-x64/sandbox-server)" >&2
      exit 1
    fi
    g compute scp "$binary" "$vm:/tmp/sandbox-server" --zone "$zone" --quiet
    on_vm "set -e
      id rose >/dev/null 2>&1 || sudo useradd --system --create-home --home-dir /var/lib/rose --shell /usr/sbin/nologin rose
      sudo install -D -m 755 /tmp/sandbox-server /opt/rose/sandbox-server && rm /tmp/sandbox-server
      if ! sudo test -f /var/lib/rose/server.key; then
        sudo -u rose /opt/rose/sandbox-server keygen --out /var/lib/rose/server.key
        sudo chmod 600 /var/lib/rose/server.key
      fi
      sudo tee /etc/systemd/system/rose-zone.service >/dev/null <<'UNIT'
[Unit]
Description=Rose Engine zone server
After=network-online.target
Wants=network-online.target

[Service]
User=rose
WorkingDirectory=/var/lib/rose
ExecStart=/opt/rose/sandbox-server run --key /var/lib/rose/server.key --port $port
Restart=always
RestartSec=2
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=/var/lib/rose
PrivateTmp=yes

[Install]
WantedBy=multi-user.target
UNIT
      sudo systemctl daemon-reload
      sudo systemctl enable rose-zone >/dev/null 2>&1
      sudo systemctl restart rose-zone
      sleep 1
      systemctl is-active rose-zone"
    echo "Server running. Players join with: Sandbox --connect $(external_ip):$port --token <scripts/gcloud-server.sh token>"
    ;;

  token)
    hours="${1:-24}"
    on_vm "sudo -u rose /opt/rose/sandbox-server token --key /var/lib/rose/server.key --hours $hours" | grep '^rose1'
    ;;

  address)
    echo "$(external_ip):$port"
    ;;

  logs)
    on_vm "sudo journalctl -u rose-zone -n 50 -f"
    ;;

  status)
    g compute instances describe "$vm" --zone "$zone" --format 'value(status)'
    on_vm "systemctl is-active rose-zone; sudo journalctl -u rose-zone -n 5 --no-pager" || true
    ;;

  stop)
    g compute instances stop "$vm" --zone "$zone"
    ;;

  start)
    g compute instances start "$vm" --zone "$zone"
    echo "The server starts with the VM. New address (it changes after a stop): $(external_ip):$port"
    ;;

  delete)
    g compute instances delete "$vm" --zone "$zone" --quiet
    g compute firewall-rules delete "$rule" --quiet || true
    ;;

  *)
    sed -n '2,19p' "$0"
    [[ "$cmd" == help || "$cmd" == -h || "$cmd" == --help ]] || exit 2
    ;;
esac
