using SDL3;

namespace Rose.Platform;

/// <summary>
/// Owns the SDL window. Deliberately not an IPlatform abstraction: SDL is the abstraction layer,
/// this just makes it C#-shaped (errors become exceptions, lifetime is owned).
/// </summary>
public sealed class Window : IDisposable
{
    /// <summary>The SDL window, for calls of your own.</summary>
    public nint Handle { get; private set; }

    /// <summary>Open a window. Throws an <see cref="SdlException"/> when that fails.</summary>
    /// <param name="title">What it is called.</param>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="hidden">Do not show it, for tests.</param>
    /// <param name="beside">A place on the screen to open it at, over all others and without taking the keyboard. Null: where the system puts it.</param>
    public Window(string title, int width, int height, bool hidden = false, (int X, int Y)? beside = null)
    {
        var flags = SDL.WindowFlags.Resizable | SDL.WindowFlags.HighPixelDensity;
        if (hidden) flags |= SDL.WindowFlags.Hidden;
        if (beside is not { } place)
        {
            Handle = Sdl.Check(SDL.CreateWindow(title, width, height, flags), "SDL_CreateWindow");
            return;
        }
        SDL.SetHint(SDL.Hints.WindowActivateWhenShown, "0");
        Handle = Sdl.Check(SDL.CreateWindow(title, width, height, flags | SDL.WindowFlags.AlwaysOnTop | SDL.WindowFlags.Hidden), "SDL_CreateWindow");
        // Where windows place themselves (Wayland) this does nothing.
        SDL.SetWindowPosition(Handle, place.X, place.Y);
        if (!hidden) SDL.ShowWindow(Handle);
    }

    /// <summary>What the window is called.</summary>
    public string Title
    {
        get => SDL.GetWindowTitle(Handle);
        set => Sdl.Check(SDL.SetWindowTitle(Handle, value), "SDL_SetWindowTitle");
    }

    /// <summary>The size of the picture in it in pixels, which can be more than its size on the desktop.</summary>
    public (int Width, int Height) SizeInPixels
    {
        get
        {
            Sdl.Check(SDL.GetWindowSizeInPixels(Handle, out var w, out var h), "SDL_GetWindowSizeInPixels");
            return (w, h);
        }
    }

    /// <summary>Framebuffer pixels per window unit: 2 on a typical high-density screen.</summary>
    public float PixelDensity
    {
        get
        {
            var d = SDL.GetWindowPixelDensity(Handle);
            return d > 0 ? d : 1f;
        }
    }

    /// <summary>Close the window.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        SDL.DestroyWindow(Handle);
        Handle = 0;
    }
}
