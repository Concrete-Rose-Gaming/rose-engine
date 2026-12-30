using System.Reflection;
using System.Runtime.Loader;

namespace Rose.Host;

/// <summary>
/// Loads a game assembly into a collectible AssemblyLoadContext (constraint 1). Engine assemblies are
/// always resolved from the default context, so type identity holds across reloads: an
/// <see cref="IGame"/> from the game is the same IGame the engine knows.
/// </summary>
public sealed class GameLoader
{
    private sealed class GameLoadContext(string gamePath) : AssemblyLoadContext($"game:{Path.GetFileName(gamePath)}", isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(gamePath);

        protected override Assembly? Load(AssemblyName name)
        {
            // Engine assemblies are shared with the host so IGame and every engine type keep one identity.
            if (name.Name is { } n && SharedAssemblies.Contains(n))
                return Default.LoadFromAssemblyName(name);
            // The game's own dependencies load (collectibly) here; everything else, including the BCL,
            // falls through to the default context.
            var path = _resolver.ResolveAssemblyToPath(name);
            return path is null ? null : LoadFromAssemblyPath(path);
        }

        protected override nint LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? 0 : LoadUnmanagedDllFromPath(path);
        }
    }

    /// <summary>Assemblies that must always come from the host. Add engine-level libraries here.</summary>
    public static readonly HashSet<string> SharedAssemblies = new(StringComparer.Ordinal) { "Rose.Core", "Rose.Sim", "Rose.Net", "LiteNetLib", "Rose.Engine", "SDL3-CS", "Rose.Tools", "Hexa.NET.ImGui", "HexaGen.Runtime" };

    private GameLoadContext? _context;

    public IGame Load(string gameAssemblyPath)
    {
        var path = Path.GetFullPath(gameAssemblyPath);
        if (!File.Exists(path)) throw new FileNotFoundException($"Game assembly not found: {path}", path);
        _context = new GameLoadContext(path);
        // Load from a stream so the file on disk stays unlocked for the next build (needed for hot reload).
        using var stream = File.OpenRead(path);
        var assembly = _context.LoadFromStream(stream);
        var attr = assembly.GetCustomAttribute<RoseGameAttribute>()
            ?? throw new InvalidOperationException($"{Path.GetFileName(path)} has no [assembly: RoseGame(typeof(...))] attribute");
        if (!typeof(IGame).IsAssignableFrom(attr.GameType))
            throw new InvalidOperationException($"{attr.GameType} does not implement IGame (is the game sharing the host's Rose.Engine?)");
        return (IGame)Activator.CreateInstance(attr.GameType)!;
    }

    /// <summary>Begin unloading the game. The context is collected once nothing references the game's types.</summary>
    public WeakReference Unload()
    {
        var weak = new WeakReference(_context);
        _context?.Unload();
        _context = null;
        return weak;
    }
}
