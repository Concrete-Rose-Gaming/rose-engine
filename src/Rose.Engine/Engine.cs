using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using Rose.Render;
using SDL3;

namespace Rose;

/// <summary>The engine owns the loop. Games implement <see cref="IGame"/> and call <see cref="Run"/>.</summary>
public static class Engine
{
    public static int Run(IGame game, EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(game);
        Sdl.Check(SDL.Init(SDL.InitFlags.Video | SDL.InitFlags.Events), "SDL_Init");
        // A game without them is still a game.
        if (!SDL.InitSubSystem(SDL.InitFlags.Gamepad)) Log.Warn($"Gamepads do not work: {SDL.GetError()}");
        try
        {
            using var window = new Window(options.Title, options.Width, options.Height, options.HiddenWindow, options.Beside);
            using var device = new GpuDevice(window, options.GpuDebug);
            using var uploader = new StagingUploader(device);
            using var assets = new AssetStore(device, uploader, options.ContentDirectory);
            using var renderer = new Renderer(device, window, assets, uploader);
            using var audio = new Audio(assets, options.NoSound);
            Log.Info($"Rose Engine {EngineVersion.Text} on {device.Driver} ({device.ShaderFormat}), sound on {audio.Driver}, {assets.Manifest.Entries.Count} assets");

            var context = new GameContext(assets, renderer, window, audio, options);
            if (!(options.TickRate > 0)) throw new ArgumentOutOfRangeException(nameof(options), "TickRate must be positive");
            var clock = new FixedClock(1.0 / options.TickRate);
            Exception? failure = null;
            try
            {
                game.Init(context);
                Loop(game, context, renderer, clock, options);
            }
            catch (Exception ex)
            {
                failure = ex;
                throw;
            }
            finally
            {
                try { game.Shutdown(); }
                catch (Exception ex) when (failure is not null)
                {
                    // Don't let a failing Shutdown hide the error that caused it.
                    Log.Error($"IGame.Shutdown also failed: {ex}");
                }
                finally
                {
                    // Overlays hold GPU resources: release them while the device still exists.
                    SDL.WaitForGPUIdle(device.Handle);
                    context.DisposeOverlays();
                }
            }
            return 0;
        }
        finally
        {
            SDL.Quit();
        }
    }

    /// <summary>
    /// Start a game in a web page, where the browser has the loop: it calls what this returns once a frame, until that gives false.
    /// SDL has been started before, and <paramref name="device"/> is the SDL_GPU device made then. Part of the browser trial (games/WebTrial).
    /// </summary>
    public static Func<bool> StartInPage(IGame game, EngineOptions options, nint device)
    {
        var window = new Window(options.Title, options.Width, options.Height);
        var gpu = new GpuDevice(window, options.GpuDebug, device);
        var uploader = new StagingUploader(gpu);
        var assets = new AssetStore(gpu, uploader, options.ContentDirectory);
        var renderer = new Renderer(gpu, window, assets, uploader);
        var audio = new Audio(assets, options.NoSound);
        Log.Info($"Rose Engine {EngineVersion.Text} on {gpu.Driver} ({gpu.ShaderFormat}), sound on {audio.Driver}, {assets.Manifest.Entries.Count} assets");
        var context = new GameContext(assets, renderer, window, audio, options);
        game.Init(context);
        return new FrameLoop(game, context, renderer, new FixedClock(1.0 / options.TickRate), options).Step;
    }

    private static void Loop(IGame game, GameContext context, Renderer renderer, FixedClock clock, EngineOptions options)
    {
        var frames = new FrameLoop(game, context, renderer, clock, options);
        while (frames.Step())
            // Minimized or hidden: no swapchain image, so nothing paces the loop. Don't spin a core.
            if (!frames.Presented && options.FixedFrameDelta is null) SDL.Delay(16);
    }
}

/// <summary>What the engine does every frame: events, the simulation's steps, the game's drawing and the sound.</summary>
internal sealed class FrameLoop(IGame game, GameContext context, Renderer renderer, FixedClock clock, EngineOptions options)
{
    private readonly ulong _started = SDL.GetTicksNS();
    private ulong _last = SDL.GetTicksNS();
    private int _frames;
    private bool _holds, _types;

    /// <summary>False when the last frame was not shown, as with a minimized window.</summary>
    public bool Presented { get; private set; }

    /// <summary>One frame. False when it was the last.</summary>
    public bool Step()
    {
        var running = true;
        context.Input.PixelDensity = context.Window.PixelDensity;
        context.Input.Origin = renderer.View is { } view ? new System.Numerics.Vector2(view.X, view.Y) : default;
        while (SDL.PollEvent(out var e))
        {
            var consumed = false;
            foreach (var overlay in context.Overlays)
                consumed |= overlay.OnEvent(in e);
            context.Input.Handle(e, consumed);
            if (consumed && (SDL.EventType)e.Type is not (SDL.EventType.Quit or SDL.EventType.WindowCloseRequested)) continue;
            switch ((SDL.EventType)e.Type)
            {
                case SDL.EventType.Quit:
                case SDL.EventType.WindowCloseRequested:
                    if (context.ConfirmQuit?.Invoke() ?? true) running = false;
                    break;
                case SDL.EventType.KeyDown when e.Key.Scancode == SDL.Scancode.Escape && context.EscapeQuits:
                    running = false;
                    break;
            }
        }

        var now = SDL.GetTicksNS();
        var elapsed = options.FixedFrameDelta ?? (now - _last) / 1e9;
        _last = now;

        var steps = clock.Advance(elapsed);
        for (var i = 0; i < steps; i++)
            game.FixedUpdate(clock.StepSnapshot(i, steps));
        var time = clock.Snapshot();
        game.Update(time);
        context.Input.EndFrame();
        if (context.Input.HoldsMouse != _holds) SDL.SetWindowRelativeMouseMode(context.Window.Handle, _holds = context.Input.HoldsMouse);
        if (context.Input.IsTyping != _types)
        {
            // Also what makes the system show its help for writing in Chinese or Japanese.
            if (_types = context.Input.IsTyping) SDL.StartTextInput(context.Window.Handle);
            else SDL.StopTextInput(context.Window.Handle);
        }
        game.Render(time, renderer);
        foreach (var overlay in context.Overlays) overlay.Frame(time);
        context.Audio.Update();

        if (context.Quitting) running = false;

        _frames++;
        var lastFrame = !running || (options.MaxFrames > 0 && _frames >= options.MaxFrames)
            || (options.MaxSeconds > 0 && (now - _started) / 1e9 >= options.MaxSeconds);
        Presented = renderer.EndFrame(lastFrame ? options.CapturePath : null);
        return !lastFrame;
    }
}
