# On a Raspberry Pi at home

Plenty for a handful of players. Any Pi with a 64-bit CPU (Zero 2 W, 3, 4, 5) running **64-bit** Raspberry Pi
OS (Lite is fine): `uname -m` on the Pi must print `aarch64`. Wired Ethernet beats Wi-Fi for a game server.

## 1. Install

Copy the arm64 binary and the script to the Pi (`scp` is built into Windows 10+, macOS and
Linux; use your Pi's user name and host name), then install on the Pi:

```sh
scp sandbox-server scripts/rose-server.sh pi@raspberrypi.local:    # from your computer
ssh pi@raspberrypi.local                                            # then, on the Pi:
sudo ./rose-server.sh install ./sandbox-server                      # service starts now and on every boot
rose-server token                                                   # once per player; send each their token
```

`rose-server status`, `logs`, `restart` and `uninstall` manage it from then on; to ship a new build, copy the new
binary over and run `install` again (the key, and so the tokens, stay valid). Raspberry Pi OS has no firewall by
default; if you turned on `ufw`, also run `sudo ufw allow 7777/udp`.

## 2. Let the other player in

The Pi sits behind your router, so the router has to pass UDP 7777 to it.

1. On the Pi, `hostname -I` prints its home-network address (say `192.168.1.50`). In the router's admin page
   (often <http://192.168.1.1> or <http://192.168.0.1>, or the ISP's app), find **DHCP reservation** (or
   "static lease" / "reserved IP") and pin that address to the Pi, so it doesn't change.
2. Find **port forwarding** (also called "virtual server", "NAT" or "gaming"; ISP apps usually have it under
   advanced network settings). Add: protocol **UDP** (both UDP and TCP if the server has accounts), external port **7777**, internal IP
   the Pi's address, internal port **7777**.
3. On the Pi, `curl -4 ifconfig.me` prints your public address. The remote player connects to that:
   `Sandbox --connect 203.0.113.25:7777 --token ...`. The player at home connects to the Pi's home address
   instead (`192.168.1.50:7777`); many routers can't loop a public address back inside.

## If a player can't connect

Run `rose-server logs` on the Pi while they try. A line like
`Refused <address>: <reason>` means the packets arrive but the join is turned away: their token is over 24 hours
old, or their client and the server come from different commits. No line at all means the packets never reach
the Pi: check the port forward, then compare the router's own **WAN / Internet IP** (on its status page) with
what `ifconfig.me` printed. If they differ, or the WAN IP starts with `100.64`–`100.127`, `10.`, `172.16`–`172.31`
or `192.168.`, your ISP shares one public address among many homes (**CGNAT**, common on cellular, satellite
and fibre ISPs) and port forwarding can't work. Then either ask the ISP for a public IPv4 (some do it free),
or put both players and the Pi on [Tailscale](https://tailscale.com) (free for personal use; the remote player
connects to the Pi's `100.x` Tailscale address and nothing needs forwarding).

Home addresses change now and then (usually after a router restart), so check `ifconfig.me` before a session.
The server only lets in holders of a sealed token, or players who sign in if it has accounts, but keep the Pi updated
(`sudo apt update && sudo apt full-upgrade`) and delete the port forward when you are done testing.
