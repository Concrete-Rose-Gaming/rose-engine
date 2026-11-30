#if ROSE_STATIC
// Release entry point: the game linked directly into one executable (Native AOT, mobile).
//   Sandbox                          open the window
//   Sandbox --headless [--ticks N]   no window, no SDL: run the server simulation and replication only
//   --net-loss 0.1 --net-delay 3     simulate a bad link between the in-process server and client
using System.Globalization;
using Rose;

const string usage = "usage: Sandbox [--headless [--ticks N] [--unpaced]] [--net-loss 0..1] [--net-delay ticks] [engine options]";
long ticks = 0;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] is not ("--net-loss" or "--net-delay" or "--ticks")) continue;
    var value = i + 1 < args.Length ? args[i + 1] : "";
    var ok = args[i] switch
    {
        "--net-loss" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var loss) && loss is >= 0 and <= 1
            && Set(() => Sandbox.SandboxGame.Loss = loss),
        "--net-delay" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay) && delay is >= 0 and <= 1000
            && Set(() => Sandbox.SandboxGame.DelayTicks = delay),
        _ => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks >= 0,
    };
    if (!ok)
    {
        Console.Error.WriteLine($"{args[i]}: bad value '{value}'\n{usage}");
        return 2;
    }
    i++;
}

if (args.Contains("--headless"))
    return Sandbox.HeadlessServer.Run(ticks, args.Contains("--unpaced"));

return Rose.Engine.Run(new Sandbox.SandboxGame(), Rose.EngineOptions.Parse(args, new Rose.EngineOptions
{
    Title = "Rose Sandbox",
    ContentDirectory = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Built"),
    TickRate = 20,
}));

static bool Set(Action apply) { apply(); return true; }
#endif
