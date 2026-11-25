#if ROSE_STATIC
// Release entry point: the game linked directly into one executable (Native AOT, mobile).
return Rose.Engine.Run(new Sandbox.SandboxGame(), Rose.EngineOptions.Parse(args, new Rose.EngineOptions
{
    Title = "Rose Sandbox",
    ContentDirectory = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Built"),
}));
#endif
