# Rose Engine

A small, opinionated C# game engine on SDL3 and SDL_GPU, built for shipping Concrete Rose games,
2D and 3D, to desktop (Windows, macOS, Linux). The design lives in the *Game Engine Design — C# on SDL3* doc; this repo follows it.

## Layout

| Path | What it is |
| --- | --- |
| `src/Rose.Core` | No SDL, no GPU: handles, time, projection math, polygons and mesh building, binary asset formats, model poses and clip sampling, logging |
| `src/Rose.Sim` | No SDL: sparse-set entity world, NetIds, replicated components, snapshot delta codec, headless loop |
| `src/Rose.Net` | No SDL: the transport. LiteNetLib under connect tokens and AES-GCM, snapshot fragments, RPC framing, input stream |
| `src/Rose.Server` | No SDL: hosts a zone (the game's rules, players joining, one input per player per tick) and the server command line |
| `src/Rose.Engine` | Platform (SDL3 window), GPU device, staging uploads, asset store, camera, 3D meshes, skinned and animated models, flags in the wind, sprite batcher, the loop, `IGame` |
| `src/Rose.Engine/Content` | Engine-owned content (the sprite, mesh, model and flag shaders) |
| `src/Rose.Tools` | Developer tools (F1): Dear ImGui on SDL_GPU, entity inspector, stats, asset browser. Dev builds only |
| `src/Rose.Host` | Dev host (`rose`): JIT, loads the game `.dll` into a collectible `AssemblyLoadContext` |
| `tools/Rose.Generators` | Roslyn source generator: serializers for `[Replicated]` components, field visitors for the inspector, readers and writers for `[DataAsset]` classes |
| `tools/Forge` | Content pipeline (`forge`): Aseprite and PNG import, atlas packing, shaders, glTF models (with PNG and JPEG textures), data assets; cached, parallel, typed accessors, size report |
| `games/ModelViewer` | Shows every glTF model in its content playing its clips, and crowds of them (`scripts/run-modelviewer.sh`) |
| `games/Sandbox` | Test game client: draws what replication delivers |
| `games/Sandbox.Sim` | Test game simulation: replicated components, RPC messages, movement, the zone rules |
| `games/Sandbox.Server` | Test game dedicated server (`sandbox-server`): headless, Native AOT |
| `games/CaravanWars` | Post-apocalyptic trade strategy game in 3D: the map view, camera controls and HUD |
| `games/CaravanWars.Sim` | Its map data and rules, no SDL: 95 Tennessee counties, borders, picking |
| `tools/map`, `tools/font` | Python scripts that generate the map file and the HUD font |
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
scripts/run-caravan.sh                 # Project 4X-2, the strategy game (right-drag or WASD moves, wheel zooms, Q/E turn, click selects, Space shows all)
scripts/smoke.sh                       # headless: render 30 frames (with and without the tools), check pixels
dotnet test tests/Rose.Tests           # unit tests, including two real clients on one zone over loopback UDP
scripts/publish-sandbox.sh linux-x64   # Native AOT client into artifacts/ (add "tools" to keep F1)
scripts/publish-server.sh linux-x64    # Native AOT dedicated server into artifacts/ (one ~3 MB file)
scripts/two-players.sh                 # the M3 gate on one machine: AOT server + two AOT bot clients must see each other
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
  Draco or meshopt compression, KTX2 textures, second UV sets. At runtime:
  `var soldier = renderer.Models.Load(assets, Assets.Models.Soldier)`, `var pose = new ModelPose(file)` (file is
  `renderer.Models.Get(soldier).File`), then each frame `pose.Sample(file.FindClip("walk"), seconds)` (and
  `pose.Blend(other, t, weight)` to fade) and `renderer.Models.Draw(soldier, world, pose, tint)`. Skinning runs on
  the GPU: a pose becomes bone matrices once per frame however many models draw it, and all copies of a model draw
  together, so a regiment that shares a handful of poses costs a few draw calls. `pose.NodeMatrix(node)` tells
  where a hand is, to put a rifle in it.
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
  this way (`Content/Settings`, `Content/Looks`), and Project 4X-2 its units and doctrines.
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
  a press is latched until a tick takes it; mouse buttons bind the same way, with
  `Input.Pointer` and `Input.TakeWheel()` beside them; keys the dev tools capture never reach the game.

## Project 4X-2 map data

The strategy game on the Tennessee map has the working title Project 4X-2. Its code still lives in folders called `CaravanWars`,
the name of an earlier game, until it gets a final one.

`games/CaravanWars.Sim/Maps/tennessee.map` is generated from US Census Bureau county boundaries (2017) by
`tools/map/build_map.py`; the usage is at the top of that file. To add states, pass more codes to `--states`.
`tennessee.provinces` gives each county its region and terrain, and `tennessee.factions` lists the factions with their
capital, colour and starting counties, and `tennessee.sites` places the bridges, dams, plants and refineries. All three
are meant to be edited by hand. `tennessee.lines` (interstates, railroads, rivers) is cut from Natural Earth, which is
public domain, by `tools/map/build_lines.py`. `tennessee.people` holds each county's population in 2019, US Census Bureau
estimates taken from the Johns Hopkins CSSE county lookup table (CC BY 4.0); `Rules.Survivors` decides how many are left.

### How it plays

The game opens on a start scene of its own: look at the five factions, one home at a time, and pick one; their flags are the pictures in `games/CaravanWars/Content/Flags`, big for the pole and `_small` for the list; the computer runs the rest. The map then starts paused, with a short list of what to do first. Select a county to see what you can do there.

The clock starts at noon on January 1, 2080, and the world moves an hour at a time: speeds 1 to 5 (the button beside the
play button, or + and -) run 2, 4, 8, 16 and 48 hours a second. Armies move at real speeds: foot soldiers cross a county in
eight to ten hours, a column of vehicles in about an hour on a good road, helicopters faster still. The strip at the top
left shows food, fuel and scrap (green while they grow, red while they shrink) and recruits ready to sign up, with the
pool they come from in brackets. The map modes are the round badges at the bottom; the small button beside them opens the
rest. **Autoplay.** `--autoplay <faction>` lets the computer play a faction as the player would, at 2x: every decision
(an event card with its answer lit up, a battle plan, an offer) stays on screen a few seconds before it is taken. Set
`AUTOPILOT_LOG` to a file to get each decision with its frame number, and `AUTOPILOT_EXIT=1` to quit once the faction
has won or fallen. For demos, and for seeing how a faction plays.

**Drones.** Anyone with drone works can build them, whatever their doctrine: scout quads (unarmed; they find the
hidden for their whole side and let it shoot 15% further), grenade quads and bomber drones (bombs from straight above,
so walls, trenches and woods do not help), suicide drones (long reach, each strikes once), turret drones (a hovering
machine gun) and robot dogs (turrets on four legs, which can hold ground). They are fragile, cheap in people (only their
operators come out of manpower), and never panic. `--try drones` stages a battle with a squad of each.

**The brigades menu** (B, or the button beside the stores) lists your brigades with their strength and
effectiveness, and designs new ones: start from a rifle, motor or armored plan or from nothing, add or take away squads
of any unit you can raise, and raise it at the selected county (or the capital) if it has a barracks. Every kind in it
needs its own workshop somewhere on your land (barracks, airfield or drone works). How well any army fights depends on
its supply line, your stores (full with ten days of upkeep put by, down to 70% with none) and hunger.

**Brigades and commanders.** Every army of yours is an *enlisted brigade*: under your orders, and yours to design (above)
and to give a commander. *Tribal brigades* (bands) are allies, not subordinates: fighters under their own chief who go
where the chief decides, live off the land, take no recruits, and go home when the chief's loyalty runs out (gifts keep
it up). They come from events (a clan offering its fighters) and from risings: when a county rises from low happiness,
some of the rebels may come to fight beside the neighbour they trust most (influence 25 or more, at war with the ones
they rose against).

