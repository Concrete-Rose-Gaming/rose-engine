# Rose Engine

A small, opinionated C# game engine on SDL3 and SDL_GPU, built for shipping 2D creature games to
desktop (Windows, macOS, Linux). The design lives in the *Game Engine Design — C# on SDL3* doc; this repo follows it.

## Layout

| Path | What it is |
| --- | --- |
| `src/Rose.Core` | No SDL, no GPU: handles, time, projection math, binary asset formats, logging |
| `src/Rose.Sim` | No SDL: sparse-set entity world, NetIds, replicated components, snapshot delta codec, headless loop |
| `src/Rose.Net` | No SDL: the transport. LiteNetLib under connect tokens and AES-GCM, snapshot fragments, RPC framing, input stream |
| `src/Rose.Server` | No SDL: hosts a zone (the game's rules, players joining, one input per player per tick) and the server command line |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, sprite batcher, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite shaders) |
| `src/Rose.Tools` | Developer tools (F1): Dear ImGui on SDL_GPU, entity inspector, stats, asset browser. Dev builds only |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Rose.Generators` | Roslyn source generator: serializers for `[Replicated]` components, field visitors for the inspector |
| `tools/Forge` | Content pipeline (`forge`): Aseprite and PNG import, atlas packing, shaders; cached, parallel, typed accessors, size report |
| `games/Sandbox` | Test game client: draws what replication delivers |
| `games/Sandbox.Sim` | Test game simulation: replicated components, RPC messages, movement, the zone rules |
| `games/Sandbox.Server` | Test game dedicated server (`sandbox-server`): headless, Native AOT |
| `tests/Rose.Tests` | Unit tests (xUnit) |
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Sim` <- `Rose.Net` <- `Rose.Server` <- game simulation <- game client (and the
game's dedicated server), and `Rose.Core` <- `Rose.Engine` <- game client.
The simulation never references SDL, so the headless server runs exactly the code the client does. Forge depends only on `Rose.Core`.

## Requirements

- .NET 10 SDK (`apt install dotnet-sdk-10.0`, plus `dotnet-sdk-aot-10.0` and `clang` for Native AOT)
- A Vulkan, D3D12 or Metal GPU. Headless Linux works with Mesa lavapipe (`mesa-vulkan-drivers`) and `xvfb`.

SDL3, SDL_shadercross and DXC all come from NuGet; there is nothing native to build by hand.

## Run it

```sh
scripts/run-sandbox.sh                 # build content + code, open the Sandbox in listen mode (WASD moves, Space waves, Esc quits)
scripts/smoke.sh                       # headless: render 30 frames (with and without the tools), check pixels
dotnet test tests/Rose.Tests           # unit tests, including two real clients on one zone over loopback UDP
scripts/publish-sandbox.sh linux-x64   # Native AOT client into artifacts/ (add "tools" to keep F1)
scripts/publish-server.sh linux-x64    # Native AOT dedicated server into artifacts/ (one ~3 MB file)
scripts/two-players.sh                 # the M3 gate on one machine: AOT server + two AOT bot clients must see each other
scripts/gcloud-server.sh help         # the M3 gate across networks: run the server on a free Google Cloud VM (see below)
artifacts/sandbox-linux-x64/Sandbox --headless --ticks 200   # no window: 1,000-entity replication benchmark
```

With no flags the Sandbox runs in **listen mode**: it hosts the zone in-process on a loopback UDP port and joins
it through the real transport. Other flags (they work under the dev host too):

| Flag | What it does |
| --- | --- |
| `--listen 7777 --key server.key` | Listen mode open to others on UDP 7777 |
| `--connect HOST:7777 --token rose1....` | Join a dedicated server or a listen host |
| `--connect HOST:7777 --key server.key` | Same, minting its own token from the key (dev only) |
| `--net-loss 0.2 --net-delay 100` | Drop 20% and delay 100 ms of outgoing unreliable packets |
| `--bot` | Walk in circles and wave on its own (testing, load) |
| `--dev-tools`, `--seconds N` | Open F1 tools at startup; quit after N seconds |

### Two players on a cloud server

```sh
scripts/publish-server.sh linux-x64                      # copy artifacts/sandbox-server-linux-x64/sandbox-server to the VM
./sandbox-server keygen --out server.key                 # on the VM, once; keep it secret
./sandbox-server run --key server.key --port 7777        # open UDP 7777 in the VM's firewall
./sandbox-server token --key server.key                  # one per player (tokens last 24 h by default; --hours)
Sandbox --connect <vm address>:7777 --token rose1....    # on each player's machine
```

Tokens stand in for the login service until M4: whoever holds `server.key` can mint them, so it never leaves the VM.

### On Google Cloud (free tier)

`scripts/gcloud-server.sh` does all of the above on Google Cloud's always-free VM. What is free (checked
December 2026; Google can change it with 30 days' notice): one **e2-micro** VM in **us-central1, us-east1 or
us-west1**, **30 GB of standard persistent disk**, and **1 GB of outbound traffic a month** from North America.
What is not: the VM's **external IPv4 address**, about $0.005 an hour (about $3.65 a month if it never stops;
nothing while the VM is stopped), **balanced disk** (the console's default), and traffic past 1 GB. Two players
use a small part of a gigabyte per hour of play. During the 90-day trial the $300 credit covers all of it.

**1. Account (once, in the browser).**

1. Go to <https://cloud.google.com/free>, choose **Get started for free**, sign in with a Google account and
   add a card. This starts the 90-day, $300 trial and creates a billing account. Nothing is charged unless you
   later choose to upgrade to a paid account.
2. In the console (<https://console.cloud.google.com>), open the project picker at the top, choose
   **New project**, name it (say `rose-engine`), and create it. Billing is linked to it automatically.
3. Set a safety net: **Billing → Budgets & alerts → Create budget**, scope it to the project, amount **$5**,
   keep the 50/90/100% email alerts. (A budget only emails; it does not stop anything.)
4. Before the trial ends, decide: upgrade to a paid account (**Billing → Upgrade**) to keep the VM, or let it
   lapse. If it lapses, the VM stops and is deleted 30 days later.

**2. Shell.** Click the **Activate Cloud Shell** button (the `>_` icon, top right). It is a free Linux shell in
the browser with `gcloud` already signed in. Point it at the project and upload two files with the **⋮ →
Upload** menu: `scripts/gcloud-server.sh` from this repo and the server binary (`sandbox-server` from
`scripts/publish-server.sh linux-x64` on Linux, the `sandbox-server-linux-x64` artifact of the latest CI run on
GitHub's **Actions** tab, or a release tarball's `sandbox-server-linux-x64/` folder).
Running from your own machine works too: install the gcloud CLI and run `gcloud init` first.

```sh
gcloud config set project rose-engine                    # your project id (shown in the project picker)
chmod +x gcloud-server.sh
./gcloud-server.sh create                                 # e2-micro, us-central1-a, 10 GB standard disk, Debian 12, UDP 7777 open
./gcloud-server.sh deploy ./sandbox-server                # installs it as a service that starts on boot and restarts if it crashes
./gcloud-server.sh token                                  # run once per player; send each player their token
./gcloud-server.sh address                                # e.g. 34.123.45.67:7777
```

Each player then runs `Sandbox --connect 34.123.45.67:7777 --token rose1....` with a client built for their
OS (`scripts/publish-sandbox.sh` on that OS). The first `create` asks to enable the Compute Engine API; the
first `deploy` makes an SSH key (just press Enter at the passphrase prompt if you like).

**3. Day to day.**

| Command | What it does |
| --- | --- |
| `./gcloud-server.sh logs` | Follow the server log: joins, leaves, tick stats every 10 s |
| `./gcloud-server.sh status` | Whether the VM and the server are running |
| `./gcloud-server.sh deploy ./sandbox-server` | Ship a new build (players need the matching client build); the key and tokens stay valid |
| `./gcloud-server.sh stop` | Stop the VM when nobody is testing: no CPU or IPv4 charges while stopped |
| `./gcloud-server.sh start` | Start it again; the server comes up on its own, but the **address changes**, so re-run `address` |
| `./gcloud-server.sh delete` | Delete the VM, its disk (and the key) and the firewall rule: nothing left to bill |

Settings come from `ROSE_GCP_ZONE` (default `us-central1-a`), `ROSE_VM` (`rose-zone`), `ROSE_PORT` (`7777`)
and `ROSE_GCP_PROJECT`. In the console the VM is under **Compute Engine → VM instances**; if you ever make one
by hand there, pick **e2-micro**, a free region, and change the boot disk to **Standard persistent disk**.
If players cannot connect, check `status`, that their token is under 24 hours old, and that client and server
come from the same commit (the server log shows `Refused <address>: <reason>` for each turned-away join).

## How the pieces fit

- **Game in its own assembly.** A game implements `IGame` and marks it with `[assembly: RoseGame(typeof(MyGame))]`.
  In development the host loads it into a collectible context (hot reload lands in milestone 3).
  For release, build the game with `-p:RoseStatic=true`: it becomes its own Native AOT executable with the
  engine linked in.
- **Handles, not references.** Assets are reached through `Handle<T>` (index + generation). Stale handles are detected.
- **No reflection serialization.** Every asset format is hand-written binary (`Rose.Core/Formats`).
- **2D is 3D with constraints.** One camera with an orthographic flag; sprites are quads with a z for sorting.
  Clip space is SDL_GPU's left-handed convention, +y up.
- **Forge.** `forge build --content Engine=... --content Game=... --out Built`. Each source asset gets a `.meta`
  sidecar holding a stable GUID and its import settings; **commit the .meta files**. Imports are cached on
  hash(source, importer version, settings). Shaders are HLSL, compiled by DXC to SPIR-V and DXIL and by
  SDL_shadercross to MSL, with the resource layout recorded from reflection. Forge also writes
  `Assets.g.cs`, so `Assets.Sprites.Rosebud` is checked at compile time, and fails the build past `--budget-mb`.
- **Sprites and atlases.** Drop `.aseprite` / `.ase` files (or PNG strips) into content. Forge flattens every
  frame the way Aseprite exports it (visible layers, opacity, blend modes, linked cels, z-index), keeps the
  tags (forward, reverse, ping-pong, repeat counts) and takes the pivot from a slice named `pivot` or from
  `pivot = x, y` in the `.meta`. Sprites whose `.meta` says `atlas = creatures` are trimmed, deduplicated and
  packed together (MaxRects, 1 px edge extrusion, pages up to `atlas_size`, default 2048), so a hundred
  creatures draw in a handful of batches. A PNG becomes a sprite when its `.meta` names an atlas or sets
  `frame_width` / `frame_height` (and `frame_ms`). At runtime `assets.LoadSprite(id)` gives a `SpriteSheet`;
  `sheet.FrameAt(tag, seconds)` picks the frame and `renderer.Sprites.Draw(sheet, frame, position)` draws it
  around its pivot. Playback is a pure function of time (`SpriteAnimation`), so it needs no per-entity state.
- **Developer tools.** In Debug builds (`RoseTools=true`) a game calls `DevTools.Attach(context)` under
  `#if ROSE_DEV`, registers its worlds with `AddWorld` and its components with the generated
  `InspectableComponents.Register(tools.Inspectors)`, and gets an entity inspector (edit any field of any
  `[Replicated]` or `[Inspect]` component live; server edits replicate), frame and network stats, an asset
  browser that previews textures, atlas pages and animated sprites, and `AddPanel` for its own windows.
  Engine overlays (`IOverlay`) draw after the sprites and see input first. Release builds leave all of it out.
- **Fixed timestep.** Simulate in `FixedUpdate` with `Time.Fixed`; draw in `Render` and interpolate with `Time.Alpha`.
  The MMO server ticks at 20 Hz (`EngineOptions.TickRate`, `--tick-rate`); `HeadlessLoop` runs a simulation with
  no window and logs when it falls behind instead of dropping ticks silently.
- **Entities.** `World` stores components as plain structs in one sparse set per type; `world.Query<A, B>()` hands
  out refs into the dense arrays. Destroying the visited entity inside a query is safe; other structural changes
  go through a `CommandBuffer`.
- **Network identity.** A replicated entity has a server-assigned `NetId`, separate from its local index, so
  client and server worlds can differ. `NetOwner` on the server marks which client owns an entity.
- **Replication.** Mark a component `[Replicated]` (optionally `Scope = OwnerOnly` or `ServerOnly`) and make it
  `partial`; the generator writes its delta encoder, quantization (`[Quantize(1f / 16)]`), equality and layout
  hash, plus a `ReplicatedComponents.Register(schema)` per assembly. `ServerReplicator` encodes each tick against
  the client's last acknowledged snapshot; `ClientReplicator` decodes into the client world, spawning and
  destroying entities by NetId. Compare `ReplicationSchema.Fingerprint` in the handshake.
- **Transport.** `Rose.Net` runs on LiteNetLib (UDP; reliable ordered and unreliable channels). A client joins
  with a **connect token**: the login service (until M4, `sandbox-server token`) seals the account id, an expiry
  and two session keys with AES-256-GCM under a secret only it and the zone servers hold. The server checks the
  protocol id, the build (replication and RPC schema fingerprints), the seal and the expiry. Each connection
  attempt brings a fresh random salt, and both sides derive that session's keys from the token's keys and the
  salt (HKDF-SHA256), so a reconnect never reuses a nonce and packets recorded in one session mean nothing in
  another. The client joins only once its first encrypted message (Hello) proves it holds the keys, so a replayed
  connect request opens nothing; a newer authenticated session with the same token replaces the older one.
  Every payload is then AES-GCM encrypted per direction, with a per-lane nonce counter and replay protection
  (exact order on the reliable lane, a 1,024-packet window on the unreliable one). Packets that fail
  authentication are dropped silently and never get anyone kicked. Clients are rate limited (messages and raw
  bytes) and dropped on anything malformed. LiteNetLib's own headers
  (acks, pings) are not encrypted, so an on-path attacker can disrupt a session but not read or forge game data.
- **Snapshots on the wire.** Each tick the server encodes every client's delta and cuts it into unreliable
  packets of at most the path MTU (up to 255 per snapshot); the client reassembles, applies and acks. A lost
  piece costs one snapshot, and the next is still a delta against the last acknowledged one.
- **RPCs.** Mark a `partial struct` `[ServerRpc]` (client to server) or `[ClientRpc]` (server to client),
  optionally `Delivery = RpcDelivery.Unreliable`; the generator writes its serializer (same field types and
  `[Quantize]` as components) and an `RpcMessages.Register(schema)` per assembly. Handle with
  `server.Rpcs.On<Wave>((sender, in Wave w) => ...)` and send with `client.Send(new Wave())` or
  `server.Broadcast(new Waved { ... })`. A server only ever accepts `[ServerRpc]` types, and only those it handles.
- **Input and prediction.** The client pushes one input per tick into an `InputSender<T>`; each packet repeats
  every input the server has not confirmed. The server's `InputQueue<T>` applies at most one per player per tick
  (extra inputs are skipped, never applied twice, so flooding buys no speed) and every snapshot says which input
  it had processed. The client resets its own creature to the server's position as of that input and replays the
  rest with the same movement code (`PlayerMovement.Apply`, fixed step, results rounded to the wire's 1/16 px), so
  without loss there is nothing to correct; any difference is eased out over a few frames. Everyone else is
  drawn two ticks in the past, blended between the snapshots either side (`InterpolationClock`,
  `ClientReplicator.TryGetBracket`).
- **Zones.** A game implements `IZoneRules<TInput>` (spawn and despawn a player, apply an input, plus its
  simulation). `ZoneServer<TInput>` runs it: under the headless loop as a dedicated server, or ticked from the
  client's `FixedUpdate` in listen mode. `ZoneServerCli.Run` gives every game's server the same `keygen`,
  `token` and `run` commands.
- **Typed input.** Declare actions once (`context.Input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W)`,
  `context.Input.Button("Wave").Bind(Key.Space)`) and read them in `FixedUpdate`. Keys are physical positions;
  a press is latched until a tick takes it; keys the dev tools capture never reach the game.

## Milestones

The MMO pivot plan sets the order; each milestone closes on a gate.

1. **Sprite on screen** (done): window, SDL_GPU sprite batcher, handles, fixed step, `IGame` boundary, Forge with cache.
2. **Network-ready entity world** (done): `Rose.Sim`, sparse-set ECS, NetIds, `[Replicated]` and the
   generator, delta snapshots, headless loop, Aseprite importer, atlas packing, ImGui inspector.
   Gate (passing): a 1,000-entity world serializes, takes a delta, and comes back identical.
3. **Two players in one zone** (done): `Rose.Net` on LiteNetLib with connect tokens and AES-GCM, RPCs,
   snapshot fragmentation, `Rose.Server` and an AOT dedicated server, listen mode, prediction, interpolation,
   typed input. Gate: two players on different networks move together in one zone on a cloud server (on one
   machine, `scripts/two-players.sh` runs it in CI). Game hot reload moves to a later milestone.
4. Accounts and persistence. 5. Scale (interest management, bots). 6. The game on the server. 7. Launch (desktop).
