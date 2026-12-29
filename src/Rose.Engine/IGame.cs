using System.Diagnostics.CodeAnalysis;
using Rose.Assets;
using Rose.Platform;
using Rose.Render;

namespace Rose;

/// <summary>
/// The only contract between engine and game (constraint 1). The engine owns the loop; the game is a
/// separate assembly that the dev host loads into a collectible AssemblyLoadContext, or that a
/// release build links statically. Keep no engine state in the game's static fields.
/// </summary>
public interface IGame
{
    void Init(GameContext context);
    /// <summary>Simulation. Runs zero or more times per frame at <see cref="Time.Fixed"/>.</summary>
    void FixedUpdate(in Time time);
    /// <summary>Per-frame, render-rate logic that is not simulation (cameras, cosmetic animation).</summary>
    void Update(in Time time);
    /// <summary>Submit draws. Interpolate with <see cref="Time.Alpha"/>.</summary>
    void Render(in Time time, Renderer renderer);
    void Shutdown();
}

/// <summary>Tells the dev host which type in a game assembly implements <see cref="IGame"/>.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RoseGameAttribute(
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type gameType) : Attribute
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type GameType { get; } = gameType;
}

public sealed class GameContext
{
    internal GameContext(AssetStore assets, Renderer renderer, Window window, Audio audio, EngineOptions options)
    {
        Assets = assets;
        Renderer = renderer;
        Window = window;
        Audio = audio;
        Options = options;
    }

    public AssetStore Assets { get; }
    public Renderer Renderer { get; }
    public Window Window { get; }
    /// <summary>Sound effects and music.</summary>
    public Audio Audio { get; }
    public EngineOptions Options { get; }
    /// <summary>Typed input actions (keyboard and mouse). Declare them in Init. Read them in FixedUpdate for the simulation, or in Update for the camera.</summary>
    public Input Input { get; } = new();

    /// <summary>Whether Escape closes the program. On by default, for samples and tests; an editor or a game with menus turns it off.</summary>
    public bool EscapeQuits { get; set; } = true;
    /// <summary>Asked before the window closes; return false to stay open (to offer to save first, say).</summary>
    public Func<bool>? ConfirmQuit { get; set; }
    internal bool Quitting { get; private set; }
    /// <summary>End the program after this frame, without asking <see cref="ConfirmQuit"/>.</summary>
    public void Quit() => Quitting = true;

    private readonly List<IOverlay> _overlays = new();
    public IReadOnlyList<IOverlay> Overlays => _overlays;

    /// <summary>Draw <paramref name="overlay"/> over the game and give it input first. The engine disposes it at shutdown.</summary>
    public void AddOverlay(IOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        if (_overlays.Contains(overlay)) return;
        _overlays.Add(overlay);
        Renderer.Overlays.Add(overlay);
    }

    internal void DisposeOverlays()
    {
        Renderer.Overlays.Clear();
        for (var i = _overlays.Count - 1; i >= 0; i--)
        {
            try { _overlays[i].Dispose(); }
            catch (Exception ex) { Log.Error($"Overlay {_overlays[i].GetType().Name} failed to dispose: {ex.Message}"); }
        }
        _overlays.Clear();
    }
}
