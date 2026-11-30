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
    bool OnEvent(in SDL.Event e);
    /// <summary>Once per rendered frame, after <see cref="IGame.Render"/>: build this frame's UI.</summary>
    void Frame(in Time time);
    /// <summary>Queue this frame's GPU uploads. Runs before the frame's copy pass.</summary>
    void Upload(StagingUploader uploader);
    /// <summary>Record draws into the open render pass, after the sprites. May run twice a frame (screen and capture).</summary>
    void Draw(nint commandBuffer, nint renderPass, SDL.GPUTextureFormat format, uint width, uint height);
}
