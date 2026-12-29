using System.Numerics;

namespace Rose.Scenes;

/// <summary>
/// Plays a scene: starts components, updates them, tells them what they touch, and changes scene when asked. A script
/// that throws is reported and switched off; the rest of the game goes on.
/// </summary>
public sealed class ScenePlayer
{
    private readonly Func<string, Scene> _load;
    private readonly Action<string> _error;
    private HashSet<(int, int)> _touching = new(), _before = new();
    private readonly List<(SceneObject A, SceneObject B)> _pairs = new();

    /// <param name="scene">The scene to start in. It is changed by playing: give it a copy to keep the original.</param>
    /// <param name="load">Opens another scene by name.</param>
    /// <param name="error">Told about every script error.</param>
    public ScenePlayer(Scene scene, Func<string, Scene> load, Action<string>? error = null)
    {
        Scene = scene;
        _load = load;
        _error = error ?? Log.Error;
    }

    public Scene Scene { get; private set; }

    public void FixedUpdate(float seconds)
    {
        StartNew();
        Each(b => b.FixedUpdate(seconds));
        Touch();
        After();
    }

    public void Update(float seconds)
    {
        StartNew();
        Scene.Seconds += seconds;
        Each(b => b.Update(seconds));
        After();
        Listen();
    }

    public void Draw()
    {
        PlaceCamera();
        Scene.Draw(editing: false, Fail);
    }

    /// <summary>Playing is over: silence.</summary>
    public void Stop() => Scene.Host.Audio.StopAll();

    private void StartNew()
    {
        Each(static b =>
        {
            if (b.Started) return;
            b.Started = true;
            b.Start();
        });
        if (_musicBefore is not { } asked) return;
        // A scene that brings no music of its own is not left with the last one's.
        if (Scene.Host.Audio.MusicAsked == asked) Scene.Host.Audio.StopMusic();
        _musicBefore = null;
    }

    /// <summary>How often music was asked for before this scene began.</summary>
    private int? _musicBefore;

    /// <summary>Placed sounds are heard from the camera, wherever this update has put it.</summary>
    private void Listen()
    {
        var camera = Scene.All<GameCamera>().FirstOrDefault()?.Object;
        Scene.Host.Audio.Listener = new Listener(camera?.Position ?? default, Scene.Is3D && camera is not null ? Vector3.Transform(Vector3.UnitX, camera.Orientation) : Vector3.UnitX, !Scene.Is3D);
        Scene.MoveSounds();
    }

    private void Each(Action<Behaviour> action)
    {
        foreach (var o in Scene.Objects.ToArray())
        {
            if (!o.Active) continue;
            foreach (var b in o.Behaviours.ToArray())
            {
                if (o.Destroyed) break;
                if (!b.Faulted) Try(b, action);
            }
        }
    }

    private void Try(Behaviour b, Action<Behaviour> action)
    {
        try { action(b); }
        catch (Exception ex) { Fail(b, ex); }
    }

    private void Fail(Behaviour b, Exception ex)
    {
        b.Faulted = true;
        // The first line of the stack is where in the script it happened.
        var where = ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:line", StringComparison.Ordinal))?.Trim();
        _error($"{b.DataTypeName} on '{b.Object?.Name}' stopped: {ex.GetType().Name}: {ex.Message}{(where is null ? "" : $" ({where})")}");
    }

    private void Touch()
    {
        Collisions.Pairs(Scene, _pairs);
        (_before, _touching) = (_touching, _before);
        _touching.Clear();
        foreach (var (a, b) in _pairs)
        {
            _touching.Add((a.Id, b.Id));
            if (_before.Contains((a.Id, b.Id))) continue;
            Tell(a, b);
            Tell(b, a);
        }

        void Tell(SceneObject me, SceneObject other)
        {
            foreach (var b in me.Behaviours.ToArray())
            {
                if (me.Destroyed || other.Destroyed) return;
                if (!b.Faulted && b.Started) Try(b, x => x.OnTouch(other));
            }
        }
    }

    private void After()
    {
        Scene.Sweep();
        if (Scene.Next is not { } next) return;
        try
        {
            Scene = _load(next);
            _touching.Clear();
            Scene.Host.Audio.StopLoops();
            _musicBefore = Scene.Host.Audio.MusicAsked;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _error($"Could not go to scene '{next}': {ex.Message}");
            Scene.Load(null!);
        }
    }

    /// <summary>Look through the scene's first camera. A scene without one is seen from its middle.</summary>
    private void PlaceCamera()
    {
        var camera = Scene.Host.Renderer.Camera;
        var size = Scene.Host.Renderer.ViewSize;
        if (Scene.All<GameCamera>().FirstOrDefault() is { } c) c.Apply(camera, size);
        else GameCamera.Place(camera, size, Scene.Is3D, Scene.Is3D ? new Vector3(0, 3, -8) : default, Scene.Is3D ? new Vector3(15, 0, 0) : default, 720, 50);
    }
}
