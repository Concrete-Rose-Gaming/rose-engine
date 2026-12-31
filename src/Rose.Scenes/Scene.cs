using System.Numerics;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// What a scene draws, sounds and listens with: the engine's assets, renderer, sound and input, and the models and shapes loaded so far.
/// One per program; it outlives scenes.
/// </summary>
public sealed class SceneHost : IDisposable
{
    private readonly Data.DataStore? _fixedData;
    private int _version;

    /// <summary>What scenes need, from the engine.</summary>
    /// <param name="context">The engine's services.</param>
    public SceneHost(GameContext context)
    {
        (Prefabs, Surfaces, Views) = (new Prefabs(this), new Surfaces(this), new CameraViews(this));
        (_assets, _renderer, Input, Audio) = (context.Assets, context.Renderer, context.Input, context.Audio);
        _version = Assets.Version;
        Controls = new Controls(Input);
    }

    /// <summary>No window: scenes can be read, played and saved, but not drawn. For tests and tools.</summary>
    internal SceneHost(Data.DataStore data, Input input, Audio? audio = null)
    {
        (Prefabs, Surfaces, Views) = (new Prefabs(this), new Surfaces(this), new CameraViews(this));
        (Input, Audio) = (input, audio ?? Audio.Nothing());
        _fixedData = data;
        Controls = new Controls(input);
    }

    internal static readonly Audio Silence = Audio.Nothing();

    /// <summary>The size of the game's picture in pixels.</summary>
    internal Vector2 ViewSize => !HasScreen ? new Vector2(1280, 720) : new Vector2(Renderer.ViewSize.Width, Renderer.ViewSize.Height);

    /// <summary>What <see cref="Scene.Quit"/> does. The program that plays the scene sets it.</summary>
    internal Action? Quit { get; set; }
    /// <summary>Someone is there to see what scripts show with <see cref="Scene.Debug"/>.</summary>
    internal bool ShowsDebug { get; set; }

    /// <summary>Null when the game has no server.</summary>
    internal IConnection? Connection { get; set; }

    internal Prefabs Prefabs { get; }
    internal Surfaces Surfaces { get; }
    internal CameraViews Views { get; }
    internal Saves Saves { get; } = new();
    internal Progress Progress { get; } = new();
    internal Controls Controls { get; }
    /// <summary>Raised when the player moved a slider that says how loud things are.</summary>
    internal event Action? VolumeSet;
    internal void TellVolumeSet() => VolumeSet?.Invoke();

    /// <summary>What components' references to assets are looked up in.</summary>
    public Data.DataStore Data => _fixedData ?? Assets.Data;

    private readonly Dictionary<AssetId, Handle<Model>> _models = new();
    private readonly Dictionary<ShapeKind, Handle<Mesh>> _shapes = new();

    /// <summary>The content that Forge built.</summary>
    public Assets.AssetStore Assets => _assets ?? throw NoScreen();
    private readonly Assets.AssetStore? _assets;
    /// <summary>What scenes are drawn with.</summary>
    public Renderer Renderer => _renderer ?? throw NoScreen();
    private readonly Renderer? _renderer;

    /// <summary>There is a window to draw in. A server has none, and so no <see cref="Renderer"/> and <see cref="Assets"/> either.</summary>
    internal bool HasScreen => _renderer is not null;

    private static InvalidOperationException NoScreen() => new("There is no screen here to draw on: this runs on a server. Do it in Draw, or in a script that runs on Players");
    /// <summary>Keys, mouse and gamepads.</summary>
    public Input Input { get; }
    /// <summary>Sounds and music.</summary>
    public Audio Audio { get; }

    /// <summary>A model on the graphics card, loaded the first time it is asked for.</summary>
    /// <param name="id">The id of a model in Content.</param>
    public Handle<Model> Model(AssetId id)
    {
        Refresh();
        if (!_models.TryGetValue(id, out var handle)) _models[id] = handle = Renderer.Models.Load(Assets, id);
        return handle;
    }

    internal IReadOnlySet<AssetId> LoadedModels => _models.Keys.ToHashSet();

