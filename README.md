# Rose Engine

A small, opinionated C# game engine on SDL3 and SDL_GPU, built for shipping 2D creature games to
desktop and mobile. The design lives in the *Game Engine Design — C# on SDL3* doc; this repo follows it.

## Layout

| Path | What it is |
| --- | --- |
| `src/Rose.Core` | No SDL, no GPU: handles, time, projection math, binary asset formats, logging |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, sprite batcher, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite shaders) |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Forge` | Content pipeline (`forge`): separate executable, cached, parallel, writes typed accessors and a size report |
| `games/Sandbox` | Milestone 1 test game |
| `tests/Rose.Tests` | Unit tests (xUnit) |
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Engine` <- game. Forge depends only on `Rose.Core`.

## Requirements

- .NET 10 SDK (`apt install dotnet-sdk-10.0`, plus `dotnet-sdk-aot-10.0` and `clang` for Native AOT)
- A Vulkan, D3D12 or Metal GPU. Headless Linux works with Mesa lavapipe (`mesa-vulkan-drivers`) and `xvfb`.

SDL3, SDL_shadercross and DXC all come from NuGet; there is nothing native to build by hand.

## Run it

```sh
scripts/run-sandbox.sh                 # build content + code, open the Sandbox window (Esc quits)
scripts/smoke.sh                       # headless: render 30 frames, save artifacts/smoke.png, check pixels
dotnet test tests/Rose.Tests           # unit tests
scripts/publish-sandbox.sh linux-x64   # Native AOT release build into artifacts/
```

## How the pieces fit

- **Game in its own assembly.** A game implements `IGame` and marks it with `[assembly: RoseGame(typeof(MyGame))]`.
  In development the host loads it into a collectible context (hot reload lands in milestone 3).
  For release, build the game with `-p:RoseStatic=true`: it becomes its own Native AOT executable with the
  engine linked in, which is also what iOS requires.
- **Handles, not references.** Assets are reached through `Handle<T>` (index + generation). Stale handles are detected.
- **No reflection serialization.** Every asset format is hand-written binary (`Rose.Core/Formats`).
- **2D is 3D with constraints.** One camera with an orthographic flag; sprites are quads with a z for sorting.
  Clip space is SDL_GPU's left-handed convention, +y up.
- **Forge.** `forge build --content Engine=... --content Game=... --out Built`. Each source asset gets a `.meta`
  sidecar holding a stable GUID and its import settings; **commit the .meta files**. Imports are cached on
  hash(source, importer version, settings). Shaders are HLSL, compiled by DXC to SPIR-V and DXIL and by
  SDL_shadercross to MSL, with the resource layout recorded from reflection. Forge also writes
  `Assets.g.cs`, so `Assets.Sprites.Rosebud` is checked at compile time, and fails the build past `--budget-mb`.
- **Fixed timestep.** Simulate in `FixedUpdate` with `Time.Fixed`; draw in `Render` and interpolate with `Time.Alpha`.

## Milestones

1. **Sprite on screen** (this): window, SDL_GPU sprite batcher, handles, fixed step, `IGame` boundary, Forge with cache.
2. Aseprite importer, atlas packing, sparse-set entity world, ImGui inspector.
3. Game and content hot reload, Godot-style typed input actions.
4. AOT release pipeline, ASTC/BC7 textures, packed content, Android build.
