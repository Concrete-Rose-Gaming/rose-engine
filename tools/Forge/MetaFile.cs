namespace Rose.Forge;

/// <summary>
/// The .meta sidecar beside every source asset: a stable GUID plus human-readable import settings
/// ("key = value" lines, '#' comments). Created on first import; diffable and mergeable.
/// </summary>
public sealed class MetaFile
{
    public required AssetId Id { get; init; }
    public SortedDictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

    public static string PathFor(string sourcePath) => sourcePath + ".meta";

    /// <summary>Settings in canonical form; part of the cache key, so any edit forces a reimport.</summary>
    public string CanonicalSettings => string.Join("\n", Settings.Select(kv => $"{kv.Key}={kv.Value}"));

    public string Get(string key, string fallback) => Settings.TryGetValue(key, out var v) ? v : fallback;

    public static MetaFile LoadOrCreate(string sourcePath, out bool created)
    {
        var path = PathFor(sourcePath);
        if (File.Exists(path))
        {
            created = false;
            return Parse(File.ReadAllText(path), path);
        }
        var meta = new MetaFile { Id = new AssetId(Guid.NewGuid()) };
        try
        {
            // CreateNew: if someone else created the sidecar in the meantime, theirs wins.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream);
            writer.Write(meta.Serialize());
        }
        catch (IOException) when (File.Exists(path))
        {
            created = false;
            return Parse(File.ReadAllText(path), path);
        }
        created = true;
        return meta;
    }

    public static MetaFile Parse(string text, string pathForErrors)
    {
        AssetId? id = null;
        var settings = new List<KeyValuePair<string, string>>();
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) throw new FormatException($"{pathForErrors}:{lineNo}: expected 'key = value'");
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key == "guid")
            {
                if (!Guid.TryParse(value, out var g) || g == Guid.Empty)
                    throw new FormatException($"{pathForErrors}:{lineNo}: invalid guid '{value}'");
                id = new AssetId(g);
            }
            else
            {
                settings.Add(new(key, value));
            }
        }
        if (id is null) throw new FormatException($"{pathForErrors}: missing guid");
        var meta = new MetaFile { Id = id.Value };
        foreach (var kv in settings) meta.Settings[kv.Key] = kv.Value;
        return meta;
    }

    public string Serialize()
    {
        var lines = new List<string> { "# Rose asset metadata. Keep this file with its asset; the guid is its identity.", $"guid = {Id}" };
        lines.AddRange(Settings.Select(kv => $"{kv.Key} = {kv.Value}"));
        return string.Join("\n", lines) + "\n";
    }
}
