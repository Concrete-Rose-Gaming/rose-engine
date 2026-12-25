#if ROSE_STATIC
// Release entry point: the viewer linked into one executable. Flags: see ModelViewerGame.
using Rose;
using ModelViewer;

try
{
    return Engine.Run(new ModelViewerGame(), EngineOptions.Parse(args, new EngineOptions
    {
        Title = "Rose Model Viewer",
        ContentDirectory = EngineOptions.ShippedContentDirectory("ModelViewer"),
    }));
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
{
    Log.Error(ex.Message);
    return 1;
}
#endif
