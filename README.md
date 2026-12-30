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
| `src/Rose.Server` | No SDL: hosts a zone (the game's rules, players joining, one input per player per tick) or a lobby of private rooms, and the server command line |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, 3D meshes, skinned and animated models, flags in the wind, sprite batcher, text, sound effects and music, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite, mesh, model and flag shaders, and Noto Sans, the default font) |
| `src/Rose.Tools` | Developer tools (F1): Dear ImGui on SDL_GPU, entity inspector, stats, asset browser. Dev builds only |
| `src/Rose.Scenes` | What the editor makes: scenes of objects with components, scripts, simple collisions, the scene and project files, and playing them |
| `src/Rose.Editor` | **Rose Editor** (`RoseEditor`): the application games are made in, with 2D, 3D and empty starter projects |
| `src/Rose.Player` | The program an exported game runs in |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Rose.Generators` | Roslyn source generator: serializers for `[Replicated]` components, field visitors for the inspector, readers and writers for `[DataAsset]` classes |
| `tools/Forge` | Content pipeline (`forge`): Aseprite and PNG import, atlas packing, LDtk zone maps, shaders, glTF models (with PNG and JPEG textures), sounds, fonts, data assets; cached, parallel, typed accessors, size report |
| `games/ModelViewer` | Shows every glTF model in its content playing its clips, and crowds of them (`scripts/run-modelviewer.sh`) |
| `games/Sandbox` | Test game client: draws what replication delivers |
| `games/Sandbox.Sim` | Test game simulation: replicated components, RPC messages, movement, the zone rules |
| `games/Sandbox.Server` | Test game dedicated server (`sandbox-server`): headless, Native AOT |
| `tests/Rose.Tests` | Unit tests (xUnit) |
| `scripts/` | Build, run, smoke test, AOT publish |

Dependencies point one way: `Rose.Core` <- `Rose.Sim` <- `Rose.Net` <- `Rose.Server` <- game simulation <- game client (and the
game's dedicated server), and `Rose.Core` <- `Rose.Engine` <- game client.
The simulation never references SDL, so the headless server runs exactly the code the client does. Forge depends only on `Rose.Core`.

## Rose Editor

An application to make small 2D and 3D games in, without installing .NET. Download it (see [below](#windows-mac-and-linux-executables)) and open
`RoseEditor`, or from this repository run `scripts/run-editor.sh`.

1. **New project**, and choose a starter: a 2D platformer, a 3D course, or empty. Press **Play** (F5).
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

**Content** shows a small picture of each thing in it: models, materials, prefabs and scenes too. Click one and the Inspector shows it big, with its size
and its animations; drag a model or material there to turn it.

**When something is wrong.** Click a message in the **Console** that names a script, and the script opens at that line. While the game is played,
the Inspector shows what a script remembers, its private fields too. **Pause** (F6) stops the moment: click things in the picture to look into
them, and **Step** goes on by one frame. **View > Colliders while playing** draws what things bump into. A script can show what it is thinking, which
only the editor draws, so it can stay in the finished game:

```csharp
Debug.Value("speed", speed);                              // a number in the corner
Debug.Line(Object.WorldPosition, target.WorldPosition);   // also Box, Circle and Text
Debug.Circle(Object.WorldPosition, Reach, seconds: 2);    // stays for two seconds
```

**When it is slow.** The **Speed** panel shows how long each frame of the played game takes, and which kind of component it goes to. Click a bar that
stands out: the game pauses and the panel shows that one frame.

**Sound.** A **Sound Source** component plays a sound or the scene's music, everywhere or from where its object stands. Double-click a sound in
Content to hear it. In a script, a public `AssetId` field picks a sound and `Audio` plays it:

```csharp
Audio.Play(CoinSound, pitch: 1.1f);
Audio.PlayAt(Explosion, Object.Position, reach: 800);
Audio.PlayMusic(Theme);                       // fades over from the music before it
Audio.SetVolume(SoundBus.Music, 0.5f);        // Effects, Music and Interface; Audio.MasterVolume is over all of them
```

**Text.** A **Label** component is text in the scene, in the engine's own font or in a TTF or OTF from Content. A script writes on the
screen when it draws; (0, 0) is the bottom-left corner and a unit is a pixel:

```csharp
public override void Draw(Renderer renderer) =>
    renderer.Text.Draw(renderer.Ui, $"Score {Score}", new Vector2(20, 20), new TextStyle(32), anchor: Vector2.Zero);
```

Letters that join or change shape with their neighbours (Arabic, Hindi) and right-to-left text are not laid out properly.

**On the screen.** **Screen Text**, **Panel**, **Button** and **Slider** stay on the screen while the game moves behind them (Add > On the screen).
Each keeps to a corner, an edge or the middle, and grows with the window. An object with a **Menu** component is a menu: the things that
hang on it show only while it is open, and the game stands still behind it. Escape can open it, buttons work with the mouse or with
the arrow keys and Enter, and they can open menus, change scene or quit without a script. Add > On the screen > Pause menu makes a whole one.

```csharp
Object.Get<ScreenText>()!.Text = $"Coins {Coins}";
Object.Get<Slider>()!.Value = Health / 100f;  // a health bar: turn off Player Moves It
public override void OnPress() => Scene.OpenMenu("Shop"); // the Button on this object was pressed
```

While playing in the editor, Escape goes to a game that has a menu for it; F5 stops.

**Parents.** Drag an object onto another in the Objects list to hang it there: it then moves, turns, grows, switches off and goes away with
it, and a copy brings it along. Let go below the list to take it off. Its position counts from its parent; `WorldPosition` does not. On the
screen, a button hung on a panel keeps to a spot of the panel.

```csharp
Hat.SetParent(Player);                        // stays where it is, and follows from now on
Object.WorldPosition += Vector3.UnitX;        // Parent, Children, WorldTurn and WorldScale are there too
```

**Prefabs.** Right-click an object and choose Make a prefab to keep it, with all that hangs on it, in the project's `Prefabs` folder. Drag it
from Content into any scene as often as you like. Double-click it to change it, and every use of it changes. A use has its own name, place,
turn and size; Unlink makes it an ordinary object with settings of its own. A prefab can have other prefabs in it.

```csharp
Scene.Spawn("Bullet", Object.WorldPosition);
```

**Colliders and physics.** A **Box**, **Ball**, **Capsule** or **Ramp Collider** gives an object a space of its own, in 2D and 3D alike. It turns and
grows with the object, and a green outline shows it. Solid ones stop what moves; the others only notice being touched, like a coin. Add
a **Body** and physics moves the object: it falls, tumbles, bounces, and the player can push it. Things seen from above want a Weight of 0
and some Drag. **Player Control** walks up slopes of at most 50 degrees.

```csharp
if ((Object.Move(step) & Blocked.X) != 0) TurnAround();  // stops at walls and slides along them; Walk also follows slopes
public override void OnTouch(SceneObject other) { }      // and OnLeave when they part
if (Scene.Look(Object.WorldPosition, toPlayer, 500, except: Object)?.Object.Name == "Player") Attack();
Object.Get<Body>()!.Velocity = new Vector3(0, 900, 0);   // throw it up
```

A script moves things that collide in `FixedUpdate`. A 3D model does not collide by its own shape yet: put boxes, balls and ramps on it, or on
objects that hang on it.

**Materials.** In a 3D scene, **New material** in Content makes a file that says what things are made of: a colour, a picture and how big it is in the
scene, how rough and how metallic it is, a normal map for bumps, and glow. Drag it onto a shape or model in the scene, or choose it in the Inspector.
Everything made of it changes with it. Bricks stay as big as they are however long the wall is, unless the material stretches one picture over each
side. A model with several materials of its own lists them under Parts, where each can have another. Shine, bumps and glow show in scenes with Realistic light.

```csharp
public Material? Hurt;                        // choose it in the Inspector
Object.Get<Shape3D>()!.Material = Hurt;
```

**Animation.** Select an object, open the **Animation** panel beside Content and press Animate. Choose a moment on the ruler, press **Record**, and move,
turn or scale the object, or anything that hangs on it: each change becomes a key at that moment, and the engine fills in the way between them.
**+ Animate** adds colours, sizes, pictures and other fields of components, your own scripts' too. Double-click a line for another key, drag a key to
another moment, and right-click it to choose how it goes on to the next. Movement comes on top of the object's own place, so all copies of a coin
bob where they stand. Clips can start with the scene or be played by a script:

```csharp
Object.Get<Animations>()!.Play("open");       // Playing says which one is, Stop leaves it where it is
```

Characters move with the clips of their own glTF or Aseprite file: the Animation field of a Model or Sprite names one.

**Controls.** Project > Settings lists what the player can do, such as Jump, and the keys, mouse buttons and gamepad buttons that do it. Scripts ask by
name and never know which it was. Gamepads work in both starters and in every menu. A button that Does Change Key lets the player choose another
key for the control in its Target, as in the starters' Controls menu; the choice is kept for the next time, and so is how loud things are. In any text,
`{Jump}` becomes the key for it on whatever the player is using.

```csharp
if (Input.Button("Shoot").TakePress()) Scene.Spawn("Bullet", Object.WorldPosition); // once for each press
var turn = Input.Button("Right").Value - Input.Button("Left").Value;                 // a stick can be part of the way
var aim = Input.Stick(PadStick.Right);
```

**Saved games.** Give a **Button** Save Game or Load Game in its Does field and the game can be saved, as in the starters' pause menus. A save
is the whole scene as it is at that moment, with everything the scripts remember, private fields too: numbers, text, objects, components, and
lists of them. When it is loaded, a script gets `OnLoaded` instead of `Start`. `Scene.Progress` remembers things from one scene to the next
and is part of every save.

```csharp
Scene.SaveGame("slot 1");                     // LoadGame, HasGame, SavedGames and DeleteGame are there too
Scene.Progress.Set("gold", Scene.Progress.Get("gold", 0) + 5);
[DataIgnore] private float _shake;            // private and not worth saving
public override void OnLoaded() => FindWay(); // what a save cannot hold, such as a list of your own classes, is made again here
```

A finished game keeps its saves in the player's own folder on that computer. Those made while playing in the editor are in the project's `.rose/Saves`
(Project > Delete saved games). A script that changed since loads what still fits.

Not in it yet: painting tile maps (LDtk does that), going smoothly from one animation over into another. Scripts run with the same rights as any
program, so open only projects you trust. Editor scenes are not the replicated `Rose.Sim` world: multiplayer zones are still built as in the Sandbox.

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
scripts/publish-sandbox.sh linux-x64   # Native AOT client into artifacts/ (add "tools" to keep F1)
scripts/publish-server.sh linux-x64    # Native AOT dedicated server into artifacts/ (one ~3 MB file)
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
| `--connect HOST:7777 --key server.key` | Same, minting its own token from the key (dev only) |
| `--connect ... --create-room` | Open a private room on a server run with `--rooms`; its code is in the window title and the log. Enter starts the game |
| `--connect ... --room K7QF2` | Join a friend's room by its code |
| `--name Eddie` | What the others in the room see you as (16 bytes) |
| `--net-loss 0.2 --net-delay 100` | Drop 20% and delay 100 ms of outgoing unreliable packets |
| `--show-paths` | Draw where the wandering creatures are headed (listen mode only) |
| `--bot` | Walk in circles and wave on its own (testing, load) |
| `--dev-tools`, `--seconds N` | Open F1 tools at startup; quit after N seconds |
| `--no-sound` | Leave the speakers alone |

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

Tokens stand in for the login service until M4: whoever holds `server.key` can mint them, so it never leaves the
server. Each player needs a client from the same commit as the server.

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
   advanced network settings). Add: protocol **UDP**, external port **7777**, internal IP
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
Only UDP 7777 is opened, and the server only lets in holders of a sealed token, but keep the Pi updated
(`sudo apt update && sudo apt full-upgrade`) and delete the port forward when you are done testing.

### Private rooms with codes

Run the server with `--rooms` and, instead of one shared zone, each group of friends gets a room of its own:

```sh
./sandbox-server run --key server.key --rooms 20 --room-size 8      # up to 20 rooms of 8
Sandbox --connect <server>:7777 --token rose1.... --name Alice --create-room   # prints a code, say K7QF2
Sandbox --connect <server>:7777 --token rose1.... --name Bob --room K7QF2
```

The first player in leads the room and presses Enter to start. Friends can still join, or come back, with the same
code while the game runs; if the leader goes, the next player leads; the room closes when the last one leaves. Every
player still needs their own connect token: the code finds a room, it does not let anyone onto the server.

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
  (screen pixels from the bottom-left), then overlays. A frame without meshes skips the 3D pass. Not there yet:
  transparent meshes and a depth test between sprites and meshes.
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
  its own windows.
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
  rest with the same movement code (`PlayerMovement.Apply`, fixed step, same map, results rounded to the wire's 1/16 px), so
  without loss there is nothing to correct; any difference is eased out over a few frames. Everyone else is
  drawn two ticks in the past, blended between the snapshots either side (`InterpolationClock`,
  `ClientReplicator.TryGetBracket`).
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