Commanders are drawn from a pool (`Commanders.cs`): a name, a rank that depends on the faction, a personality
(cautious, reckless, methodical, charismatic, ruthless, ambitious, honorable, cunning), a speciality (infantry, armor,
drones, air, street fighting, woods and hills, supply, scouting) and skills in attack, defence and logistics from 1 to
5. Each is loyal three ways: to you (up with victories, down with defeats, hunger, empty stores, and idleness for the
ambitious), to themselves (ambition), and to their soldiers (care, which lifts morale and turns to anger when their
soldiers are wasted). Skills and a fitting speciality make their brigade fight better; logistics makes it cheaper to
keep and quicker to fill. When loyalty runs out an event asks what to do: pay, praise, or let them go, and a commander
whose ambition comes first takes the brigade with them. Every faction starts with three officers and gets a new one
every 45 days while it has fewer than three free; the computer puts its best at the head of its biggest armies.

**Manpower and brigades.** A faction's pool is everyone of fighting age on its land who trusts it; 30% of it is
ready to serve at the start, and 1.5% more becomes ready each day (times the doctrine's volunteers), up to the pool.
Every soldier recruited, signed up or sent to a brigade comes out of the ready, and out of the counties they lived in.
Recruit orders train a batch of one, two or four squads at a time (same price a squad, a quarter longer for each squad
past the first). A brigade (rifle, motor, or for the Board armored) starts as one squad and fills itself up to its plan
wherever it stands on its own land in supply, as fast as each squad trains, paying as the men come; losses are made good
the same way. An army costs a fifth more to keep for every county its supplies cross that is not its own, and double once
cut off; when the stores run dry, those far from home desert first.

Each kind of order lives in the map mode it belongs to: recruiting and the army in a county under Troops, buildings,
restoration and road repair under Infrastructure, relief and self-rule under Population and Happiness, and diplomacy or
envoys for a county that is not yours under Factions. A red dot on a mode's badge says it holds orders for the selected
county. The county panel shows its numbers as icons, its zones as dots in their holders' colours, and its army and
buildings, each explained on hover; event answers show what they do on hover, as in CK3. Hover anything to have it explained, CK3-style: words in blue in a tooltip open their own tooltip, so you can follow
a term down (`Glossary.cs` holds them). The icons are stand-ins drawn by `tools/ui/draw_icons.py`; replace
`Content/Ui/icons.png` with real art in the same 64-pixel cells and nothing else changes.

- **Build** farms, scrapyards, stills, barracks, radio towers, forts, workshops and trading posts. **Restore** dams, plants, bridges and interstates.
- **Factions** differ in what they recruit and how they rule; the start screen lists it. New Egypt raises its neighborhoods quickly and
  defends its own ground hard, the Board of Security few and costly professionals (and the only tanks), the Communist Party masses of Red Guards, the
  Neo-Confederacy mountaineers and unhappy subjects, the Revolutionary Church former police and preachers. Each faction's
  ways are a data asset in `games/CaravanWars.Sim/Data/Doctrines`, and every number of every unit is one in `Data/Units`
  (see **Tuning** below).
- **Recruit** troops of the line, specialists and vehicles where you have a barracks, and aircraft where you have an airfield.
  Aircraft cross anything, see over houses and beat vehicles and crowds, but long rifles bring them down and they cannot hold land.
  Right-click sends the selected army marching.
- **Influence** seeps into neighbouring counties and envoys speed it up. At 50 with a clear lead, annex a county peacefully.
- **Capture** land by standing an army on it. Influence makes that quicker; taking free land by force costs goodwill.
- **The start**: the Board of Security holds about two thirds of Tennessee, with garrisons in bases across the state, and
  the other four hold their cities and the counties around them. Everyone is at war with the Board from the first day and
  at peace with each other. The starting counties are in `tennessee.factions` ('*' gives one faction the rest), and the
  first day's wars, peace and opinions in `tennessee.diplomacy`, both plain text to edit.
- **The Board is hated, most of all at the edges of the state.** Its counties start angry, more the farther they lie
  from Nashville: about 20 of the 100 at which a county rises in the ring around the city, about 50 in the middle, and
  80 in the far east and west. Only the counties near Nashville are used to its rule. Out there the anger fades slowly,
  faster as people get used to the Board over the months, so a bad month can tip a county over. Low levies, garrisons
  and self-rule keep it down.
- **The Board's army** is small and professional: it starts with a few veteran units (60 regulars, 24 commandos and 8
  armored cars in Nashville, 20 regulars at each base), takes no volunteers, trains its recruits 60% longer and turns them
  out trained, and only 35% of its pool will ever serve. The computer Board goes on the attack only after 30 days of
  mobilizing. Every army has a training level, from raw recruits to veterans who fight 50% better; battles teach those
  who come through them, winners more, and new men mix in.
