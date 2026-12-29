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

    public SceneHost(GameContext context)
    {
        (Assets, Renderer, Input, Audio) = (context.Assets, context.Renderer, context.Input, context.Audio);
        _version = Assets.Version;
    }

    /// <summary>No window: scenes can be read, played and saved, but not drawn. For tests and tools.</summary>
    internal SceneHost(Data.DataStore data, Input input, Audio? audio = null)
    {
        (Assets, Renderer, Input, Audio) = (null!, null!, input, audio ?? Audio.Nothing());
        _fixedData = data;
    }

    /// <summary>The size of the game's picture in pixels.</summary>
    internal Vector2 ViewSize => Renderer is null ? new Vector2(1280, 720) : new Vector2(Renderer.ViewSize.Width, Renderer.ViewSize.Height);

    /// <summary>What <see cref="Scene.Quit"/> does. The program that plays the scene sets it.</summary>
    internal Action? Quit { get; set; }

    /// <summary>What components' references to assets are looked up in.</summary>
    public Data.DataStore Data => _fixedData ?? Assets.Data;

    private readonly Dictionary<AssetId, Handle<Model>> _models = new();
    private readonly Dictionary<ShapeKind, Handle<Mesh>> _shapes = new();

    public Assets.AssetStore Assets { get; }
    public Renderer Renderer { get; }
    public Input Input { get; }
    public Audio Audio { get; }

    public Handle<Model> Model(AssetId id)
    {
        Refresh();
        if (!_models.TryGetValue(id, out var handle)) _models[id] = handle = Renderer.Models.Load(Assets, id);
        return handle;
    }

    public Handle<Mesh> Shape(ShapeKind kind)
    {
        if (!_shapes.TryGetValue(kind, out var handle)) _shapes[kind] = handle = Renderer.Meshes.Create(Shapes.Build(kind), kind.ToString());
        return handle;
    }

    /// <summary>Content was built again: models loaded from the old build are let go.</summary>
    private void Refresh()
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
    }
}

/// <summary>A place in a game: its objects, and how it looks. The editor makes these; <see cref="SceneFile"/> saves them.</summary>
public sealed class Scene
{
    private readonly List<SceneObject> _objects = new();
    private readonly List<SceneObject> _doomed = new();

    public Scene(SceneHost host) => (Host, Menus) = (host, new Menus(this));

    public SceneHost Host { get; }
    public string Name { get; set; } = "";
    /// <summary>A 3D scene has depth and sunlight; a 2D one looks straight at x and y, one unit to a pixel at zoom 1.</summary>
    public bool Is3D { get; set; }
    public Vector3 Background = new(0.13f, 0.12f, 0.17f);
    /// <summary>3D: light things like the real world, with shadows, instead of in the engine's flat cel-shaded steps.</summary>
    public bool Realistic;
    /// <summary>3D: where the sun stands, in degrees: up from the horizon, then around.</summary>
    public Vector2 Sun = new(50, -40);

    public IReadOnlyList<SceneObject> Objects => _objects;
    /// <summary>Seconds since the scene started playing.</summary>
    public double Seconds { get; internal set; }
    /// <summary>The last number given to an object. New objects count on from here, so a number is never used twice.</summary>
    internal int LastId { get; set; }
    /// <summary>The scene asked for with <see cref="Load"/>, switched to after the update.</summary>
    internal string? Next { get; private set; }

    /// <summary>The first active object with this name, or null.</summary>
    public SceneObject? Find(string name)
    {
        foreach (var o in _objects)
            if (o.Active && !o.Destroyed && o.Name == name) return o;
        return null;
    }

    /// <summary>The object with this name, switched off ones too: how a script gets a template to <see cref="Spawn"/>.</summary>
    public SceneObject? FindTemplate(string name) => _objects.FirstOrDefault(o => !o.Destroyed && o.Name == name);

    /// <summary>Every component of a kind on active objects.</summary>
    public IEnumerable<T> All<T>() where T : Behaviour
    {
        foreach (var o in _objects.ToArray())
            if (o.Active && !o.Destroyed)
                foreach (var b in o.Behaviours.ToArray())
                    if (b is T t) yield return t;
    }

    public SceneObject Add(string name)
    {
        var o = new SceneObject { Name = name };
        Insert(_objects.Count, o);
        return o;
    }

    internal void Insert(int index, SceneObject o)
    {
        if (o.Id == 0) o.Id = ++LastId;
        else LastId = Math.Max(LastId, o.Id);
        o.Scene = this;
        o.Destroyed = false;
        _objects.Insert(Math.Clamp(index, 0, _objects.Count), o);
    }

    internal void RemoveNow(SceneObject o)
    {
        _objects.Remove(o);
        o.Destroyed = true;
    }

    /// <summary>Put a copy of <paramref name="template"/>, components and all, into the scene, switched on.</summary>
    public SceneObject Spawn(SceneObject template, Vector3 position)
    {
        ArgumentNullException.ThrowIfNull(template);
        var o = new SceneObject { Name = template.Name, Position = position, Rotation = template.Rotation, Scale = template.Scale };
        foreach (var b in template.Behaviours)
            if (b is not MissingBehaviour) o.Add(b.Copy<Behaviour>());
        Insert(_objects.Count, o);
        return o;
    }

    public SceneObject Spawn(SceneObject template, Vector2 position) => Spawn(template, new Vector3(position, template.Position.Z));

    public void Destroy(SceneObject o)
    {
        if (o.Destroyed) return;
        o.Destroyed = true;
        _doomed.Add(o);
    }

    internal void Sweep()
    {
        foreach (var o in _doomed) _objects.Remove(o);
        _doomed.Clear();
    }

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
            var here = source.Object is { Destroyed: false, Active: true };
            if (!here && source.Loop) Host.Audio.Stop(sound, 0.1f);
            else if (here) Host.Audio.SetPosition(sound, source.Object.Position);
            if (!Host.Audio.IsPlaying(sound)) _sounding.RemoveAt(i);
        }
    }

    /// <summary>Go to another scene of the project by name (or this one again, to restart it) after this update.</summary>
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
    internal void Draw(bool editing, Action<Behaviour, Exception> failed)
    {
        var renderer = Host.Renderer;
        renderer.ClearColor = new Vector4(Background, 1);
        Menus.BeginDraw();
        if (Is3D)
        {
            var light = renderer.Lighting;
            light.Style = Realistic ? LightingStyle.Realistic : LightingStyle.Toon;
            light.HazeColor = Background;
            var (up, around) = (Sun.X * MathF.PI / 180f, Sun.Y * MathF.PI / 180f);
            light.ToLight = new Vector3(MathF.Sin(around) * MathF.Cos(up), MathF.Sin(up), -MathF.Cos(around) * MathF.Cos(up));
        }
        foreach (var o in _objects.ToArray())
        {
            if (!o.Active || o.Destroyed) continue;
            foreach (var b in o.Behaviours.ToArray())
            {
                if (b.Faulted || (editing && b.GetType().Assembly != typeof(Behaviour).Assembly)) continue;
                try { b.Draw(renderer); }
                catch (Exception ex)
                {
                    b.Faulted = true;
                    failed(b, ex);
                }
            }
        }
    }
}
