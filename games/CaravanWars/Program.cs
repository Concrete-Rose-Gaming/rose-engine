#if ROSE_STATIC
// Release entry point: the game linked directly into one executable (Native AOT).
using CaravanWars;
using Rose;

try
{
    return Engine.Run(new CaravanGame(), EngineOptions.Parse(args, new EngineOptions
    {
        Title = "Project 4X-2",
        ContentDirectory = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Built"),
        TickRate = 20,
    }));
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
{
    Log.Error(ex.Message);
    return 1;
}
#endif