    /// <summary>Let go of every model but these. What still needs one loads it again.</summary>
    internal void KeepOnly(IReadOnlySet<AssetId> models)
    {
        foreach (var (id, handle) in _models.ToList())
        {
            if (models.Contains(id)) continue;
            Renderer.Models.Destroy(handle);
            _models.Remove(id);
        }
    }

    /// <summary>The mesh of a simple shape, made the first time it is asked for.</summary>
    /// <param name="kind">Which shape.</param>
    public Handle<Mesh> Shape(ShapeKind kind)
    {
        if (!_shapes.TryGetValue(kind, out var handle)) _shapes[kind] = handle = Renderer.Meshes.Create(Shapes.Build(kind), kind.ToString());
        return handle;
    }

    /// <summary>Content was built again: models loaded from the old build are let go.</summary>
    internal void Refresh()
    {
        if (_version == Assets.Version) return;
        _version = Assets.Version;
        Dispose();
    }

    /// <summary>Let go of the loaded models (shapes stay: they are the same for every project).</summary>
    public void Dispose()
    {
        foreach (var handle in _models.Values) Renderer.Models.Destroy(handle);
        _models.Clear();
        Surfaces.Forget();
    }
}

/// <summary>What of a scene is drawn: the world, what is on the screen over it, or both.</summary>
internal enum Shown { Everything, World, Screen }

/// <summary>A place in a game: its objects, and how it looks. The editor makes these; <see cref="SceneFile"/> saves them.</summary>
public sealed class Scene
{
    private readonly List<SceneObject> _objects = new();
    private readonly List<SceneObject> _doomed = new();

    /// <summary>An empty scene.</summary>
    /// <param name="host">What it draws, sounds and listens with.</param>
    public Scene(SceneHost host) => (Host, Menus, Debug) = (host, new Menus(this), new DebugView(this));

    /// <summary>What it draws, sounds and listens with.</summary>
    public SceneHost Host { get; }
    /// <summary>What scripts show over the game while it is played in the editor.</summary>
    public DebugView Debug { get; }
    /// <summary>What the scene is called: the name of its file.</summary>
    public string Name { get; set; } = "";
    /// <summary>A 3D scene has depth and sunlight; a 2D one looks straight at x and y, one unit to a pixel at zoom 1.</summary>
    public bool Is3D { get; set; }
    /// <summary>The colour behind everything.</summary>
    public Vector3 Background = new(0.13f, 0.12f, 0.17f);
    /// <summary>3D: light things like the real world, with shadows, instead of in the engine's flat cel-shaded steps.</summary>
    public bool Realistic;
    /// <summary>3D: where the sun stands, in degrees: up from the horizon, then around.</summary>
    public Vector2 Sun = new(50, -40);

    /// <summary>Every object, in the order of the scene file.</summary>
    public IReadOnlyList<SceneObject> Objects => _objects;

    private readonly Dictionary<int, SceneObject> _byId = new();
    private (SceneObject Object, int Depth)[]? _tree;
    private SceneObject[]? _withColliders;

    /// <summary>The objects that have a <see cref="Collider"/>, switched on or not. Made anew when that changes.</summary>
    internal SceneObject[] WithColliders => _withColliders ??= _objects.Where(o => o.Get<Collider>() is not null).ToArray();
    internal void CollidersChanged() => _withColliders = null;
    internal readonly Collisions.Mover Mover = new();
    internal readonly Collisions.Lists PairLists = new();

    internal SceneObject? ById(int id) => _byId.GetValueOrDefault(id);
    internal void TreeChanged() => _tree = null;

    /// <summary>
    /// Every object, each followed by what hangs on it, and how deep it hangs. Things are updated and drawn in this order.
    /// It is made anew when the scene changes, so going through it while adding or removing objects is safe.
    /// </summary>
    internal (SceneObject Object, int Depth)[] Tree
    {
        get
        {
            if (_tree is not null) return _tree;
            var children = _objects.Where(o => o.Parent is not null).ToLookup(o => o.ParentId);
            var tree = new List<(SceneObject, int)>(_objects.Count);
            foreach (var o in _objects)
                if (o.Parent is null) Visit(o, 0);
            return _tree = tree.ToArray();

            void Visit(SceneObject o, int depth)
            {
                tree.Add((o, depth));
                foreach (var child in children[o.Id]) Visit(child, depth + 1);
            }
        }
    }

