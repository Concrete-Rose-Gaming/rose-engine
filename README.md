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
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Sim` <- `Rose.Net` <- `Rose.Server` <- game simulation <- game client (and the
game's dedicated server), and `Rose.Core` <- `Rose.Engine` <- game client.
The simulation never references SDL, so the headless server runs exactly the code the client does. Forge depends only on `Rose.Core`.

## Rose Editor

An application to make small 2D and 3D games in, without installing .NET. Download it (see [below](#windows-mac-and-linux-executables)) and open
`RoseEditor`, or from this repository run `scripts/run-editor.sh`.

1. **New project**, and choose a starter: a 2D platformer, a 3D course, an island to play online, a whole small adventure, or empty. Press **Play** (F5).
2. Drag things in the scene; W, E and R switch between moving, turning and scaling. Drag pictures, models and sounds in from **Content**, or add
   shapes, walls, a player, text, a sound and a camera with **+ Add**. Right mouse looks around (with WASD to fly in 3D), the wheel zooms, F goes to the selection.
3. The **Inspector** shows the selected object's components. Everything can be undone (Ctrl+Z). Stopping play puts the scene back as it was.
4. **New script** makes a component of your own in C#. It compiles when it is saved, errors show beside it and in the **Console**, and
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
(JSON) and `Scripts/*.cs`. `.rose/` is a cache, with the games saved while testing.

**The help** says how all of it is done. Press F1 in the editor, or read it here:

- [Your first 2D game](docs/first-2d-game.md) and [your first 3D game](docs/first-3d-game.md), step by step
- [Objects, parents and prefabs](docs/objects.md), [scripts](docs/scripts.md), [colliders and physics](docs/collision.md),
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
scripts/rose-server.sh help            # the M3 gate across networks: run the server on a Pi or any Linux box (see below)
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

### Two players on a server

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
instead of sending each a token, see [accounts](#accounts). Each player needs a client from the same commit as the server.

**Getting the clients.** See [the downloads](#windows-mac-and-linux-executables). Unpack the whole folder; the game needs the `Built` folder and the SDL library next to it.
Then, in a terminal in the folder that holds the game:

```sh
.\Sandbox.exe --connect 203.0.113.25:7777 --token rose1....                              # Windows (PowerShell)
./Sandbox.app/Contents/MacOS/Sandbox --connect 203.0.113.25:7777 --token rose1....       # Mac
chmod +x Sandbox && ./Sandbox --connect 203.0.113.25:7777 --token rose1....              # Linux
```

WASD moves, Space waves, Esc quits.

**Getting the server binary.** Every CI run on GitHub uploads `sandbox-server-linux-x64` and
`sandbox-server-linux-arm64` (**Actions** tab → latest run of `ci` on `main` → **Artifacts**; each downloads as
a zip holding the one file). To build it yourself on Linux: `scripts/publish-server.sh linux-x64`, or for a Pi,
`scripts/setup-arm64-cross.sh` once (Ubuntu 24.04 x64) and then `scripts/publish-server.sh linux-arm64`.

### On a Raspberry Pi at home

Plenty for a handful of players. Any Pi with a 64-bit CPU (Zero 2 W, 3, 4, 5) running **64-bit** Raspberry Pi
OS (Lite is fine): `uname -m` on the Pi must print `aarch64`. Wired Ethernet beats Wi-Fi for a game server.

**1. Install.** Copy the arm64 binary and the script to the Pi (`scp` is built into Windows 10+, macOS and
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

**2. Let the other player in.** The Pi sits behind your router, so the router has to pass UDP 7777 to it.

1. On the Pi, `hostname -I` prints its home-network address (say `192.168.1.50`). In the router's admin page
   (often <http://192.168.1.1> or <http://192.168.0.1>, or the ISP's app), find **DHCP reservation** (or
   "static lease" / "reserved IP") and pin that address to the Pi, so it doesn't change.
2. Find **port forwarding** (also called "virtual server", "NAT" or "gaming"; ISP apps usually have it under
   advanced network settings). Add: protocol **UDP** (both UDP and TCP if the server has accounts), external port **7777**, internal IP
   the Pi's address, internal port **7777**.
3. On the Pi, `curl -4 ifconfig.me` prints your public address. The remote player connects to that:
   `Sandbox --connect 203.0.113.25:7777 --token ...`. The player at home connects to the Pi's home address
   instead (`192.168.1.50:7777`); many routers can't loop a public address back inside.

**If a player can't connect,** run `rose-server logs` on the Pi while they try. A line like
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

### Accounts

Run the server with `--accounts` and a folder to keep them in, and players make an account with a name and a password
instead of being sent tokens:

```sh
./sandbox-server run --key server.key --port 7777 --accounts accounts   # prints the address for the game, with its code
Sandbox --connect <server>:7777#0A1B2C3D4E5F6G7H8J9K0M1N2P --new-account Eddie   # the first time; asks for a password
Sandbox --connect <server>:7777#0A1B2C3D4E5F6G7H8J9K0M1N2P --sign-in Eddie       # after that
```

Signing in uses **TCP** with the same port number as the game's UDP, so let both through (most routers have a "both"
choice). What each player has is kept in the same folder: it is all there is, so see Backups below. The code after `#` is how a client knows that it talks to the right server and nobody in between: keep
`accounts/login.pfx`, or the code changes. `--new-accounts no` stops new ones. An account plays from one place at a time.

These work while the server runs:

```sh
./sandbox-server accounts --accounts accounts                                  # list them
./sandbox-server accounts --accounts accounts --ban NAME --reason "..."        # and --unban NAME
./sandbox-server accounts --accounts accounts --new-password NAME              # for someone who forgot theirs: prints a new one
./sandbox-server accounts --accounts accounts --delete NAME
```

With the service script it is `sudo rose-server accounts on`, and then `rose-server accounts` with the same options.
A game of your own puts the address in the client and calls `LoginClient` from its sign-in screen; each answer holds the
token for `NetClient.Connect`, a sentence for the player if it did not work, and a `Session` to keep on the player's
machine, which signs in the next time without a password.

### Backups

`run --accounts accounts --backups backups` copies the accounts and what players have to a file a day, and keeps the last 14.
Each holds everything as it was at one moment. A machine can break, so keep one somewhere else now and then:

```sh
./sandbox-server backup --accounts accounts --backups backups        # one now, while the server runs; prints its name
./sandbox-server restore --accounts accounts --from rose-2026-12-30-041314.zip   # into a folder with no accounts in it
```

With the service script the daily ones are on as soon as accounts are. `rose-server backup` puts one in the folder you are in, and
`sudo rose-server restore FILE` brings one back, also on a new machine; the accounts that were there are set aside. If a
new build does not start, `install` puts the one before it back.

### In a container

```sh
scripts/publish-server.sh linux-x64 && scripts/server-image.sh linux-x64 rose-server     # or linux-arm64 for both
docker run --rm -v rose:/data rose-server keygen --out server.key                          # once
docker run -d --name rose --restart unless-stopped -v rose:/data -p 7777:7777/udp -p 7777:7777/tcp rose-server
docker logs rose                                                                           # has the address for the game
```

It runs with accounts and daily backups, and keeps all of it in the volume `rose`. Other options go after the image's name, in
place of those: `run --key server.key --rooms 20`. For the status page in there, add `--status 0.0.0.0:7780`, and
`-p 127.0.0.1:7780:7780` before the image's name.

### How is the server doing?

```sh
./sandbox-server run --key server.key --status 7780
```

and <http://localhost:7780> on the same machine shows, second by second, who is on, in which room and with what connection, how
long the ticks take, the traffic, players still to be saved, and errors, with lines for the last ten minutes. It says at the top
if something needs a look. The page only shows: nothing on the server can be changed through it.

It has no password, so only the server's own machine can open it. From another, go through SSH, and open the same address there:

```sh
ssh -L 7780:localhost:7780 pi@raspberrypi.local
```

A server installed with the service script has the page on already. `/status.json` is the same for a program, and `/metrics` is
for Prometheus. `--status ADDRESS:PORT` opens it to whoever reaches that address, for a network where you trust everybody.

### How many players does it hold?

Fill a running server with bots, players that are not there, and see:

```sh
./sandbox-server bots --key server.key --connect <server>:7777 --count 100 --seconds 30
```

It says whether all of them got in and stayed, whether the server kept its rate for each, the traffic per player and the
round trip, and ends with GOOD or NOT GOOD (and a matching exit code). Run it on another machine than the server, or both slow
each other down; the server's own log and its status page say how long its ticks take, of the 50 ms there are. `--net-loss` and `--net-delay` make
the bots' connections bad ones. On a server with `--rooms` they fill room after room. In a game of your own, `Bots.Run` takes what
your bots do each tick.

### Rooms, private or open

Run the server with `--rooms` and, instead of one shared zone, each group of friends gets a room of its own:

```sh
./sandbox-server run --key server.key --rooms 20 --room-size 8      # up to 20 rooms of 8
Sandbox --connect <server>:7777 --token rose1.... --name Alice --create-room   # prints a code, say K7QF2
Sandbox --connect <server>:7777 --token rose1.... --name Bob --room K7QF2
```

The first player in leads the room and presses Enter to start. Friends can still join, or come back, with the same
code while the game runs; if the leader goes, the next player leads; the room closes when the last one leaves. Every
player still needs their own connect token: the code finds a room, it does not let anyone onto the server.

A room can also be open to everybody on the server. `--any-room` puts a player in the fullest open room that has space, or
makes one if there is none; `--open-room` makes one in any case. The leader can close a room to all but those with the code, open it
again, and remove somebody, who then can't come back to that room. In a game of your own, `LobbyClient` does all of this: `JoinAny`,
`Create` with a size of its own, `AskForRooms` for a list to choose from, `SetOpen` and `Remove`.

## How the pieces fit

- **Game in its own assembly.** A game implements `IGame` and marks it with `[assembly: RoseGame(typeof(MyGame))]`.
  In development the host loads it into a collectible context (hot reload lands in milestone 3).
  For release, build the game with `-p:RoseStatic=true`: it becomes its own Native AOT executable with the
  engine linked in.
- **Handles, not references.** Assets are reached through `Handle<T>` (index + generation). Stale handles are detected.
- **No reflection serialization.** Every asset format is hand-written binary (`Rose.Core/Formats`).
- **2D is 3D with constraints.** One camera with an orthographic flag; sprites are quads with a z for sorting.
  Clip space is SDL_GPU's left-handed convention, +y up.
- **3D.** Build geometry with `MeshBuilder` (prisms from map polygons, borders, cones), upload it once with
  `renderer.Meshes.Create(...)`, and `renderer.Meshes.Draw(handle, world, tint)` it every frame; copies of one mesh
  are one draw call. World space is left-handed and a triangle faces the side it looks clockwise from.
  Meshes are toon shaded by default (`renderer.Lighting`: one light in three flat steps, plus distance haze) and 4x
  antialiased. `renderer.Lighting.Style = LightingStyle.Realistic` lights everything physically instead (GGX
  metal/roughness, sky and ground light, filmic tone mapping) with a sun shadow map fitted to the view
  (`ShadowDistance`, `ShadowMapSize`). Each frame draws meshes, then `Sprites` (world, through the camera), then `Ui`
  (screen pixels from the bottom-left), then overlays. A frame without meshes skips the 3D pass. Models can be
  see-through (`Surface.Opacity`, a tint with an alpha below 1, or `BLEND` in the glTF file): they are drawn after everything
  solid, the furthest first. Not there yet: see-through meshes and a depth test between sprites and meshes.
  `renderer.CreateTarget` makes a texture to draw into: `DrawInto(target, () => { ... })` before anything else in a frame draws a
  picture with a camera and light of its own, and sprites and surfaces show it like any other texture. `renderer.Effects` changes
  the picture of the world before `Ui` is drawn over it: glow, brightness, contrast, saturation, a tint and darker corners.
  `Effects.Steps` does the same with shaders of a game's own ([docs/shaders.md](docs/shaders.md)).
  `renderer.Billboards.Draw` draws many small pictures that face the camera, such as smoke, sorted in with see-through models.
- **Models (glTF).** Drop `.glb` or `.gltf` files (with their `.bin` and images beside them) into content. Forge
  reads meshes, vertex colours, full materials (base colour, normal, metal/roughness, occlusion and emissive maps as
  PNG or baseline and progressive JPEG, kept compressed until loaded), alpha cut-outs, double-sided materials, levels
  of detail (meshes whose node name ends in `_lod1`, `_lod2`), the node tree, skins (up to 4 bones a vertex, 256 bones a
  model) and clips, and turns
  glTF's right-handed space into the engine's by mirroring x, so a model facing +z in its export faces +z here.
  Parts without a skin ride on their node, so node-animated models (Kenney's) play too. `.meta` settings:
  `scale = 0.01` for a model made in centimetres, `clips = false` to drop the animations. Not read: morph targets,
  Draco or meshopt compression, KTX2 textures, second UV sets. Single-sided models
  drawn with a mirrored `world` matrix (a negative scale) show their insides; mirror the node in the file instead. At runtime:
  `var hero = renderer.Models.Load(assets, Assets.Models.Hero)`, `var pose = new ModelPose(file)` (file is
  `renderer.Models.Get(hero).File`), then each frame `pose.Sample(file.FindClip("walk"), seconds)` (and
  `pose.Blend(other, t, weight)` to fade) and `renderer.Models.Draw(hero, world, pose, tint)`. Skinning runs on
  the GPU: a pose becomes bone matrices once per frame however many models draw it, and all copies of a model draw
  together, so a crowd that shares a handful of poses costs a few draw calls. `pose.NodeMatrix(node)` tells
  where a hand is, to put a tool in it.
- **Map camera.** `StrategyCamera` pans, zooms towards the pointer, turns, and leans down as it closes in. Turn a mouse
  position into a line of sight with `camera.ScreenToRay`.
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
- **Data assets** (like Unity's ScriptableObjects). Game data that lives in content instead of code: unit stats,
  tuning, settings. Write a class and mark it:

  ```csharp
  [DataAsset]
  public sealed partial class UnitDef : DataAsset
  {
      [DataTip("Damage per volley")] [DataRange(0, 50)] public float Power = 4;
      public int Cost = 25;
      public UnitDef? UpgradesTo;               // another data asset
      public AssetId Sprite;                    // any asset: a sprite, a model...
      public List<Bonus> Bonuses = new();       // lists of anything here, [DataStruct] structs
  }
  ```

  Then add a `.asset` file (JSON) to content: `{ "$type": "UnitDef", "Power": 6, "UpgradesTo": { "asset":
  "Game/Units/veterans" } }`. A field the file leaves out keeps the value the class gives it. Forge checks the file,
  gives references written by name their guid (a reference by guid survives renaming the asset), and adds it to
  `Assets.g.cs`. At runtime `context.Assets.Data.Load<UnitDef>(Assets.Units.Regulars)` (or `new DataStore(builtDir)`
  in a headless simulation) gives the asset; everything that loads it gets the same object, references included,
  and `All<UnitDef>()` loads every one. The source generator writes the code that reads, writes and shows each
  class, so nothing reflects at runtime. Fields can be numbers, `bool`, `string`, enums (flags too), `Vector2-4`,
  `AssetId`, data assets, `[DataStruct]` structs and `List<>`s of these; anything else is a compile error unless it
  is `[DataIgnore]`. In the developer tools, **Windows > Data** lists every data asset by type and edits it live:
  sliders for `[DataRange]`, tips from `[DataTip]`, menus for enums and references, a colour picker for `Vector4`,
  add and remove for lists. **Save** (Ctrl+S) writes it back to its `.asset` file, **Revert** reads it from disk
  again. A field in the file that the class does not have is an error (with a guess at what was meant), not a value
  quietly dropped. Without a build, `DataStore.FromDirectory(folder)` reads the `.asset` files as they are (and saves
  straight back to them) and `DataStore.FromResources(assembly, "Data/")` reads copies embedded in an assembly.
  `asset.Copy<T>()` gives a copy that belongs to no store. The Sandbox keeps its movement speed and creature looks
  this way (`Content/Settings`, `Content/Looks`).
- **Developer tools.** In Debug builds (`RoseTools=true`) a game calls `DevTools.Attach(context)` under
  `#if ROSE_DEV`, registers its worlds with `AddWorld` and its components with the generated
  `InspectableComponents.Register(tools.Inspectors)`, and gets an entity inspector (edit any field of any
  `[Replicated]` or `[Inspect]` component live; server edits replicate), frame and network stats, an asset
  browser that previews textures, atlas pages and animated sprites, a data asset editor (above), and `AddPanel` for
  its own windows. `AddNetwork(client)` shows a connection: traffic by component and by message, each message as it comes and
  goes, and sliders that make it a bad connection while you play (`NetClient.Conditioner`).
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
  with a **connect token**: the login server (or `sandbox-server token`) seals the account id, an expiry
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
- **Only what is near.** Rules that implement `ILimitsSight` say how far a player sees and where each thing is; the server then
  sends a player what is near their own entity and nothing else, so a full zone fits a home connection and a cheat has nothing
  to reveal. Between `Near` (a little past the screen) and `Far`, things are brought up to date once in a few ticks. At most
  `Most` things go to one player, the nearest first. What is in no place, such as the score, goes to everyone.
  `connection.Replicator.Sees(id)` tells who should hear of something that happened to an entity.
- **RPCs.** Mark a `partial struct` `[ServerRpc]` (client to server) or `[ClientRpc]` (server to client),
  optionally `Delivery = RpcDelivery.Unreliable`; the generator writes its serializer (same field types and
  `[Quantize]` as components) and an `RpcMessages.Register(schema)` per assembly. Handle with
  `server.Rpcs.On<Wave>((sender, in Wave w) => ...)` and send with `client.Send(new Wave())` or
  `server.Broadcast(new Waved { ... })`. A server only ever accepts `[ServerRpc]` types, and only those it handles.
- **Input and prediction.** The client pushes one input per tick into an `InputSender<T>`; each packet repeats
  every input the server has not confirmed. The server's `InputQueue<T>` applies at most one per player per tick
  (extra inputs are skipped, never applied twice, so flooding buys no speed) and every snapshot says which input
  it had processed. The client resets its own creature to the server's position as of that input and replays the
  rest with the same movement code (`PlayerMovement.Apply`, fixed step, same map, results rounded to the wire's 1/16 px), so
  without loss there is nothing to correct; any difference is eased out over a few frames. Everyone else is
  drawn two ticks in the past, blended between the snapshots either side (`InterpolationClock`,
  `ClientReplicator.TryGetBracket`).
- **Accounts.** `LoginServer` makes accounts, checks passwords and hands out connect tokens over TLS, on TCP and on threads
  of its own, so a password check never holds up a tick; zones only see the token, so they can run elsewhere with the same
  `server.key`. The server's certificate is its own work and clients pin its key through the code in the address, so a server
  needs no domain name. Passwords are kept as salted PBKDF2 hashes, remembered sign-ins as hashes too; guesses are limited per
  account and per address. `IAccountStore` is where they are kept: `AccountFolder` is a JSON file each.
- **What players keep.** Rules that implement `IRemembersPlayers<TSave>` say what a player keeps between visits, in a
  `[DataAsset]` class of the game's own: `LoadPlayer` gets it after the player is spawned and `SavePlayer` fills it in. The server
  writes it every 30 seconds, when they leave and when it stops, on a thread of its own, and nobody comes in before what they
  have was read. `IPlayerSaves.SaveNow(a, b)` saves two players as one, for a trade: after a crash both have it or neither.
  `IPlayerStore` is where it is kept: `PlayerFolder` is a JSON file each.
- **Rooms.** `LobbyServer<TInput>` runs many private copies of a zone on one port, one per started room, with nothing
  shared between them: a zone's rules get an `IZoneNet` that reaches only their own players, so the same
  `IZoneRules` works in a room and in a `ZoneServer`. Add `LobbyMessages.Register(schema)` to the game's RPC schema on
  both ends and drive it from the client with `LobbyClient` (`Create`, `Join`, `Start`, `Leave`, and the `RoomChanged`,
  `Left` and `Refused` events). Codes are 5 characters from 28 (no vowels, 0, O, 1 or I), and an account gets 10
  wrong ones a minute. All rooms tick on the server's one thread, so room count times zone cost has to fit in a tick.
- **Zones.** A game implements `IZoneRules<TInput>` (spawn and despawn a player, apply an input, plus its
  simulation). `ZoneServer<TInput>` runs it: under the headless loop as a dedicated server, or ticked from the
  client's `FixedUpdate` in listen mode. `ZoneServerCli.Run` gives every game's server the same `keygen`,
  `token` and `run` commands.
- **Zone maps.** A zone is square tiles on up to 16 stacked floors, drawn in [LDtk](https://ldtk.io): one level per
  zone, with IntGrid layers named `Floor0`, `Floor1`, ... from the bottom up. IntGrid value names say what a tile is:
  `Ground`, `Wall`, `StairsNorth`, `StairsEast`, `StairsSouth`, `StairsWest` (the way they climb); unpainted is empty.
  Paint stairs on the lower floor and leave the tile above empty: Forge refuses stairs that lead nowhere. Floors join
  only at stairs, and you change floor halfway across one, so a bridge is a deck on `Floor1` with ground or walls under
  it on `Floor0`. Several levels in one project need `level = Name` in the `.meta`. Forge writes an `.rmap`;
  `new TileMap(MapFile.Read(bytes))` loads it anywhere. The Sandbox embeds its map (`games/Sandbox.Sim/Maps`, refreshed by
  `scripts/build-content.sh`; commit it), so the server stays one file. `schema.RequireContent(map.ContentHash)`
  makes the server refuse a client with different walls.
- **Walking.** `MapMover.Move(map, position, delta, radius)` stops square bodies at walls and ledges, slides them along,
  and changes floor on stairs. It gives the same bits on client and server. A position is a `MapPosition`: where, and
  which floor. A body's radius is at least 1 and a little under half a tile.
- **Pathfinding.** `PathService` (one per zone) finds routes across floors: `Request(from, to, radius)`, call `Tick()`
  once per server tick, and walk the result with a `PathWalker`. All searches together visit at most `TilesPerTick`
  tiles a tick (4,000 by default) and carry on next tick; places that do not connect are known at once, without a
  search. See `Wanderers.cs` for the whole pattern. Maps are fixed once loaded, and creatures do not avoid each other yet.
- **Typed input.** Declare actions once (`context.Input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W)`,
  `context.Input.Button("Wave").Bind(Key.Space, PadButton.South)`) and read them in `FixedUpdate`. Keys are physical positions;
  a press is latched until a tick takes it; mouse buttons bind the same way, with
  `Input.Pointer` and `Input.TakeWheel()` beside them; keys the dev tools capture never reach the game.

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
