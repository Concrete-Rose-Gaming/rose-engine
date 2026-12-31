using System.Diagnostics;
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
    private HashSet<(SceneObject A, SceneObject B)> _touching = new(), _before = new();
    private readonly List<(SceneObject A, SceneObject B)> _pairs = new();

    /// <param name="scene">The scene to start in. It is changed by playing: give it a copy to keep the original.</param>
    /// <param name="load">Opens another scene by name.</param>
    /// <param name="error">Told about every script error.</param>
    /// <summary>Play a scene.</summary>
    public ScenePlayer(Scene scene, Func<string, Scene> load, Action<string>? error = null)
    {
        Scene = scene;
        _load = load;
        _error = error ?? Log.Error;
        var audio = scene.Host.Audio;
        scene.Host.Progress.Clear();
        BringMe();
        _volumes = [audio.MasterVolume, .. Enum.GetValues<SoundBus>().Select(audio.GetVolume)];
    }

    private readonly float[] _volumes;

    /// <summary>In a game for one, the one comes in as soon as the scene starts.</summary>
    private void BringMe()
    {
        if (Scene.Role != SceneRole.Alone || Scene.Me is not null || !Scene.All<PlayerStart>().Any()) return;
        var me = new Player(1, "Player", Scene.Host.Input) { IsMe = true, Progress = Scene.Progress };
        Scene.PlayerList.Add(me);
        Bring(me);
    }

    private void Bring(Player player)
    {
        try { Scene.Bring(player); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { _error($"No player came in: {ex.Message}"); }
    }

    /// <summary>Somebody comes into the game. Every script that runs hears it once.</summary>
    internal void Join(Player player)
    {
        Scene.PlayerList.Add(player);
        if (Scene.Decides) Bring(player);
        Each(b => { if (b.Started) b.OnJoin(player); });
    }

    /// <summary>Somebody leaves, and what is theirs goes with them.</summary>
    internal void Quit(Player player)
    {
        Each(b => { if (b.Started) b.OnQuit(player); });
        Scene.PlayerList.Remove(player);
        if (Scene.Decides)
            foreach (var o in Scene.Objects.Where(o => o.Player == player).ToArray()) o.Destroy();
        Scene.Sweep();
    }

    /// <summary>With a player: one step of what is theirs and runs here ahead of the server, as the server does it.</summary>
    internal void StepMine(IEnumerable<Behaviour> mine, float seconds, int steps)
    {
        var all = mine.Where(b => b.RunsOn == RunsOn.ServerAndOwner && !b.Faulted && b.Object is { ActiveInScene: true }).ToList();
        Scene.StepSeconds = seconds;
        foreach (var b in all)
        {
            if (!b.Started && b.Object is not null) Try(b, Begin);
            if (!b.Faulted && b.Object is not null) Try(b, b => b.Update(seconds * steps));
        }
        for (var i = 0; i < steps; i++)
            foreach (var b in all)
                if (!b.Faulted && b.Object is not null) Try(b, b => b.FixedUpdate(seconds));
    }

    /// <summary>One message to one component.</summary>
    internal void Tell(Behaviour b, Action<Behaviour> what)
    {
        if (!b.Faulted && b.Object is not null) Try(b, what);
    }

    /// <summary>What a player asks of one component. Their words may be anything, so what fails is only their message.</summary>
    internal void Ask(Behaviour b, Player player, string message)
    {
        if (b.Faulted || b.Object is null) return;
        ScriptGuard.RunForSomebody(b, (player, message), static (b, asked) => b.OnAsked(asked.player, asked.message), Fail, (b, ex) =>
        {
            // Somebody who does it all the time must not fill the log.
            if (_refusedAt is { } last && Stopwatch.GetElapsedTime(last) < TimeSpan.FromSeconds(10)) return;
            _refusedAt = Stopwatch.GetTimestamp();
            _error($"{b.DataTypeName} on '{b.Object?.Name}' could not take what player {player.Number} asked, and goes on without it: {WhatHappened(ex)}");
        });
    }

    private long? _refusedAt;

    /// <summary>With a player: the server went on to another scene.</summary>
    internal Scene Open(string name) => _load(name);

    /// <summary>Back from a server: the game goes on here, alone.</summary>
    internal void GoAlone(string scene)
    {
        Enter(_load(scene), withPlayers: false);
        BringMe();
    }

    /// <param name="withPlayers">They were in the last one of the server's too.</param>
    internal void Go(Scene next, bool withPlayers)
    {
        var (role, wire) = (next.Role, next.Wire);
        Enter(next, withPlayers);
        (next.Role, next.Wire) = (role, wire);
    }

    /// <summary>The scene that is played. It is another one after <see cref="Scene.Load"/>.</summary>
    public Scene Scene { get; private set; }
    /// <summary>Set to have the time of everything measured.</summary>
    internal SceneTimings? Timings { get; set; }

    /// <summary>One step of the game: scripts, physics and touches.</summary>
    /// <param name="seconds">The time of one step.</param>
    public void FixedUpdate(float seconds)
    {
        if (Scene.Host.Connection is { } server) server.FixedUpdate(this, seconds);
        else StepHere(seconds);
    }

    /// <summary>One frame of the game: scripts, animations and menus.</summary>
    /// <param name="seconds">The time since the last frame.</param>
    public void Update(float seconds)
    {
        if (Scene.Host.Connection is { } server) server.Update(this, seconds);
        else UpdateHere(seconds);
    }

    internal void StepHere(float seconds)
    {
        Scene.Debug.Begin(fixedStep: true);
        StartNew();
        var still = Scene.StandsStill;
        Scene.StepSeconds = seconds;
        // What a script made in its Start has not started yet: it does so in the next frame, and comes along from there.
        Each(b => { if (b.Started && (!still || b.RunsWhilePaused) && !Scene.Waits(b)) b.FixedUpdate(seconds); });
        if (!still)
        {
            if (Scene.Physics is null && Scene.All<Body>().Any()) Scene.Physics = new Physics(Scene);
            var since = Stopwatch.GetTimestamp();
            Scene.Physics?.Step(seconds);
            FindPairs();
            if (Timings is { } timings) timings.Physics += Stopwatch.GetTimestamp() - since;
            Touch();
        }
        After();
    }

    internal void UpdateHere(float seconds)
    {
        StartNew();
        Scene.Menus.Update(Try);
        Scene.Host.Input.HoldsMouse = false; // a camera that needs it asks each time, and in a menu none does
        var still = Scene.StandsStill;
        if (!still) Scene.Seconds += seconds;
        Scene.Debug.Begin(fixedStep: false);
        Each(b => { if (b.Started && (!still || b.RunsWhilePaused) && !Scene.Waits(b)) b.Update(seconds); });
        After();
        Listen();
    }

    /// <summary>Draw the scene as the player sees it.</summary>
    public void Draw()
    {
        Scene.Host.Views.Make(Scene, parts: true, editing: false, Fail);
        PlaceCamera();
        if (Scene.MainCamera is { FillsWindow: false }) Scene.Host.Renderer.Effects = null; // its part has them
        // Where no camera fills the window, only their parts of it show anything.
        Scene.Draw(editing: false, Fail, Timings, Scene.MainCamera is { FillsWindow: false } ? Shown.Screen : Shown.Everything);
        Scene.Host.Views.DrawParts(Scene);
    }

    /// <summary>Playing is over: silence, no more physics, and loudness and keys as they were before the player changed them.</summary>
    public void Stop()
    {
        Scene.Physics?.Dispose();
        Scene.Physics = null;
        var audio = Scene.Host.Audio;
        audio.StopAll();
        Scene.Host.Input.StopCatching();
        Scene.Host.Input.StopTyping();
        Scene.Host.Input.HoldsMouse = false;
        Scene.Host.Controls.Reset();
        audio.MasterVolume = _volumes[0];
        foreach (var bus in Enum.GetValues<SoundBus>()) audio.SetVolume(bus, _volumes[1 + (int)bus]);
    }

    private void StartNew()
    {
        Each(static b =>
        {
            if (!b.Started) Begin(b);
        });
        Scene.Menus.Start();
        if (_musicBefore is not { } asked) return;
        // A scene that brings no music of its own is not left with the last one's.
        if (Scene.Host.Audio.MusicAsked == asked) Scene.Host.Audio.StopMusic();
        _musicBefore = null;
    }

    private static void Begin(Behaviour b)
    {
        b.Started = true;
        b.Start();
        if (b.Object is null) return; // it took itself off
        foreach (var player in b.Scene.Players.ToArray()) b.OnJoin(player);
    }

    /// <summary>How often music was asked for before this scene began.</summary>
    private int? _musicBefore;

    /// <summary>Placed sounds are heard from the camera, wherever this update has put it.</summary>
    private void Listen()
    {
        var camera = Scene.MainCamera?.Object;
        Scene.Host.Audio.Listener = new Listener(camera?.WorldPosition ?? default, Scene.Is3D && camera is not null ? Vector3.Transform(Vector3.UnitX, camera.WorldOrientation) : Vector3.UnitX, !Scene.Is3D);
        Scene.MoveSounds();
    }

    private void Each(Action<Behaviour> action)
    {
        foreach (var (o, _) in Scene.Tree)
        {
            if (o.Behaviours.Count == 0 || !o.ActiveInScene) continue;
            // As they are now: what one of them adds or takes off counts from the next time on. One list serves for all, also
            // when a script makes something that goes through here itself, which then comes after.
            var from = _each.Count;
            for (var i = 0; i < o.Behaviours.Count; i++) _each.Add(o.Behaviours[i]);
            var to = _each.Count;
            for (var i = from; i < to && !o.Destroyed; i++)
            {
                var b = _each[i];
                if (!b.Faulted && Scene.Runs(b)) Try(b, action);
            }
            _each.RemoveRange(from, _each.Count - from);
        }
    }

    private readonly List<Behaviour> _each = new();

    private void Try(Behaviour b, Action<Behaviour> action) => ScriptGuard.Run(b, action, static (b, action) => action(b), _fail ??= Fail, Timings);

    private Action<Behaviour, Exception>? _fail; // one for all calls: making it anew each time is garbage

    private void Fail(Behaviour b, Exception ex) => _error($"{b.DataTypeName} on '{b.Object?.Name}' stopped: {WhatHappened(ex)}");

    private static string WhatHappened(Exception ex)
    {
        if (ex is ScriptException script) return $"{script.Message}{(script.File is null ? "" : $" ({script.File}:line {script.Line})")}";
        // The first line of the stack is where in the script it happened.
        var where = ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:line", StringComparison.Ordinal))?.Trim();
        return $"{ex.GetType().Name}: {ex.Message}{(where is null ? "" : $" ({where})")}";
    }

    private void FindPairs()
    {
        Collisions.Pairs(Scene, _pairs);
        Scene.Physics?.AddPairs(_pairs);
    }

    private void Touch()
    {
        (_before, _touching) = (_touching, _before);
        _touching.Clear();
        foreach (var (a, b) in _pairs)
        {
            if (!_touching.Add((a, b)) || _before.Contains((a, b))) continue;
            Tell(a, b, static (me, other) => me.OnTouch(other));
            Tell(b, a, static (me, other) => me.OnTouch(other));
        }
        foreach (var (a, b) in _before)
        {
            if (_touching.Contains((a, b))) continue;
            Tell(a, b, static (me, other) => me.OnLeave(other));
            Tell(b, a, static (me, other) => me.OnLeave(other));
        }

        void Tell(SceneObject me, SceneObject other, Action<Behaviour, SceneObject> what)
        {
            foreach (var b in me.Behaviours.ToArray())
            {
                if (me.Destroyed) return;
                if (!b.Faulted && b.Started && Scene.Runs(b)) Try(b, x => what(x, other));
            }
        }
    }

    private void After()
    {
        Scene.Sweep();
        if (Scene.NextGame is { } game)
        {
            Scene.NextGame = null;
            try
            {
                var saved = SaveFile.Read(Scene.Host.Saves.Read(game), Scene.Host, out var progress);
                Scene.Host.Progress.Replace(progress);
                Enter(saved, withPlayers: false);
                Resume();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _error($"Could not load the game '{game}': {ex.Message}");
            }
            return;
        }
        if (Scene.Next is not { } next) return;
        if (!Scene.Decides)
        {
            _error($"Only the server can go to scene '{next}', for everybody: ask it to with TellServer");
            Scene.Load(null!);
            return;
        }
        try
        {
            Enter(_load(next));
            foreach (var player in Scene.Players.ToArray()) Bring(player);
            BringMe();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _error($"Could not go to scene '{next}': {ex.Message}");
            Scene.Load(null!);
        }
    }

    private void Enter(Scene next, bool withPlayers = true)
    {
        if (withPlayers) next.TakeOver(Scene);
        Scene.Physics?.Dispose();
        Scene.Physics = null;
        Scene = next;
        _touching.Clear();
        Scene.Host.Input.StopCatching(); // a key asked for by a button of the last scene
        Scene.Host.Audio.StopLoops();
        _musicBefore = Scene.Host.Audio.MusicAsked;
    }

    /// <summary>A saved game goes on: what touched when it was saved is not told again, and scripts have started long ago.</summary>
    private void Resume()
    {
        Scene.Menus.SkipStart();
        Collisions.Pairs(Scene, _pairs);
        foreach (var pair in _pairs) _touching.Add(pair);
        // What is switched off now started once too.
        foreach (var (o, _) in Scene.Tree)
            foreach (var b in o.Behaviours.ToArray())
                if (b.Started && !o.Destroyed) Try(b, static b => b.OnLoaded());
    }

    /// <summary>Look through the scene's camera. A scene without one is seen from its middle.</summary>
    private void PlaceCamera()
    {
        var renderer = Scene.Host.Renderer;
        (renderer.Effects, Scene.Unseen) = (null, null);
        if (Scene.MainCamera is { } c) c.Apply(renderer);
        else GameCamera.Place(renderer.Camera, renderer.ViewSize, Scene.Is3D, Scene.Is3D ? new Vector3(0, 3, -8) : default, Scene.Is3D ? SceneObject.FromDegrees(new Vector3(15, 0, 0)) : Quaternion.Identity, 720, 50);
    }
}