    /// <summary>After reading a file someone may have changed by hand: objects that hang on nothing that is there, or in a circle, hang on nothing.</summary>
    internal void MendParents(Action<string> warn)
    {
        foreach (var o in _objects)
        {
            if (o.ParentId == 0 || o.IsPart) continue;
            var circle = Above(o);
            if (o.Parent is not null && !circle) continue;
            warn($"{Name}: '{o.Name}' hangs on {(circle ? "itself" : "an object that is not there")}, so it now hangs on nothing");
            o.ParentId = 0;
        }

        bool Above(SceneObject o)
        {
            var p = o.Parent;
            for (var i = 0; p is not null && i <= _objects.Count; i++, p = p.Parent)
                if (p == o) return true;
            return false; // under a circle it is not part of, which is broken when its own turn comes
        }
    }

    // ---- players ----

    internal SceneRole Role { get; set; }
    /// <summary>With a player: steps are done again from where the server said, so what they made heard or asked for was so already.</summary>
    internal bool Repeats { get; set; }
    internal ISceneWire? Wire { get; set; }
    internal List<Player> PlayerList { get; private set; } = new();

    /// <summary>The game goes on in this scene, with those who were in the last one.</summary>
    internal void TakeOver(Scene last) => (Role, Wire, PlayerList) = (last.Role, last.Wire, last.PlayerList);
    /// <summary>Everybody who plays, in the order they came.</summary>
    public IReadOnlyList<Player> Players => PlayerList;
    /// <summary>The player at this computer. Null on a server, and in a scene without a <see cref="PlayerStart"/>.</summary>
    public Player? Me => PlayerList.Find(p => p.IsMe);
    /// <summary>What happens is decided here: on the server, or in a game for one.</summary>
    public bool Decides => Role != SceneRole.Player;

    /// <summary>Whether a component runs in this copy of the scene.</summary>
    internal bool Runs(Behaviour b)
    {
        if (b.Object is null) return false; // taken off since the list was made
        if (Role == SceneRole.Alone) return true;
        if (!b.Object.IsOnline) return Role == SceneRole.Player;
        return b.RunsOn switch
        {
            RunsOn.Players => Role == SceneRole.Player,
            // With its owner it goes by the ticks of the server, not by drawn frames: see ScenePlayer.StepMine.
            RunsOn.ServerAndOwner => Role == SceneRole.Server,
            _ => Role == SceneRole.Server,
        };
    }

    /// <summary>On a server what goes by a player's controls waits until there are some.</summary>
    internal bool Waits(Behaviour b) => Role == SceneRole.Server && b.RunsOn == RunsOn.ServerAndOwner && b.Object.Player is { HasInput: false };

    /// <summary>2D: the place in the scene under the mouse.</summary>
    internal Vector2? PointsAt => Host.HasScreen && Host.Input.HasPointer ? Host.Renderer.Camera.ScreenToWorld(Host.Input.Pointer, Host.Renderer.ViewSize.Width, Host.Renderer.ViewSize.Height) : null;

    // ---- a server ----

    /// <summary>
    /// Go and play on the server that the project's settings name. What it does and whether it worked show in
    /// <see cref="Connection"/> and <see cref="ConnectionProblem"/>, some moments later. Then its scene takes the place of this one.
    /// </summary>
    /// <param name="playerName">
    /// What others see the player called. Without one they are who they were the last time, or a guest with a number. The computer
    /// remembers everybody who played on it.
    /// </param>
    /// <param name="password">With a name: they can come back from another computer with the two. A name that is new gets an account.</param>
    public void GoOnline(string playerName = "", string password = "") => Connect(playerName, password, RoomWish.Any);
    /// <summary>
    /// The same for a game whose settings say that it has rooms, each a game of its own for a few: into a new one, for friends. They
    /// need its code, which is <see cref="Room"/>. <see cref="GoOnline"/> goes to an open room instead, with whoever is there.
    /// </summary>
    /// <param name="playerName">What others see the player called. Empty is as in <see cref="GoOnline"/>.</param>
    /// <param name="password">With a name, as in <see cref="GoOnline"/>.</param>
    public void MakeRoom(string playerName = "", string password = "") => Connect(playerName, password, RoomWish.New);
    /// <summary>Into the room that a friend made.</summary>
    /// <param name="code">The code of the room, from the friend's <see cref="Room"/>.</param>
    /// <param name="playerName">What others see the player called. Empty is as in <see cref="GoOnline"/>.</param>
    /// <param name="password">With a name, as in <see cref="GoOnline"/>.</param>
    public void JoinRoom(string code, string playerName = "", string password = "") => Connect(playerName, password, RoomWish.Code, code);

