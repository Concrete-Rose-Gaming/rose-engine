using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Rose;

[assembly: SupportedOSPlatform("browser")]

namespace WebTrial;

public static partial class Program
{
    private static Func<bool>? _step;
    private static TrialGame? _game;

    public static void Main() { }

    /// <summary>Put a file of the game's content where the engine reads it. The files a browser's page has are only in memory.</summary>
    [JSExport]
    internal static void Put(string name, byte[] data)
    {
        Directory.CreateDirectory("/Built");
        File.WriteAllBytes("/Built/" + name, data);
    }

    [JSExport]
    internal static void Start(int device, int width, int height, string arguments)
    {
        var args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _game = new TrialGame();
        _step = Engine.StartInPage(_game, EngineOptions.Parse(args, new EngineOptions
        {
            Title = "Rose Engine in a browser", ContentDirectory = "/Built", Width = width, Height = height, NoSound = true,
        }), device);
    }

    [JSExport]
    internal static bool Step() => _step!();

    /// <summary>Milliseconds of C# and SDL in the average frame since the last call, and the frames.</summary>
    [JSExport]
    internal static string Took() => _game!.Took();
}
