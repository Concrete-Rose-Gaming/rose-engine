namespace Rose;

/// <summary>How the engine starts: the window, where the content is, and settings for tests.</summary>
public sealed record EngineOptions
{
    /// <summary>What the window is called.</summary>
    public string Title { get; init; } = "Rose Engine";
    /// <summary>The width of the window at the start.</summary>
    public int Width { get; init; } = 1280;
    /// <summary>The height of the window at the start.</summary>
    public int Height { get; init; } = 720;
    /// <summary>Directory holding Forge output (manifest.bin and compiled assets).</summary>
    public string ContentDirectory { get; init; } = "Built";
    /// <summary>Stop after this many rendered frames. 0 runs until the window closes.</summary>
    public int MaxFrames { get; init; }
    /// <summary>Stop after this many seconds of real time. 0 runs until the window closes.</summary>
    public double MaxSeconds { get; init; }
    /// <summary>If set, the last frame (MaxFrames, or the frame the window closes) is written here as a PNG.</summary>
    public string? CapturePath { get; init; }
    /// <summary>If set, each frame advances the clock by exactly this many seconds (deterministic tests).</summary>
    public double? FixedFrameDelta { get; init; }
    /// <summary>Fixed simulation ticks per second. The MMO server runs at 20; the client matches it.</summary>
    public double TickRate { get; init; } = 60;
    /// <summary>Run without showing the window, for tests.</summary>
    public bool HiddenWindow { get; init; }
    /// <summary>Opens the window at this place on the screen, over all others and without taking the keyboard: Rose Editor's way to show other players beside it.</summary>
    public (int X, int Y)? Beside { get; init; }
    /// <summary>Let the graphics driver check every call and report mistakes. Slow.</summary>
    public bool GpuDebug { get; init; }
    /// <summary>Play sounds to nobody: everything behaves the same, but the speakers are left alone.</summary>
    public bool NoSound { get; init; }
    /// <summary>Open the developer tools (F1) at startup, in builds that include them.</summary>
    public bool ShowDevTools { get; init; }
    /// <summary>The whole command line, so a game can read its own flags under either host.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// Where a release build finds its content. <c>Built/&lt;game&gt;</c> next to the executable when several games
    /// share a folder (scripts/package.sh), else <c>Built</c> next to it, else the Resources folder of a macOS .app
    /// bundle (code signing wants data kept out of Contents/MacOS).
    /// </summary>
    /// <param name="game">The name of the game's own folder in Built.</param>
    public static string ShippedContentDirectory(string game)
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "Built");
        // A Mac app keeps its content in Resources, beside the folder its program is in.
        if (OperatingSystem.IsMacOS() && !Directory.Exists(beside)) beside = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Built"));
        var own = Path.Combine(beside, game);
        return Directory.Exists(own) ? own : beside;
    }

    /// <summary>
    /// Parse the engine's shared command-line flags; unknown arguments are left for the game.
    /// Throws <see cref="ArgumentException"/> (naming the flag) on a bad value.
    /// </summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="defaults">What holds where no flag says otherwise.</param>
    public static EngineOptions Parse(string[] args, EngineOptions? defaults = null)
    {
        try
        {
            return ParseUnchecked(args, defaults);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw new ArgumentException($"Bad engine option: {ex.Message} ({string.Join(' ', args)})", ex);
        }
    }

    private static EngineOptions ParseUnchecked(string[] args, EngineOptions? defaults)
    {
        var o = (defaults ?? new EngineOptions()) with { Arguments = args.ToArray() };
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--content": o = o with { ContentDirectory = Next() }; break;
                case "--frames": o = o with { MaxFrames = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--seconds": o = o with { MaxSeconds = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--capture": o = o with { CapturePath = Next() }; break;
                case "--fixed-delta": o = o with { FixedFrameDelta = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--tick-rate": o = o with { TickRate = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) }; break;
                case "--hidden": o = o with { HiddenWindow = true }; break;
                case "--beside":
                    var place = Next().Split(',');
                    o = o with { Beside = (int.Parse(place[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(place[1], System.Globalization.CultureInfo.InvariantCulture)) };
                    break;
                case "--gpu-debug": o = o with { GpuDebug = true }; break;
                case "--no-sound": o = o with { NoSound = true }; break;
                case "--dev-tools": o = o with { ShowDevTools = true }; break;
                case "--size":
                    var parts = Next().Split('x');
                    o = o with { Width = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Height = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) };
                    break;
            }
        }
        if (o.MaxFrames < 0 || o.MaxSeconds < 0 || !(o.TickRate is > 0 and <= 1000) || o.Width <= 0 || o.Height <= 0 || o.FixedFrameDelta is <= 0)
            throw new ArgumentException("Engine options out of range: --frames and --seconds must be 0 or more, --tick-rate 0 to 1000, --size positive, --fixed-delta positive");
        return o;
    }
}