    private void Connect(string playerName, string password, RoomWish wish, string code = "")
    {
        if (Host.Connection is { } server) server.Join(playerName, password, wish, code);
        else Log.Warn("The game has no server. Project > Settings has a place for its address");
    }

    /// <summary>The code of the room that the player is in, to tell a friend. Empty in a game without rooms. <c>{Room}</c> in a text on the screen shows it.</summary>
    public string Room => Host.Connection?.Room ?? "";

    /// <summary>A text as the player reads it: with keys in place of the names of controls.</summary>
    internal string Fill(string text) => Host.Controls.Fill(text.Replace("{Room}", Room, StringComparison.Ordinal));

    /// <summary>Leave the server, for the scene that the game begins with. Without one, nothing happens.</summary>
    public void GoOffline() => Host.Connection?.Leave();
    /// <summary>Whether the game is played on a server.</summary>
    public ConnectionState Connection => Host.Connection?.State ?? ConnectionState.Offline;
    /// <summary>Why the game could not go online, or is not any more, as a sentence for the player. Empty when all is well.</summary>
    public string ConnectionProblem => Host.Connection?.Problem ?? "";
    /// <summary>What the player called themselves the last time they went online on this computer, or empty.</summary>
    public string LastPlayerName => Host.Connection?.LastName ?? "";

    private int _starts;

    /// <summary>Give a player what they play with, at the next <see cref="PlayerStart"/>.</summary>
    internal void Bring(Player player)
    {
        player.Object = null; // of the last scene
        var starts = All<PlayerStart>().ToList();
        if (starts.Count == 0) return;
        var start = starts[_starts++ % starts.Count];
        var o = Spawn(start.Prefab, start.Object.WorldPosition);
        o.Rotation += start.Object.Rotation;
        (o.Player, player.Object) = (player, o);
    }

    /// <summary>Seconds since the scene started playing.</summary>
    public double Seconds { get; internal set; }
    /// <summary>The last number given to an object. New objects count on from here, so a number is never used twice.</summary>
    internal int LastId { get; set; }
    /// <summary>The scene asked for with <see cref="Load"/>, switched to after the update.</summary>
    internal string? Next { get; private set; }

    /// <summary>The first active object with this name, or null.</summary>
    /// <param name="name">The name, with capitals as they are.</param>
    public SceneObject? Find(string name)
    {
        foreach (var o in _objects)
            if (o.Name == name && !o.Destroyed && o.ActiveInScene) return o;
        return null;
    }

    /// <summary>The same, but rather one of the player at this computer than anybody else's.</summary>
    internal SceneObject? FindMine(string name)
    {
        if (Role == SceneRole.Player)
            foreach (var o in _objects)
                if (o.Name == name && !o.Destroyed && o.Player is { IsMe: true } && o.ActiveInScene) return o;
        return Find(name);
    }

    /// <summary>The object with this name, switched off ones too: how a script gets a template to <see cref="Spawn(SceneObject, Vector3)"/>.</summary>
    /// <param name="name">The name, with capitals as they are.</param>
    public SceneObject? FindTemplate(string name) => _objects.FirstOrDefault(o => !o.Destroyed && o.Name == name);

    /// <summary>Every component of a kind on active objects.</summary>
    public IEnumerable<T> All<T>() where T : Behaviour
    {
        foreach (var (o, _) in Tree)
            if (!o.Destroyed && o.ActiveInScene)
                foreach (var b in o.Behaviours.ToArray())
                    if (b is T t) yield return t;
    }

    /// <summary>The camera the player looks through: the first that fills the window, or else the first that fills a part of it.</summary>
    internal GameCamera? MainCamera
    {
        get
        {
            GameCamera? part = null;
            foreach (var c in All<GameCamera>())
            {
                if (c.ShowsOn != CameraShowsOn.Window) continue;
                if (c.FillsWindow) return c;
                part ??= c;
            }
            return part;
        }
    }

