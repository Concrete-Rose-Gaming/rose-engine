using SDL3;

namespace Rose.Platform;

/// <summary>Thrown when an SDL call reports failure. Carries SDL_GetError so failures are never silent.</summary>
/// <param name="call">The SDL function that failed.</param>
public sealed class SdlException(string call) : Exception($"{call} failed: {SDL.GetError()}");

internal static class Sdl
{
    public static void Check(bool ok, string call)
    {
        if (!ok) throw new SdlException(call);
    }

    public static nint Check(nint handle, string call)
    {
        if (handle == 0) throw new SdlException(call);
        return handle;
    }
}
