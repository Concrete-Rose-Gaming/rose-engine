using SDL3;

namespace Rose.Editor;

/// <summary>What the editor remembers between runs: the projects opened lately.</summary>
internal sealed class Settings
{
    private static string? File => SDL.GetPrefPath("ConcreteRose", "RoseEditor") is { Length: > 0 } folder ? Path.Combine(folder, "recent.txt") : null;

    public List<string> Recent { get; } = new();

    public static Settings Load()
    {
        var s = new Settings();
        try { if (File is { } f && System.IO.File.Exists(f)) s.Recent.AddRange(System.IO.File.ReadAllLines(f).Where(l => l.Length > 0).Take(10)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return s;
    }

    public void Opened(string folder)
    {
        Recent.Remove(folder);
        Recent.Insert(0, folder);
        if (Recent.Count > 10) Recent.RemoveAt(10);
        Save();
    }

    public void Save()
    {
        try { if (File is { } f) System.IO.File.WriteAllLines(f, Recent); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