    /// <summary>Put a new, empty object into the scene.</summary>
    /// <param name="name">What to call it.</param>
    /// <returns>The object, to put components on.</returns>
    public SceneObject Add(string name)
    {
        var o = new SceneObject { Name = name };
        Insert(_objects.Count, o);
        return o;
    }

    internal void Insert(int index, SceneObject o)
    {
        if (o.IsPart)
        {
            // From a saved game it brings the number that others know it by.
            if (o.Id == 0) o.Id = _lastPart - 1;
            _lastPart = Math.Min(_lastPart, o.Id);
        }
        else if (o.Id == 0) o.Id = ++LastId;
        else LastId = Math.Max(LastId, o.Id);
        o.Scene = this;
        o.Destroyed = false;
        // What prefabs bring stands after the scene's own objects, whose places in the file then do not depend on it.
        if (o.IsPart) _objects.Add(o);
        else _objects.Insert(Math.Clamp(index, 0, _own++), o);
        _byId[o.Id] = o;
        TreeChanged();
        CollidersChanged();
    }

    private int _own, _lastPart;

    internal void RemoveNow(SceneObject o)
    {
        if (o.Prefab is not null)
            foreach (var part in o.Descendants.Where(d => d.IsPart).ToList()) RemoveNow(part);
        Forget(o);
        o.Destroyed = true;
    }

    private void Forget(SceneObject o)
    {
        if (_objects.Remove(o) && !o.IsPart) _own--;
        if (ById(o.Id) == o) _byId.Remove(o.Id);
        TreeChanged();
        CollidersChanged();
    }

    /// <summary>Put a copy of <paramref name="template"/>, with its components and all that hangs on it, into the scene, switched on. The copy hangs on nothing.</summary>
    /// <param name="template">The object to copy. It is not changed.</param>
    /// <param name="position">Where the copy goes.</param>
    /// <returns>The copy.</returns>
    public SceneObject Spawn(SceneObject template, Vector3 position)
    {
        ArgumentNullException.ThrowIfNull(template);
        MayBring(template);
        var hanging = template.Descendants.Where(d => !d.Destroyed).ToList();
        var parts = _lastPart;
        var o = Copy(template, 0);
        (o.Active, o.Position) = (true, position);
        var copies = new Dictionary<int, int> { [template.Id] = o.Id };
        // Parents come before what hangs on them.
        foreach (var d in hanging)
            if (copies.TryGetValue(d.ParentId, out var parent)) copies[d.Id] = Copy(d, parent).Id;
        Remember(o, new Origin(o.Id, parts, null, template.Id));
        return o;

        SceneObject Copy(SceneObject from, int parent)
        {
            var copy = new SceneObject { ParentId = parent };
            from.CopyPlaceTo(copy);
            CopyBehaviours(from, copy);
            Insert(_objects.Count, copy);
            return copy;
        }
    }

    /// <summary>On a server: how something that is not in the scene's file came to be, so that the players' computers can make it too.</summary>
    /// <param name="Root">The object that was asked for. Others came along with it.</param>
    /// <param name="Parts">Where the numbers of parts stood.</param>
    internal sealed record Origin(int Root, int Parts, string? Prefab, int Template);

    private void Remember(SceneObject o, Origin origin)
    {
        if (Role != SceneRole.Server) return;
        o.Origin = origin;
        foreach (var d in o.Descendants) d.Origin = origin;
        Wire?.Came(o);
    }

    private bool _makes;

    private void MayBring(SceneObject from)
    {
        if (Role == SceneRole.Player && !_makes && (from.Get<Online>() is not null || from.Descendants.Any(d => d.Get<Online>() is not null)))
            throw new InvalidOperationException($"{from.Name} is Online, so only the server can bring it in. Ask it to with TellServer");
    }

    /// <summary>With a player: make what the server made, with the same numbers.</summary>
    internal SceneObject MakeAsThere(Origin origin)
    {
        var numbers = (LastId, _lastPart);
        (LastId, _lastPart, _makes) = (origin.Root - 1, origin.Parts, true);
        try { return origin.Prefab is { } prefab ? Spawn(prefab, default(Vector3)) : Spawn(ById(origin.Template) ?? throw new InvalidDataException("what it is a copy of is not there"), default(Vector3)); }
        finally { (LastId, _lastPart, _makes) = (numbers.LastId, numbers._lastPart, false); }
    }

