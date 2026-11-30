# Rose Engine

A small, opinionated C# game engine on SDL3 and SDL_GPU, built for shipping 2D creature games to
desktop (Windows, macOS, Linux). The design lives in the *Game Engine Design — C# on SDL3* doc; this repo follows it.

## Layout

| Path | What it is |
| --- | --- |
| `src/Rose.Core` | No SDL, no GPU: handles, time, projection math, binary asset formats, logging |
| `src/Rose.Sim` | No SDL: sparse-set entity world, NetIds, replicated components, snapshot delta codec, headless loop |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, sprite batcher, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite shaders) |
| `src/Rose.Tools` | Developer tools (F1): Dear ImGui on SDL_GPU, entity inspector, stats, asset browser. Dev builds only |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Rose.Generators` | Roslyn source generator: serializers for `[Replicated]` components, field visitors for the inspector |
| `tools/Forge` | Content pipeline (`forge`): Aseprite and PNG import, atlas packing, shaders; cached, parallel, typed accessors, size report |
| `games/Sandbox` | Test game client: draws what replication delivers |
| `games/Sandbox.Sim` | Test game simulation (server side rules and replicated components) |
| `tests/Rose.Tests` | Unit tests (xUnit) |
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Sim` <- game simulation <- game client, and `Rose.Core` <- `Rose.Engine` <- game client.
The simulation never references SDL, so the headless server runs exactly the code the client does. Forge depends only on `Rose.Core`.

## Requirements

- .NET 10 SDK (`apt install dotnet-sdk-10.0`, plus `dotnet-sdk-aot-10.0` and `clang` for Native AOT)
- A Vulkan, D3D12 or Metal GPU. Headless Linux works with Mesa lavapipe (`mesa-vulkan-drivers`) and `xvfb`.

SDL3, SDL_shadercross and DXC all come from NuGet; there is nothing native to build by hand.

## Run it

```sh
scripts/run-sandbox.sh                 # build content + code, open the Sandbox window (Esc quits)
scripts/smoke.sh                       # headless: render 30 frames (with and without the tools), check pixels
dotnet test tests/Rose.Tests           # unit tests
scripts/publish-sandbox.sh linux-x64   # Native AOT release build into artifacts/ (add "tools" to keep F1)
artifacts/sandbox-linux-x64/Sandbox --headless --ticks 200   # no window: 1,000-entity server + replication
```

The Sandbox client takes `--net-loss 0.2 --net-delay 3` to put a lossy, laggy link between its in-process
server and client, and `--dev-tools` opens the developer tools at startup (F1 toggles them).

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

## Milestones

The MMO pivot plan sets the order; each milestone closes on a gate.

1. **Sprite on screen** (done): window, SDL_GPU sprite batcher, handles, fixed step, `IGame` boundary, Forge with cache.
2. **Network-ready entity world** (done): `Rose.Sim`, sparse-set ECS, NetIds, `[Replicated]` and the
   generator, delta snapshots, headless loop, Aseprite importer, atlas packing, ImGui inspector.
   Gate (passing): a 1,000-entity world serializes, takes a delta, and comes back identical.
3. Two players in one zone: `Rose.Net` on LiteNetLib, `Rose.Server`, listen mode, prediction, interpolation, hot reload, typed input.
4. Accounts and persistence. 5. Scale (interest management, bots). 6. The game on the server. 7. Launch (desktop).
