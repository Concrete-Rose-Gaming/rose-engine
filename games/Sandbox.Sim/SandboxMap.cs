using Rose.Formats;
using Rose.Maps;

namespace Sandbox.Sim;

/// <summary>
/// The Sandbox's zone map: a yard with a hut, and a bridge you can walk over and under. Drawn in LDtk
/// (games/Sandbox/Content/Maps/crossing.ldtk) and compiled by Forge. It is embedded here so that the
/// server stays a single file and always has the same walls as the client it was built with.
/// </summary>
public static class SandboxMap
{
    public static TileMap Map { get; } = Load();

    private static TileMap Load()
    {
        using var stream = typeof(SandboxMap).Assembly.GetManifestResourceStream("crossing.rmap")
            ?? throw new InvalidOperationException("The Sandbox map is missing from this build: run scripts/build-content.sh");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return new TileMap(MapFile.Read(bytes));
    }
}
