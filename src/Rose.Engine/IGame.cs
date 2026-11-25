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
    internal GameContext(AssetStore assets, Renderer renderer, Window window, EngineOptions options)
    {
        Assets = assets;
        Renderer = renderer;
        Window = window;
        Options = options;
    }

    public AssetStore Assets { get; }
    public Renderer Renderer { get; }
    public Window Window { get; }
    public EngineOptions Options { get; }
}