    /// <summary>With a player: from here on its own objects get numbers that the server does not use.</summary>
    internal void CountApart() => (LastId, _lastPart) = (1 << 30, -(1 << 30));

    /// <summary>Put the prefab with this name into the scene.</summary>
    /// <exception cref="FileNotFoundException">There is no such prefab.</exception>
    /// <param name="prefab">The name of the prefab. Throws when there is none.</param>
    /// <param name="position">Where it goes.</param>
    /// <returns>The new object.</returns>
    public SceneObject Spawn(string prefab, Vector3 position)
    {
        var from = Host.Prefabs.Get(prefab);
        MayBring(from);
        var o = new SceneObject { Prefab = prefab };
        from.CopyPlaceTo(o);
        (o.Active, o.Position) = (true, position); // whether a use is switched on is its own
        var parts = _lastPart;
        Insert(_objects.Count, o);
        Fill(o, from, asParts: true);
        Remember(o, new Origin(o.Id, parts, prefab, 0));
        return o;
    }

    /// <summary>Put the prefab with this name into a 2D scene, at depth 0.</summary>
    /// <param name="prefab">The name of the prefab. Throws when there is none.</param>
    /// <param name="position">Where it goes.</param>
    /// <returns>The new object.</returns>
    public SceneObject Spawn(string prefab, Vector2 position) => Spawn(prefab, new Vector3(position, 0));

    /// <summary>Give a use of a prefab the components and the hanging objects that the prefab has. A prefab that is not there leaves it bare, and the scene as it was.</summary>
    internal void Fill(SceneObject o, Action<string> warn)
    {
        if (o.Prefab is null) return;
        if (Host.Prefabs.TryGet(o.Prefab, out var from, out var problem)) Fill(o, from, asParts: true);
        else warn($"{Name}: '{o.Name}' is left empty: {problem}");
    }

    /// <summary>Make a use of a prefab an ordinary object, which no longer changes with the prefab.</summary>
    /// <returns>The objects that are now the scene's own.</returns>
    internal IReadOnlyList<SceneObject> Unlink(SceneObject o)
    {
        if (o.Prefab is null || !Host.Prefabs.TryGet(o.Prefab, out var from, out _)) return [];
        foreach (var part in o.Descendants.Where(d => d.IsPart).ToList()) RemoveNow(part);
        foreach (var b in o.Behaviours.ToArray()) o.Remove(b);
        o.Prefab = null;
        return Fill(o, from, asParts: false);
    }

    private List<SceneObject> Fill(SceneObject o, SceneObject from, bool asParts)
    {
        CopyBehaviours(from, o);
        var made = new List<SceneObject>();
        var numbers = new Dictionary<int, int> { [from.Id] = o.Id };
        foreach (var d in from.Descendants)
        {
            // As objects of the scene's own, a prefab inside the prefab brings its parts itself.
            if ((!asParts && d.IsPart) || !numbers.TryGetValue(d.ParentId, out var parent)) continue;
            var copy = new SceneObject { ParentId = parent, Prefab = d.Prefab, IsPart = asParts };
            d.CopyPlaceTo(copy);
            Insert(_objects.Count, copy);
            numbers[d.Id] = copy.Id;
            made.Add(copy);
            if (asParts || d.Prefab is null) CopyBehaviours(d, copy);
            else Fill(copy, Log.Warn);
        }
        return made;
    }

    private static void CopyBehaviours(SceneObject from, SceneObject to)
    {
        foreach (var b in from.Behaviours)
            if (b is not MissingBehaviour) to.Add(b.Copy<Behaviour>());
    }

    /// <summary>Put a copy of an object into a 2D scene, at the depth of the original.</summary>
    /// <param name="template">The object to copy. It is not changed.</param>
    /// <param name="position">Where the copy goes.</param>
    /// <returns>The copy.</returns>
    public SceneObject Spawn(SceneObject template, Vector2 position) => Spawn(template, new Vector3(position, template.Position.Z));

