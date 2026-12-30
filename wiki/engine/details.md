# In detail

How each part works and what its limits are, in brief, for when the other pages are not exact enough.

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
  `Effects.Steps` does the same with shaders of a game's own ([docs/shaders.md](../../docs/shaders.md)).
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
