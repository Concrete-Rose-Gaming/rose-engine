using Rose.Gpu;
using SDL3;

namespace Rose;

/// <summary>
/// Something drawn on top of the game every frame with its own input: the developer tools (ImGui) are
/// the first. Register with <see cref="GameContext.AddOverlay"/>; the engine disposes it on shutdown,
/// before the GPU device goes away.
/// </summary>
public interface IOverlay : IDisposable
{
    /// <summary>Every SDL event, before the engine looks at it. Return true to swallow it (e.g. typing in a text box).</summary>
    /// <param name="e">The event, as SDL gives it.</param>
    bool OnEvent(in SDL.Event e);
    /// <summary>Once per rendered frame, after <see cref="IGame.Render"/>: build this frame's UI.</summary>
    /// <param name="time">The time of this frame.</param>
    void Frame(in Time time);
    /// <summary>Somebody writes in it. The engine turns the system's text input on and off, for the game and what lies over it together.</summary>
    bool WantsTextInput => false;
    /// <summary>Queue this frame's GPU uploads. Runs before the frame's copy pass.</summary>
    /// <param name="uploader">Takes what has to go to the graphics card.</param>
    void Upload(StagingUploader uploader);
    /// <summary>Record draws into the open render pass, after the sprites. May run twice a frame (screen and capture).</summary>
    /// <param name="commandBuffer">The SDL command buffer of this frame.</param>
    /// <param name="renderPass">The open render pass to draw in.</param>
    /// <param name="format">The colour format of what is drawn into.</param>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="height">Its height in pixels.</param>
    void Draw(nint commandBuffer, nint renderPass, SDL.GPUTextureFormat format, uint width, uint height);
}
