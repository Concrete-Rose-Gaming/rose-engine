#if ROSE_STATIC
// Release entry point: the game linked directly into one executable (Native AOT). Flags: see SandboxOptions.
//   Sandbox                                   listen mode: host the zone locally and join it
//   Sandbox --connect HOST:PORT --token T     join a dedicated server
//   Sandbox --headless [--ticks N]            no window, no SDL: the 1,000-entity replication benchmark
using Rose;
using Sandbox;

SandboxOptions options;
try
{
    options = SandboxOptions.Parse(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"{ex.Message}\nusage: Sandbox [--listen PORT | --connect HOST:PORT --token T | --connect HOST:PORT#CODE (--sign-in | --new-account) NAME [--create-room | --open-room | --any-room | --room CODE] [--name NAME]] [--key FILE] [--net-loss 0..1] [--net-delay ms] [--headless [--ticks N] [--unpaced]] [engine options]");
    return 2;
}

if (options.Headless)
    return HeadlessServer.Run(options.Ticks, options.Unpaced, options.Loss, (int)Math.Round(options.DelayMs / 50.0));

try
{
    return Engine.Run(new SandboxGame(), EngineOptions.Parse(args, new EngineOptions
    {
        Title = "Rose Sandbox",
        ContentDirectory = EngineOptions.ShippedContentDirectory("Sandbox"),
        TickRate = 20,
    }));
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException or System.Net.Sockets.SocketException)
{
    Log.Error(ex.Message);
    return 1;
}
#endif
