using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Rose;
using Rose.Scenes;
using SDL3;

// An exported game: <Name>(.exe), and Game/ beside it with project.rose, Scenes, Content, Engine and Scripts.dll.
var folder = Path.Combine(AppContext.BaseDirectory, "Game");
try
{
    var project = GameProject.Load(Path.Combine(folder, GameProject.FileName));
    var scripts = Path.Combine(folder, "Scripts.dll");
    if (File.Exists(scripts))
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(scripts);
        // Runs the code the generator wrote to register each script by name.
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
    }
    return Engine.Run(new SceneGame(folder, project), EngineOptions.Parse(args, new EngineOptions
    {
        Title = project.Name, Width = project.Width, Height = project.Height, ContentDirectory = Path.Combine(folder, "Engine"),
    }));
}
catch (Exception ex)
{
    Log.Error(ex.ToString());
    // There is no console on Windows: say it where the player can see it, unless a test is driving.
    if (args.Length == 0) SDL.ShowSimpleMessageBox(SDL.MessageBoxFlags.Error, "The game could not start", ex.Message, 0);
    return 1;
}
