# A server for a game in C#

These pages use `sandbox-server`, the server of the engine's online sample. That of [your own game in C#](../engine/networking.md) has the same commands. For a game from
Rose Editor, **File > Export server** makes one: see [Games online](../../docs/online.md#your-own-server).

The dedicated server is one file with no dependencies beyond a 64-bit Linux with glibc 2.34+ (Debian 12,
Raspberry Pi OS Bookworm or later, Ubuntu 22.04 or later). `scripts/rose-server.sh` installs it as a service on
any such machine; by hand it is:

```sh
scripts/publish-server.sh linux-x64                      # or linux-arm64 for a Raspberry Pi
./sandbox-server keygen --out server.key                 # on the server, once; keep it secret
./sandbox-server run --key server.key --port 7777        # let UDP 7777 through to it
./sandbox-server token --key server.key                  # one per player (tokens last 24 h by default; --hours)
Sandbox --connect <server address>:7777 --token rose1....  # on each player's machine
```

Whoever holds `server.key` can mint tokens, so it never leaves the server. To let players make accounts and sign in
instead of sending each a token, see [accounts](accounts.md). Each player needs a client from the same commit as the server.

## Getting the clients

See [the downloads](../downloads.md). Unpack the whole folder; the game needs the `Built` folder and the SDL library next to it.
Then, in a terminal in the folder that holds the game:

```sh
.\Sandbox.exe --connect 203.0.113.25:7777 --token rose1....                              # Windows (PowerShell)
./Sandbox.app/Contents/MacOS/Sandbox --connect 203.0.113.25:7777 --token rose1....       # Mac
chmod +x Sandbox && ./Sandbox --connect 203.0.113.25:7777 --token rose1....              # Linux
```

WASD moves, Space waves, Esc quits.

## Getting the server

Every CI run on GitHub uploads `sandbox-server-linux-x64` and
`sandbox-server-linux-arm64` (**Actions** tab → latest run of `ci` on `main` → **Artifacts**; each downloads as
a zip holding the one file). To build it yourself on Linux: `scripts/publish-server.sh linux-x64`, or for a Pi,
`scripts/setup-arm64-cross.sh` once (Ubuntu 24.04 x64) and then `scripts/publish-server.sh linux-arm64`.