    /// <summary>Take an object and all that hangs on it out of the scene, after this update. <see cref="SceneObject.Destroyed"/> is true at once.</summary>
    /// <param name="o">The object.</param>
    public void Destroy(SceneObject o)
    {
        if (o.Destroyed) return;
        var hanging = o.Descendants.ToList();
        o.Destroyed = true;
        _doomed.Add(o);
        foreach (var d in hanging)
        {
            if (d.Destroyed) continue;
            d.Destroyed = true;
            _doomed.Add(d);
        }
    }

    internal void Sweep()
    {
        foreach (var o in _doomed) Forget(o);
        _doomed.Clear();
    }

    // ---- colliders ----

    /// <summary>How long one <see cref="Behaviour.FixedUpdate"/> stands for.</summary>
    internal float StepSeconds { get; set; } = 1 / 60f;

    /// <summary>Made when the first <see cref="Body"/> needs it.</summary>
    internal Physics? Physics { get; set; }

    /// <summary>
    /// Look along a line for the first solid collider: whether a guard sees the player, what a shot hits, how far the ground is.
    /// </summary>
    /// <param name="direction">Which way. Its length does not matter.</param>
    /// <param name="except">Not this one, nor what hangs on it: usually the object that looks.</param>
    /// <returns>What is there, or null when the way is free.</returns>
    /// <param name="from">Where to look from.</param>
    /// <param name="distance">How far to look, in units.</param>
    public Seen? Look(Vector3 from, Vector3 direction, float distance, SceneObject? except = null) => Collisions.Look(this, from, direction, distance, except);

    /// <summary>Look along a line in a 2D scene for the first solid collider.</summary>
    /// <param name="from">Where to look from.</param>
    /// <param name="direction">Which way. Any length but 0.</param>
    /// <param name="distance">How far to look, in units.</param>
    /// <param name="except">An object to look through, such as the one that looks.</param>
    /// <returns>What is there, or null.</returns>
    public Seen? Look(Vector2 from, Vector2 direction, float distance, SceneObject? except = null) => Look(new Vector3(from, 0), new Vector3(direction, 0), distance, except);

    private readonly List<(SoundSource Source, Playing Sound)> _sounding = new();

    /// <summary>Keep a sound with the object that makes it: <see cref="MoveSounds"/>.</summary>
    internal void Sounding(SoundSource source, Playing sound)
    {
        if (Host.Audio.IsPlaying(sound)) _sounding.Add((source, sound));
    }

    /// <summary>
    /// Sounds go where their object goes. When it is gone or switched off, one that would never end stops; a short one is
    /// heard out, so a coin still rings after it is taken.
    /// </summary>
    internal void MoveSounds()
    {
        for (var i = _sounding.Count - 1; i >= 0; i--)
        {
            var (source, sound) = _sounding[i];
            var here = source.Object is { Destroyed: false, ActiveInScene: true };
            if (!here && source.Loop) Host.Audio.Stop(sound, 0.1f);
            else if (here) Host.Audio.SetPosition(sound, source.Object.WorldPosition);
            if (!Host.Audio.IsPlaying(sound)) _sounding.RemoveAt(i);
        }
    }

    // ---- saved games ----

    /// <summary>The name of a saved game when only one is wanted.</summary>
    internal const string OneGame = "save";

    /// <summary>What the game remembers from one scene to the next, and in its saved games: gold, unlocked levels, a name.</summary>
    public Progress Progress => Host.Progress;

    /// <summary>
    /// Save the game as it is now: every object, all that its scripts remember, and the <see cref="Progress"/>. A game of the
    /// same name is replaced.
    /// </summary>
    /// <returns>Whether it worked. If not, the log says why: a full disk, for one.</returns>
    /// <param name="name">What to call the saved game.</param>
    public bool SaveGame(string name = OneGame)
    {
        if (Role == SceneRole.Alone) return Host.Saves.Write(name, () => SaveFile.Write(this));
        Log.Warn("Only a game for one can be saved as it is. On a server, what a player keeps goes into Player.Progress");
        return false;
    }

