using Rose.Assets;
using Rose.Gpu;
using Rose.Platform;
using Rose.Render;
using SDL3;

namespace Rose;

/// <summary>The engine owns the loop. Games implement <see cref="IGame"/> and call <see cref="Run"/>.</summary>
public static class Engine
{
    /// <summary>Open the window, run a game until it ends, and clean up. Returns only then.</summary>
    /// <param name="game">The game to run.</param>
    /// <param name="options">The window, the content and so on.</param>
    /// <returns>The exit code for the program: 0 when all went well.</returns>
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

    private static void Loop(IGame game, GameContext context, Renderer renderer, FixedClock clock, EngineOptions options)
    {
        var last = SDL.GetTicksNS();
        var started = last;
        var frames = 0;
        var (running, holds, types) = (true, false, false);
        while (running)
        {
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
            var elapsed = options.FixedFrameDelta ?? (now - last) / 1e9;
            last = now;

            var steps = clock.Advance(elapsed);
            for (var i = 0; i < steps; i++)
                game.FixedUpdate(clock.StepSnapshot(i, steps));
            var time = clock.Snapshot();
            game.Update(time);
            context.Input.EndFrame();
            if (context.Input.HoldsMouse != holds) SDL.SetWindowRelativeMouseMode(context.Window.Handle, holds = context.Input.HoldsMouse);
            if ((context.Input.IsTyping || context.Overlays.Any(o => o.WantsTextInput)) != types)
            {
                // Also what makes the system show its help for writing in Chinese or Japanese.
                if (types = !types) SDL.StartTextInput(context.Window.Handle);
                else SDL.StopTextInput(context.Window.Handle);
            }
            game.Render(time, renderer);
            foreach (var overlay in context.Overlays) overlay.Frame(time);
            context.Audio.Update();

            if (context.Quitting) running = false;

            frames++;
            var lastFrame = !running || (options.MaxFrames > 0 && frames >= options.MaxFrames)
                || (options.MaxSeconds > 0 && (now - started) / 1e9 >= options.MaxSeconds);
            var presented = renderer.EndFrame(lastFrame ? options.CapturePath : null);
            if (lastFrame) running = false;
            // Minimized or hidden: no swapchain image, so nothing paces the loop. Don't spin a core.
            else if (!presented && options.FixedFrameDelta is null) SDL.Delay(16);
        }
    }
}