- **Diplomacy**: select another faction's county to trade, ally, send gifts, declare war or make peace. For the first 90
  days (`Rules.OpeningPeace`) the computer starts no new wars, and for 90 days after that it only attacks a neighbour it
  clearly outmatches. Factions that hate each other fight on for longer before they make peace.
- **People**: every county has farmers, workers, traders and people without work. They fill the jobs you build, save and have
  children. A farm with nobody to work it grows nothing.
- **Migration**: households that go without food, work, safety, fuel or wares for a while set out for a county that has it,
  up to nine days' walk away and across any border. Population mode shows every group on the road and what it is looking for.
- **Armies draw on the people**: wherever an army stands, locals without work or in need join it as militia if they like its
  side, and leave the county's population. It stops by itself when food runs short; switch it off or send men home under the
  army's name. Barracks train the better troops.
- **Markets**: each county has its own prices for food, fuel, scrap and wares. Traders carry goods to whichever neighbour
  pays more, as fast as the road allows; repaired interstates and trading posts help, war and enemy armies stop them.
- **Levy**: your stores are a share of what people make. A high one fills them faster and makes people poorer.
- **Cultures**: ten peoples live in Tennessee one or two decades after the war, from the Delta folk to the Ridge kin, each
  wanting something of its own: working interstates, lively trade, order, work, old machines that run. Every county is a mix,
  migrants take their culture along, and newcomers slowly take after their neighbours. They are listed in
  `games/CaravanWars.Sim/Maps/tennessee.cultures`, which is plain text to edit.
