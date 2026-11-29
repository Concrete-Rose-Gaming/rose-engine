#if ROSE_STATIC
// Release entry point: the game linked directly into one executable (Native AOT, mobile).
//   Sandbox                          open the window
//   Sandbox --headless [--ticks N]   no window, no SDL: run the server simulation and replication only
//   --net-loss 0.1 --net-delay 3     simulate a bad link between the in-process server and client
using System.Globalization;
using Rose;

for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--net-loss") Sandbox.SandboxGame.Loss = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
    if (args[i] == "--net-delay") Sandbox.SandboxGame.DelayTicks = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
}

if (args.Contains("--headless"))
{
    long ticks = 0;
    for (var i = 0; i < args.Length - 1; i++)
        if (args[i] == "--ticks") ticks = long.Parse(args[i + 1], CultureInfo.InvariantCulture);
    return Sandbox.HeadlessServer.Run(ticks, args.Contains("--unpaced"));
}

return Rose.Engine.Run(new Sandbox.SandboxGame(), Rose.EngineOptions.Parse(args, new Rose.EngineOptions
{
    Title = "Rose Sandbox",
    ContentDirectory = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Built"),
    TickRate = 20,
}));
#endif