    /// <summary>Go on from a saved game after this update. Scripts are told with <see cref="Behaviour.OnLoaded"/> instead of <see cref="Behaviour.Start"/>.</summary>
    /// <param name="name">The name it was saved under.</param>
    public void LoadGame(string name = OneGame)
    {
        if (Role == SceneRole.Alone) NextGame = name;
        else Log.Warn("A saved game is for one, so it can't be loaded while the game is online. Call GoOffline first");
    }

    /// <summary>Whether there is a saved game of this name.</summary>
    /// <param name="name">The name it was saved under.</param>
    public bool HasGame(string name = OneGame) => Host.Saves.Has(name);
    /// <summary>Every saved game, the newest first.</summary>
    public IReadOnlyList<SavedGame> SavedGames => Host.Saves.All;
    /// <summary>Delete a saved game. It cannot be brought back.</summary>
    /// <param name="name">The name it was saved under.</param>
    public void DeleteGame(string name = OneGame) => Host.Saves.Delete(name);

    /// <summary>The saved game asked for, loaded after the update.</summary>
    internal string? NextGame { get; set; }

    /// <summary>Go to another scene of the project by name (or this one again, to restart it) after this update.</summary>
    /// <param name="sceneName">The name of the scene.</param>
    public void Load(string sceneName) => Next = sceneName;

    internal Menus Menus { get; }

    /// <summary>
    /// Stop the game where it is: nothing but the menus is updated, except scripts that say they
    /// <see cref="Behaviour.RunsWhilePaused"/>. An open menu that pauses does the same without this.
    /// </summary>
    public bool Paused { get; set; }
    /// <summary>The game stands still, because of <see cref="Paused"/> or a menu.</summary>
    public bool StandsStill => Paused || Menus.Pausing;

    /// <summary>Open the menu that the object with this name is. The one already open waits under it.</summary>
    /// <param name="name">The name of the object with the menu.</param>
    public void OpenMenu(string name) => Menus.Show(name);
    /// <summary>Close the open menu, back to the one before it or to the game.</summary>
    public void CloseMenu() => Menus.Close();
    /// <summary>The name of the open menu, or null.</summary>
    public string? OpenedMenu => Menus.Open?.Object.Name;
    /// <summary>The mouse is on a button or slider, so a click there is not meant for the game.</summary>
    public bool PointerOnMenu => Menus.PointerTaken;

    /// <summary>End the game: closes the window of an exported game, and stops playing in the editor.</summary>
    public void Quit() => Host.Quit?.Invoke();

    /// <summary>
    /// Draw everything. While editing, scripts are not asked to draw (they may count on having started), and an object
    /// that cannot be drawn is reported once instead of stopping the rest.
    /// </summary>
    /// <summary>What the camera that draws looks out of.</summary>
    internal SceneObject? Unseen { get; set; }

    internal void Draw(bool editing, Action<Behaviour, Exception> failed, SceneTimings? timings = null, Shown what = Shown.Everything)
    {
        var renderer = Host.Renderer;
        renderer.ClearColor = what == Shown.Screen ? new Vector4(0, 0, 0, 1) : new Vector4(Background, 1);
        if (what != Shown.World) Menus.BeginDraw();
        if (Is3D)
        {
            var light = renderer.Lighting;
            light.Style = Realistic ? LightingStyle.Realistic : LightingStyle.Toon;
            light.HazeColor = Background;
            Daylight.Apply(this, light);
            var (up, around) = (Sun.X * MathF.PI / 180f, Sun.Y * MathF.PI / 180f);
            light.ToLight = new Vector3(MathF.Sin(around) * MathF.Cos(up), MathF.Sin(up), -MathF.Cos(around) * MathF.Cos(up));
        }
        foreach (var (o, _) in Tree)
        {
            if (o.Destroyed || !o.ActiveInScene) continue;
            foreach (var b in o.Behaviours.ToArray())
            {
                if (b.Faulted || (editing && b.GetType().Assembly != typeof(Behaviour).Assembly)) continue;
                if (Unseen is { } unseen && b is not ScreenItem && (o == unseen || o.IsUnder(unseen))) continue;
                if (what != Shown.Everything && b is ScreenItem != (what == Shown.Screen)) continue;
                ScriptGuard.Run(b, renderer, static (b, renderer) => b.Draw(renderer), failed, timings);
            }
        }
    }
}
