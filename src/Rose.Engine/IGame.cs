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
    /// <summary>Called once at the start: load assets, declare the input, make the world.</summary>
    /// <param name="context">The engine's services. Keep it, to use them later.</param>
    void Init(GameContext context);
    /// <summary>Simulation. Runs zero or more times per frame at <see cref="Time.Fixed"/>.</summary>
    /// <param name="time">The time of this step.</param>
    void FixedUpdate(in Time time);
    /// <summary>Per-frame, render-rate logic that is not simulation (cameras, cosmetic animation).</summary>
    /// <param name="time">The time of this frame.</param>
    void Update(in Time time);
    /// <summary>Submit draws. Interpolate with <see cref="Time.Alpha"/>.</summary>
    /// <param name="time">The time of this frame.</param>
    /// <param name="renderer">What to draw with.</param>
    void Render(in Time time, Renderer renderer);
    /// <summary>Called once at the end: free what the game made.</summary>
    void Shutdown();
}

/// <summary>Tells the dev host which type in a game assembly implements <see cref="IGame"/>.</summary>
/// <param name="gameType">The class of the game. It needs a constructor without parameters.</param>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RoseGameAttribute(
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type gameType) : Attribute
{
    /// <summary>The class of the game.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type GameType { get; } = gameType;
}

/// <summary>The engine's services, which a game gets when it starts.</summary>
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

    /// <summary>Loads the content that Forge built.</summary>
    public AssetStore Assets { get; }
    /// <summary>Draws.</summary>
    public Renderer Renderer { get; }
    /// <summary>The window.</summary>
    public Window Window { get; }
    /// <summary>Sound effects and music.</summary>
    public Audio Audio { get; }
    /// <summary>How the engine was started.</summary>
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
    /// <summary>What is drawn over the game, such as developer tools.</summary>
    public IReadOnlyList<IOverlay> Overlays => _overlays;

    /// <summary>Draw <paramref name="overlay"/> over the game and give it input first. The engine disposes it at shutdown.</summary>
    /// <param name="overlay">What to draw. One that is there already is not added again.</param>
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
