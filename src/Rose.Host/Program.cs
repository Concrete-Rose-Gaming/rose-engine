using Rose;
using Rose.Host;

// rose --game games/Sandbox/bin/Debug/net10.0/Sandbox.dll --content games/Sandbox/Built [--frames N --capture out.png ...]
string? gamePath = null;
for (var i = 0; i < args.Length - 1; i++)
    if (args[i] == "--game") gamePath = args[i + 1];
if (gamePath is null)
{
    Console.Error.WriteLine("usage: rose --game path/to/Game.dll [--content Built] [--frames N] [--capture file.png] [--fixed-delta s] [--hidden] [--size WxH]");
    return 2;
}

try
{
    var loader = new GameLoader();
    var game = loader.Load(gamePath);
    var options = EngineOptions.Parse(args, new EngineOptions
    {
        Title = $"Rose — {Path.GetFileNameWithoutExtension(gamePath)} (dev)",
        ContentDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(gamePath))!, "Built"),
    });
    return Engine.Run(game, options);
}
catch (Exception ex)
{
    Log.Error(ex.ToString());
    return 1;
}
