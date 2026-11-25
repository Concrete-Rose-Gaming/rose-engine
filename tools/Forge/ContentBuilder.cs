using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Rose.Formats;

namespace Rose.Forge;

public sealed record ContentRoot(string Mount, string Directory);

public sealed record BuildOptions
{
    public required IReadOnlyList<ContentRoot> Roots { get; init; }
    public required string OutputDirectory { get; init; }
    /// <summary>Generate typed accessors for this mount into <see cref="CodegenPath"/>.</summary>
    public string? CodegenMount { get; init; }
    public string? CodegenPath { get; init; }
    public string CodegenNamespace { get; init; } = "Game";
    /// <summary>Fail the build when total output exceeds this many bytes (0 = no limit).</summary>
    public long BudgetBytes { get; init; }
}

public sealed record BuildResult(int Imported, int Cached, int Failed, long TotalBytes, IReadOnlyDictionary<AssetKind, long> BytesByKind, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Failed == 0 && Errors.Count == 0;
}

/// <summary>
/// Walks the content roots, imports every changed asset in parallel, writes the manifest, the typed
/// accessors and a size report. Cache key = hash(source bytes, importer name+version, settings).
/// </summary>
public sealed class ContentBuilder
{
    private const string CacheFile = "forge-cache.txt";
    private readonly IReadOnlyList<IImporter> _importers;

    public ContentBuilder(IReadOnlyList<IImporter>? importers = null) =>
        _importers = importers ?? [new TextureImporter(), new ShaderImporter()];

    private sealed record Job(ContentRoot Root, string SourcePath, string Name, IImporter Importer);

    public BuildResult Build(BuildOptions options, TextWriter? log = null)
    {
        log ??= TextWriter.Null;
        var sw = Stopwatch.StartNew();
        var outDir = Path.GetFullPath(options.OutputDirectory);
        Directory.CreateDirectory(outDir);
        // One build per output folder at a time; a second build waits for the first.
        using var buildLock = AcquireLock(Path.Combine(outDir, ".forge.lock"));
        var cachePath = Path.Combine(outDir, CacheFile);
        var cache = LoadCache(cachePath);

        var jobs = new List<Job>();
        var errors = new ConcurrentBag<string>();
        foreach (var root in options.Roots)
        {
            if (!Directory.Exists(root.Directory)) { errors.Add($"Content root '{root.Mount}' not found: {root.Directory}"); continue; }
            // Skip symlinked folders and files: a link loop would otherwise recurse until the OS gives up.
            var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
            foreach (var file in Directory.EnumerateFiles(root.Directory, "*", walk).Order(StringComparer.Ordinal))
            {
                if (file.EndsWith(".meta", StringComparison.Ordinal)) continue;
                var importer = _importers.FirstOrDefault(i => i.Handles(file));
                if (importer is null) continue;
                var rel = Path.GetRelativePath(root.Directory, file).Replace('\\', '/');
                var name = $"{root.Mount}/{StripLastExtension(rel)}";
                jobs.Add(new Job(root, file, name, importer));
            }
        }

        var entries = new ConcurrentBag<ManifestEntry>();
        var newCache = new ConcurrentDictionary<AssetId, string>();
        var seenIds = new ConcurrentDictionary<AssetId, string>();
        int imported = 0, cached = 0, failed = 0;

        // Metas are created serially so two jobs can never race on the same sidecar.
        var metas = new Dictionary<Job, MetaFile>();
        foreach (var job in jobs)
        {
            try
            {
                metas[job] = MetaFile.LoadOrCreate(job.SourcePath, out var created);
                if (created) log.WriteLine($"  new meta  {job.Name}");
            }
            catch (Exception ex) { errors.Add($"{job.SourcePath}: {ex.Message}"); failed++; }
        }

        Parallel.ForEach(metas, kv =>
        {
            var (job, meta) = (kv.Key, kv.Value);
            try
            {
                if (!seenIds.TryAdd(meta.Id, job.SourcePath))
                    throw new InvalidDataException($"duplicate guid {meta.Id}, also used by {seenIds[meta.Id]}. Delete one .meta to give it a new id.");
                var source = File.ReadAllBytes(job.SourcePath);
                var input = new ImportInput(job.SourcePath, source, meta);
                var key = CacheKey(source, job.Importer, meta, job.Importer.Dependencies(input));
                (string Key, string File)? existing = cache.TryGetValue(meta.Id, out var c) ? c : null;
                string fileName;
                long size;
                if (existing is not null && existing.Value.Key == key && File.Exists(Path.Combine(outDir, existing.Value.File)))
                {
                    fileName = existing.Value.File;
                    size = new FileInfo(Path.Combine(outDir, fileName)).Length;
                    Interlocked.Increment(ref cached);
                }
                else
                {
                    var output = job.Importer.Import(input);
                    fileName = meta.Id + output.Extension;
                    WriteAtomic(Path.Combine(outDir, fileName), output.Data);
                    size = output.Data.Length;
                    Interlocked.Increment(ref imported);
                    log.WriteLine($"  imported  {job.Name}");
                }
                newCache[meta.Id] = $"{key} {fileName}";
                entries.Add(new ManifestEntry(meta.Id, job.Importer.Kind, job.Name, fileName, key, size));
            }
            catch (Exception ex)
            {
                errors.Add($"{job.SourcePath}: {ex.Message}");
                Interlocked.Increment(ref failed);
            }
        });

        var manifest = new Manifest();
        manifest.Entries.AddRange(entries.OrderBy(e => e.Name, StringComparer.Ordinal));

        var duplicateNames = manifest.Entries.GroupBy(e => e.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var dup in duplicateNames) errors.Add($"Two assets map to the name '{dup}' (same file name, different extension?)");

        var byKind = manifest.Entries.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Sum(e => e.Bytes));
        var total = byKind.Values.Sum();