- **Happiness**: each culture in each county has its own, from 0 to 100, and Happiness mode says what adds to it and what takes
  away. Living standards, the levy, strangers as rulers, a far-off capital, conquest, the war dead and a fight on the doorstep
  all count. Over the months they get used to whoever rules them. Happy people work harder and win over their neighbours; below 35 they grow restless.
  You can lower the levy, send relief, or put your own culture first and pay for it with the others.

- **Rebellions**: restless counties organize for a few weeks, and you hear of it. Enough soldiers on the spot keep people down,
  and self-rule calms them for half their taxes. Otherwise they rise, with those next door who are nearly ready: a new faction
  with its own army, at war with you. It can be beaten, win its peace, grow, or join the neighbour it rose for.
- **Events**: every month or so something happens to each faction, and the player gets a card with two or three answers,
  each listing what it does: refugees at the border, raiders on the road, a cache under the courthouse, floods, fever,
  a good harvest, an ambitious general, a county that wants to rule itself, an offer to ally against the Board. Each
  faction also has a story of its own that goes on step by step (the Board's signal from the east, New Egypt's river
  trade, the Party's land congress, Oak Ridge, the revival on Lookout Mountain), and the answers decide which way it goes.
  The world waits while a card is up; the number keys answer it. The computer answers its own. All of them are in
  `games/CaravanWars.Sim/EventBook.cs` and `EventBook.Stories.cs`: an answer's effects are written once, and the card's
  list of them comes from the same code that carries them out.

#### Battles

Battles happen on the map itself: zoom in and the soldiers are there, among the county's real rivers and interstates. Up close
every soldier is a realistic model in their unit's kit, men and women of different heights and skin: they walk, run and
sprint in step with the ground they cover, kneel in cover, raise their rifles to aim and fire, and fall the way they were hit.
Tanks turn their turrets, helicopters their rotors. `SoldierModels.cs` and `VehicleModels.cs` draw them, and `SoldierRig.cs`
is the simple jointed figure used when the models are missing.

The models are made by `tools/soldiers` in Blender (run as a Python module): MakeHuman's CC0 bodies dressed in each kit,
with three levels of detail, and Mixamo's rifle animations retargeted onto them, or CMU motion capture without those.
`fetch.sh` gets the MakeHuman and CMU data and says how to add the Mixamo packs. Mixamo's files may be used in games but
not shared on their own, so the packs stay out of the repository; the clip libraries built from them (`anims_*.glb`)
carry the retargeted motion. `build.py OUT` writes every soldier and clip library, and `vehicles.py OUT` the vehicles.

- When one of your armies meets an enemy, the world stops. You put up to eight squads on a grid on your side, keep the rest in
  reserve, and pick a plan: hold, advance, assault, or flank left or right. The enemy sets up too, and neither sees the other.
- Squads help their neighbors: the line side by side, specialists behind it or beside vehicles, vehicles beside the line.
- Press **Play** and the officers carry it out while the world goes on, slower. You give no orders to squads. You can send in
  reserves on the left, center or right, and call a retreat. An army also falls back by itself at the point you chose.
- Giving up an attack, before or during the fight, means leaving the county, and an enemy who did not have to fight need not
  rest. An attack in which nobody fires for two and a half days counts as given up. Peace ends a battle and nobody takes anything.
- **No auto-resolve**: every battle plays out in real time.
- Woods, ruins and cities give cover, rivers are slow and exposed, roads are fast and cross them. In a county with a fort all
  the owner's squads fight 50% better. Armies cut off from their capital fight worse, by the supplies they joined the battle with.
- An army in battle takes no marching orders. Nobody marches past an enemy army or a town that has a watch.
- The computer sets out when it expects to win, with about twice the enemy's strength for a city. It leaves rather than attack
  with less than 0.7 times what it needs.

**Zones of control.** The 23 most populated counties are split into two to four zones, named after real places in them,
and the two big cities, Memphis and Nashville, into eleven each (an inner and an outer ring of neighbourhoods); the rest
are one. Nashville and Memphis start divided (`Maps/tennessee.fronts`). In Nashville the Board of Security holds downtown and
the west, the Communist Party the east bank and the south. In Memphis New Egypt holds only the old city, downtown to
Whitehaven, and nothing else in the state; the Board holds the suburbs from Frayser round to Germantown. If the Board
takes New Egypt's offer of a truce (an event in the first days, and once more later), New Egypt gets it all back: the
suburbs, and Tipton, Fayette, Lauderdale, Haywood, Hardeman and Crockett, forts included. Each part has
a strong watch of its own. A divided city is a standoff:
the owner's armies keep to their side until ordered to storm the rest (an order under Troops), and the computer gives
that order only after the opening months and with the odds well on its side. A county changes hands only when its owner has no zone left, and its middle goes last.

- Each fight is for one zone. The loser falls back to the next one if it still holds any and is not too badly beaten, and both
  sides take two days to regroup. Then whoever won the last fight attacks the next zone, so it can swing back. An owner only
  attacks to win back zones, and only with an army: a watch stays in its town.
- If two invaders share a county, whoever holds the middle gets it. The other keeps its zones while the two are at war, and
  gives them up the next day if they are not. Peace gives back any zone held in the other's county in the same way.
- Towns raise a watch of 60 to 180 militia from their own people. It defends its zone even when no army is there.
- The owner earns only from the zones it holds, and cannot build or recruit where it holds none. Zones an invader leaves empty go back after four days.
- `tennessee.zones` lists them and is meant to be edited by hand: a name and where it lies from the county's center.

**Everyone is somebody.** A squad is 20 people on foot or 4 trucks, and each of them is simulated.

- The squad decides where to go and whom to fight. Each soldier and truck finds its own way there, keeps its distance from the
  others, and steps aside for trucks. Trucks steer; they cannot move sideways. Nobody is left behind: a squad waits for the last.
- In a block everyone takes a window or roof edge, on the side that faces the enemy first.
- Only those who can see someone in range shoot. Whoever is being shot at most falls first, and lies there.
- People running from place to place are harder to hit, most of all in an assault.

`Skirmish.Soldiers.cs` has all of this. Where a squad is, whom it fights and how its morale holds are still decided per squad.

**Using the ground.**

- **Roads**: trucks drive nearly twice as fast on a road as beside it, and take one when it gets them there sooner.
- **Woods**: infantry that stands still in woods is hidden until someone comes close. It holds its fire, and its first seconds
  of shooting do almost double damage. Attackers who see nobody for a while go in and look. Trucks crawl through.
- **City blocks**: infantry that stops next to a block moves into all of it, up to three squads in a large one, and fires from
  its edges. The block takes the color of whoever holds it. Squads there are much harder to hit and cannot be flanked. Coming
  right up to the block evens that out; the assault plan does it from further away. An enemy block has to be emptied first.
- **Capitals**: the battlefield of the five capital downtowns is twice as wide and deep (`FieldSize.cs`): about 1.5 x 1 km of real
  streets, up to 16 squads a side, a stronger local watch and twice the time. An attacker who is clearly stronger when time runs out may go on.
- **Streets**: every town has its real streets. Squads find their way along them in columns, and blocks stop
  bullets and the view.

`tennessee.streets` holds the streets and blocks. `tools/map/build_streets.py` makes it from `tools/map/streets/`, which has the
middle of all 62 zones from US Census Bureau maps (TIGERweb, public domain). `trace_streets.py`
traced them from map pictures. Where streets do not close a block, as in most suburbs, houses line the road instead.

**Watch a whole game**: "Just watch a game" on the start screen, or `scripts/run-caravan.sh --watch 0`, lets the computer play all five factions until one is
left, with visits to the battles for the capitals. Other numbers are other games. One takes 10 to 45 minutes at full speed.

**Try a battle** on the start screen, or `scripts/run-caravan.sh --try battle` (or `--try city`), starts one at once. `Skirmish*.cs` hold
the rules, `Campaign.Battles.cs` ties them to the campaign. Earlier styles are at the tags
`combat-prototypes` and `planned-separate-field`.

**Tuning.** Units and doctrines are data assets (see Data assets above): one `.asset` file per kind of unit in
`games/CaravanWars.Sim/Data/Units` (`UnitDef`: cost, upkeep, power, speed, range, morale, what it is good at) and one
per faction in `Data/Doctrines` (`Doctrine`: roster, starting army and garrisons, tax, training, manpower, how it
rules, and the strengths and weaknesses the start screen lists). In the game, F1 then Windows > Data edits them live:
every army of a kind changes at once, and Save writes the file. Forge builds them with the rest of the content
(`scripts/run-caravan.sh`); the simulation also embeds them, so tests, balance runs and a headless server read them
without a build (`CaravanData`). A misspelt field, a missing kind of unit or two files for one kind stop the game with
the file and the reason.

All the rules are in `games/CaravanWars.Sim`; the other balance numbers are in `Rules.cs` (the finer ones of a battle are in `Skirmish*.cs`); text on screen is made from them. The simulation steps 100 times a
day with no randomness, so the same orders always give the same game. `Campaign.Computer.cs` is the computer opponent and
`Campaign.Economy.cs` the people and their trade.
Map modes are on keys 1 to 9, 0 and M. Infrastructure colours each county by how much of what it could have is working. `--play nashville --days 60` jumps into a game under way.

`docs/save-plan.md` is the plan for saving games, which is not built yet.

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
