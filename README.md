# Rose Engine

A small, opinionated C# game engine on SDL3 and SDL_GPU, built for shipping Concrete Rose games,
2D and 3D, to desktop (Windows, macOS, Linux). The design lives in the *Game Engine Design — C# on SDL3* doc; this repo follows it.
Games live in repositories of their own and take the engine as a Git submodule; the games here are the engine's
own samples and tests.

## Layout

| Path | What it is |
| --- | --- |
| `src/Rose.Core` | No SDL, no GPU: handles, time, projection math, polygons and mesh building, binary asset formats, model poses and clip sampling, zone maps and walking on them, logging |
| `src/Rose.Sim` | No SDL: sparse-set entity world, NetIds, replicated components, snapshot delta codec, pathfinding, headless loop |
| `src/Rose.Net` | No SDL: the transport. LiteNetLib under connect tokens and AES-GCM, snapshot fragments, RPC framing, input stream, lobby messages |
| `src/Rose.Server` | No SDL: hosts a zone (the game's rules, players joining, one input per player per tick) or a lobby of private rooms, accounts and signing in, and the server command line |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, 3D meshes, skinned and animated models, flags in the wind, sprite batcher, text, sound effects and music, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite, mesh, model and flag shaders, and Noto Sans, the default font) |
| `src/Rose.Tools` | Developer tools (F1): Dear ImGui on SDL_GPU, entity inspector, stats, asset browser, network traffic. Dev builds only |
| `src/Rose.Scenes` | What the editor makes: scenes of objects with components, scripts, simple collisions, the scene and project files, and playing them |
| `src/Rose.Lua` | Scripts in Lua: runs them, and gives them the engine. The editor makes a component class of each `.lua` file |
| `src/Rose.Editor` | **Rose Editor** (`RoseEditor`): the application games are made in, with 2D, 3D, online and empty starter projects and a small adventure to take apart |
| `src/Rose.Player` | The program an exported game runs in |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Rose.Generators` | Roslyn source generator: serializers for `[Replicated]` components, field visitors for the inspector, readers and writers for `[DataAsset]` classes |
| `tools/Forge` | Content pipeline (`forge`): Aseprite and PNG import, atlas packing, LDtk zone maps, shaders, glTF models (with PNG and JPEG textures), sounds, fonts, data assets; cached, parallel, typed accessors, size report |
| `games/ModelViewer` | Shows every glTF model in its content playing its clips, and crowds of them (`scripts/run-modelviewer.sh`) |
| `games/Sandbox` | Test game client: draws what replication delivers |
| `games/Sandbox.Sim` | Test game simulation: replicated components, RPC messages, movement, the zone rules |
| `games/Sandbox.Server` | Test game dedicated server (`sandbox-server`): headless, Native AOT |
| `tests/Rose.Tests` | Unit tests (xUnit) |
| `docs/` | The help of Rose Editor: two tutorials, guides and a list of every component |
| `wiki/` | The rest of the wiki: script recipes, answers, the engine in C#, servers. See [the wiki](#the-wiki) |
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Sim` <- `Rose.Net` <- `Rose.Server` <- game simulation <- game client (and the
game's dedicated server), and `Rose.Core` <- `Rose.Engine` <- game client.
The simulation never references SDL, so the headless server runs exactly the code the client does. Forge depends only on `Rose.Core`.

## Rose Editor

An application to make small 2D and 3D games in, without installing .NET. Download it (see [below](#windows-mac-and-linux-executables)) and open
`RoseEditor`, or from this repository run `scripts/run-editor.sh`.

1. **New project**, and choose a starter: a 2D platformer, a 3D course, an island to play online, a whole small adventure, or empty. Press **Play** (F5).
2. Drag things in the scene; W, E and R switch between moving, turning and scaling. Drag pictures, models and sounds in from **Content**, or add
   shapes, walls, a player, text, a sound and a camera with **Add**. Right mouse looks around (with WASD to fly in 3D), the wheel zooms, F goes to the selection.
3. The **Inspector** shows the selected object's components. Everything can be undone (Ctrl+Z). Stopping play puts the scene back as it was.
4. **Code** (F2) gives the whole window to your scripts. **New script** makes a component of your own in C# or Lua. It compiles when it is saved, errors show behind their lines and in the **Console**, and
   its public fields show in the Inspector:

   ```csharp
   public partial class Coin : Behaviour
   {
       public float TurnSpeed = 90;
       public override void Update(float seconds) => Object.Rotation.Z += TurnSpeed * seconds;
       public override void OnTouch(SceneObject other) { if (other.Name == "Player") Object.Destroy(); }
   }
   ```
5. **File > Export game** writes a folder with the finished game and its own executable, for the system the editor runs on.

A project is a folder that suits version control: `project.rose`, `Content/` (PNG, Aseprite, glTF, WAV, OGG, MP3, FLAC, TTF, OTF, LDtk, data assets), `Scenes/*.scene`
(JSON) and `Scripts/*.cs` and `Scripts/*.lua`. `.rose/` is a cache, with the games saved while testing.

**The help** says how all of it is done. Press F1 in the editor, or read it here:

- [Your first 2D game](docs/first-2d-game.md) and [your first 3D game](docs/first-3d-game.md), step by step
- [Objects, parents and prefabs](docs/objects.md), [scripts](docs/scripts.md) in C# or [Lua](docs/lua.md), [colliders and physics](docs/collision.md),
  [keys, mouse and gamepads](docs/controls.md), [text, buttons and menus](docs/text-and-menus.md), [sound and music](docs/sound.md),
  [materials](docs/materials.md), [animation](docs/animation.md), [saved games](docs/saving.md),
  [finding out what is wrong](docs/debugging.md), [giving your game to people](docs/exporting.md)
- [Every component](docs/components.md) and the [keys of the editor](docs/keys.md)

The pages are the files in `docs/`. Tests compile every script in them, follow every link, and check that every component and each of its fields is
described, so a change to the engine that they do not know about fails the build.

Scripts run with the same rights as any program, so open only projects you trust. Editor scenes are not the replicated `Rose.Sim` world: multiplayer
zones are still built as in the Sandbox.

## Requirements

- .NET 10 SDK (`apt install dotnet-sdk-10.0`, plus `dotnet-sdk-aot-10.0` and `clang` for Native AOT)
- A Vulkan, D3D12 or Metal GPU. Headless Linux works with Mesa lavapipe (`mesa-vulkan-drivers`) and `xvfb`.

SDL3, SDL_mixer, SDL_shadercross and DXC all come from NuGet; there is nothing native to build by hand.

## Run it

```sh
scripts/run-sandbox.sh                 # build content + code, open the Sandbox in listen mode (WASD moves, Space waves, Esc quits)
scripts/run-editor.sh                  # build and open Rose Editor
scripts/publish-editor.sh linux-x64    # Rose Editor as one self-contained program, into artifacts/ (also win-x64, osx-arm64)
scripts/smoke-editor.sh                # make, play and export the starter games with it, run the exports, check pixels
scripts/smoke.sh                       # headless: render 30 frames (with and without the tools), check pixels
scripts/smoke-models.sh                # headless: render the Model Viewer's glTF models with shadows, check pixels
scripts/run-modelviewer.sh             # look at glTF models; --extra DIR adds a folder of your own
dotnet test tests/Rose.Tests           # unit tests, including two real clients on one zone over loopback UDP
scripts/benchmark.sh                   # how long heavy work takes (scripts, physics, walking, scenes, snapshots, paths) next to before
scripts/publish-sandbox.sh linux-x64   # Native AOT client into artifacts/ (add "tools" to keep F1)
scripts/publish-server.sh linux-x64    # Native AOT dedicated server into artifacts/ (one ~7 MB file)
scripts/two-players.sh                 # the M3 gate on one machine: AOT server + two AOT bot clients must see each other
scripts/rose-server.sh help            # the M3 gate across networks: run the server on a Pi or any Linux box
artifacts/sandbox-linux-x64/Sandbox --headless --ticks 200   # no window: 1,000-entity replication benchmark
```

With no flags the Sandbox runs in **listen mode**: it hosts the zone in-process on a loopback UDP port and joins
it through the real transport. Other flags (they work under the dev host too):

| Flag | What it does |
| --- | --- |
| `--listen 7777 --key server.key` | Listen mode open to others on UDP 7777 |
| `--connect HOST:7777 --token rose1....` | Join a dedicated server or a listen host |
| `--connect HOST:7777#CODE --sign-in NAME` | Join a server run with `--accounts`; `--new-account NAME` makes the account first. The password comes from `ROSE_PASSWORD` or is asked for in the terminal |
| `--connect HOST:7777 --key server.key` | Same, minting its own token from the key (dev only) |
| `--connect ... --create-room` | Open a private room on a server run with `--rooms`; its code is in the window title and the log. Enter starts the game |
| `--connect ... --any-room` | Play with whoever is there: into an open room, or a new one. `--open-room` always makes one |
| `--connect ... --room K7QF2` | Join a friend's room by its code |
| `--name Eddie` | What the others in the room see you as (16 bytes) |
| `--net-loss 0.2 --net-delay 100` | Drop 20% and delay 100 ms of outgoing unreliable packets |
| `--show-paths` | Draw where the wandering creatures are headed (listen mode only) |
| `--bot` | Walk in circles and wave on its own (testing, load) |
| `--dev-tools`, `--seconds N` | Open F1 tools at startup; quit after N seconds |
| `--no-sound` | Leave the speakers alone |

### A new version

The engine's number is `<Version>` in `Directory.Build.props`; [docs/versions.md](docs/versions.md) says what each part of it promises. To
publish one:

1. Write what is new under its number in `CHANGELOG.md`.
2. Copy the starter projects as they are now, from `src/Rose.Editor/Templates`, into a new folder in `tests/OldProjects`. From then on a
   test opens, builds and plays them with every later version. Never change what is there already.
3. **Actions > ci > Run workflow** on main, with **release** ticked. When every system has passed, the archives become the release
   `v0.4.0`, which nothing replaces later, unlike **latest build**.
4. Give `Directory.Build.props` the next number right away, with the middle part one higher. A project that was opened with new things in it
   then doesn't open in the release, which would drop them. For a release of repairs alone, raise only the last part.

### Windows, Mac and Linux executables

Download them from the repository's **Releases** page, under **Rose Engine, latest build**. Every push to main replaces them, once
they have been built and run on that OS. The Mac apps are the exception for now: they are only rebuilt on request (**Actions > ci > Run workflow**),
so the Mac file can be older than the others. Unpack the whole file and keep the folder together. They need nothing
installed, .NET included.

| File | For | Programs in it |
| --- | --- | --- |
| `RoseEngine-Windows.zip` | Windows 10 or 11, 64-bit | `RoseEditor.exe`, `Sandbox.exe`, `ModelViewer.exe`, `sandbox-server.exe` |
| `RoseEngine-Mac.zip` | macOS 14 or later, Apple silicon and Intel (the editor: Apple silicon only) | `RoseEditor.app`, `Sandbox.app`, `ModelViewer.app`, `sandbox-server` |
| `RoseEngine-Linux.tar.gz` | 64-bit x64 desktop Linux with glibc 2.38 or later, which the bundled SDL3 needs (Linux Mint 22, Ubuntu 24.04, Debian 13, Fedora 39 or newer), and Vulkan | `RoseEditor`, `Sandbox`, `ModelViewer`, `sandbox-server` |

Pull requests upload the same files as CI artifacts (`rose-win-x64`, `rose-linux-x64`), which GitHub wraps in a zip.

The Windows and Mac programs are not signed with a paid developer certificate, so the first launch asks:

- **Windows:** SmartScreen shows a warning. Choose **More info → Run anyway**.
- **Mac:** open the app once and dismiss the warning, then choose **System Settings → Privacy & Security → Open
  Anyway**. Or clear the download flag on the whole folder: `xattr -dr com.apple.quarantine rose-macos`.

To build them yourself, compile the content (`scripts/build-content.sh`, `scripts/build-modelviewer-content.sh`,
`scripts/build-editor-content.sh`;
checked on Linux only) or take the `compiled-content` artifact, then on the target OS run `scripts/package.sh win-x64`
(Git Bash, with Visual Studio's C++ tools) `scripts/package.sh macos` (Xcode's command line tools) or `scripts/package.sh linux-x64` (`clang`).
`scripts/smoke-package.sh` with the same argument checks the result.

### A server

The dedicated server is one file for 64-bit Linux. `scripts/rose-server.sh` installs it as a service. The wiki says how, step by step:

- [Two players on a server](wiki/servers/index.md), by hand
- [On a Raspberry Pi at home](wiki/servers/raspberry-pi.md), with the router and what to do if a player can't connect
- [Accounts and backups](wiki/servers/accounts.md), [rooms](wiki/servers/rooms.md), [in a container](wiki/servers/container.md)
- [How the server is doing, and how many players it holds](wiki/servers/status.md)

## How the pieces fit

The wiki has a page for each part, with code that the tests compile. Start with [the engine in C#](wiki/engine/index.md), or
[a first game in C#](wiki/engine/first-game.md).

[Content and Forge](wiki/engine/content.md), [drawing](wiki/engine/drawing.md), [input and sound](wiki/engine/input-and-sound.md),
[data assets](wiki/engine/data.md), [entities](wiki/engine/entities.md), [networking](wiki/engine/networking.md),
[zones, maps and paths](wiki/engine/zones.md), [developer tools](wiki/engine/dev-tools.md). [In detail](wiki/engine/details.md) has how each part works, and its limits.

## The wiki

`scripts/build-wiki.sh` makes a website of `wiki/`, `docs/` and the `///` comments in the code, with [DocFX](https://dotnet.github.io/docfx/);
`--serve` shows it on this computer. `.github/workflows/wiki.yml` checks it in every pull request and publishes it from main to
<https://concrete-rose-gaming.github.io/rose-engine/>. That needs **Settings > Pages > Source: GitHub Actions** once.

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