        // Keep the cache for every asset that did import, so fixing one broken asset doesn't reimport the rest.
        SaveCache(cachePath, newCache);
        if (errors.IsEmpty)
        {
            using (var ms = new MemoryStream())
            {
                manifest.Write(ms);
                WriteAtomic(Path.Combine(outDir, Manifest.FileName), ms.ToArray());
            }
            DeleteStaleOutputs(outDir, manifest);
            if (options.CodegenPath is not null && options.CodegenMount is not null)
                WriteIfChanged(options.CodegenPath, AccessorGenerator.Generate(manifest, options.CodegenMount, options.CodegenNamespace));
        }

        log.WriteLine();
        log.WriteLine(SizeReport(byKind, total, options.BudgetBytes));
        log.WriteLine($"Forge: {imported} imported, {cached} cached, {failed} failed in {sw.ElapsedMilliseconds} ms");

        if (options.BudgetBytes > 0 && total > options.BudgetBytes)
            errors.Add($"Content is {Mb(total)}, over the {Mb(options.BudgetBytes)} budget");

        return new BuildResult(imported, cached, failed, total, byKind, errors.ToList());
    }

    internal static string CacheKey(byte[] source, IImporter importer, MetaFile meta, IEnumerable<string>? dependencies = null)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(source);
        h.AppendData(Encoding.UTF8.GetBytes($"\0{importer.Name}\0{importer.Version}\0{meta.CanonicalSettings}"));
        foreach (var dep in dependencies ?? [])
        {
            h.AppendData(Encoding.UTF8.GetBytes($"\0dep\0{dep}\0"));
            h.AppendData(File.ReadAllBytes(dep));
        }
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }

    private static FileStream AcquireLock(string path)
    {
        var deadline = DateTime.UtcNow.AddMinutes(5);
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(50); }
        }
    }

    private static string StripLastExtension(string rel)
    {
        var dot = rel.LastIndexOf('.');
        var slash = rel.LastIndexOf('/');
        return dot > slash ? rel[..dot] : rel;
    }

    private static Dictionary<AssetId, (string Key, string File)> LoadCache(string path)
    {
        var result = new Dictionary<AssetId, (string, string)>();
        if (!File.Exists(path)) return result;
        foreach (var line in File.ReadAllLines(path))
        {
            var parts = line.Split(' ');
            if (parts.Length == 3 && Guid.TryParse(parts[0], out var g) && !parts[2].Contains('/') && !parts[2].Contains(".."))
                result[new AssetId(g)] = (parts[1], parts[2]);
        }
        return result;
    }

    private static void SaveCache(string path, IDictionary<AssetId, string> cache) =>
        File.WriteAllLines(path, cache.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}"));

    private static void DeleteStaleOutputs(string outDir, Manifest manifest)
    {
        var live = manifest.Entries.Select(e => e.File).ToHashSet(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(outDir))
        {
            var name = Path.GetFileName(file);
            if ((name.EndsWith(".rtex", StringComparison.Ordinal) || name.EndsWith(".rshader", StringComparison.Ordinal)) && !live.Contains(name))
                File.Delete(file);
        }
    }

    private static void WriteAtomic(string path, byte[] data)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    private static void WriteIfChanged(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text);
    }

    private static string Mb(long bytes) => $"{bytes / (1024.0 * 1024.0):0.00} MB";

    internal static string SizeReport(IReadOnlyDictionary<AssetKind, long> byKind, long total, long budget)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Content size");
        foreach (var (kind, bytes) in byKind.OrderByDescending(kv => kv.Value))
            sb.AppendLine($"  {kind,-10} {Mb(bytes),12}");
        sb.Append($"  {"Total",-10} {Mb(total),12}");
        if (budget > 0) sb.Append($"   (budget {Mb(budget)}, {100.0 * total / budget:0.0}% used)");
        return sb.ToString();
    }
}
