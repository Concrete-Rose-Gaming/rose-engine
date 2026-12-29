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
    private readonly IReadOnlyList<ISpriteImporter> _spriteImporters;

    public ContentBuilder(IReadOnlyList<IImporter>? importers = null, IReadOnlyList<ISpriteImporter>? spriteImporters = null)
    {
        _importers = importers ?? [new TextureImporter(), new ShaderImporter(), new GltfImporter(), new LdtkImporter(), new SoundImporter(), new FontImporter()];
        _spriteImporters = spriteImporters ?? [new AsepriteImporter(), new PngSpriteImporter()];
    }

    private sealed record Job(ContentRoot Root, string SourcePath, string Name, IImporter? Importer);
    private sealed record SpriteJob(Job Job, MetaFile Meta, ISpriteImporter Importer);

    public BuildResult Build(BuildOptions options, TextWriter? log = null)
    {
        // Assets are imported on several threads, and a StringWriter does not take that.
        log = TextWriter.Synchronized(log ?? TextWriter.Null);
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
                if (importer is null && !_spriteImporters.Any(s => s.HandlesExtension(file)) && !DataAssets.Handles(file)) continue;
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
        var spriteJobs = new List<SpriteJob>();
        var dataJobs = new List<(Job Job, MetaFile Meta)>();
        foreach (var job in jobs)
        {
            try
            {
                var meta = MetaFile.LoadOrCreate(job.SourcePath, out var created);
                if (created) log.WriteLine($"  new meta  {job.Name}");
                // A sprite importer claims the file when its settings ask for it (e.g. a PNG with an atlas).
                var sprite = _spriteImporters.FirstOrDefault(s => s.Handles(job.SourcePath, meta));
                if (sprite is not null) spriteJobs.Add(new SpriteJob(job, meta, sprite));
                else if (job.Importer is not null) metas[job] = meta;
                else if (DataAssets.Handles(job.SourcePath)) dataJobs.Add((job, meta));
            }
            catch (Exception ex) { errors.Add($"{job.SourcePath}: {ex.Message}"); failed++; }
        }

        Parallel.ForEach(metas, kv =>
        {
            var (job, meta) = (kv.Key, kv.Value);
            var importer = job.Importer!;
            try
            {
                if (!seenIds.TryAdd(meta.Id, job.SourcePath))
                    throw new InvalidDataException($"duplicate guid {meta.Id}, also used by {seenIds[meta.Id]}. Delete one .meta to give it a new id.");
                var source = File.ReadAllBytes(job.SourcePath);
                var input = new ImportInput(job.SourcePath, source, meta);
                var key = CacheKey(source, importer, meta, importer.Dependencies(input));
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
                    var output = importer.Import(input);
                    fileName = meta.Id + output.Extension;
                    WriteAtomic(Path.Combine(outDir, fileName), output.Data);
                    size = output.Data.Length;
                    Interlocked.Increment(ref imported);
                    log.WriteLine($"  imported  {job.Name}");
                }
                newCache[meta.Id] = $"{key} {fileName}";
                entries.Add(new ManifestEntry(meta.Id, importer.Kind, job.Name, fileName, key, size));
            }
            catch (Exception ex)
            {
                errors.Add($"{job.SourcePath}: {ex.Message}");
                Interlocked.Increment(ref failed);
            }
        });

        var spriteStats = BuildSprites(spriteJobs, outDir, cache, newCache, entries, seenIds, errors, log);
        imported += spriteStats.Imported;
        cached += spriteStats.Cached;
        failed += spriteStats.Failed;
        // Data last: its references may name any asset, so every other name must be known first.
        var dataStats = BuildData(dataJobs, outDir, cache, newCache, entries, seenIds, errors, log);
        imported += dataStats.Imported;
        cached += dataStats.Cached;
        failed += dataStats.Failed;

        var manifest = new Manifest();
        manifest.Entries.AddRange(entries.OrderBy(e => e.Name, StringComparer.Ordinal));

        var duplicateNames = manifest.Entries.GroupBy(e => e.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var dup in duplicateNames) errors.Add($"Two assets map to the name '{dup}' (same file name, different extension?). Rename one, or put it in another folder.");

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

    private readonly record struct Stats(int Imported, int Cached, int Failed);

    private sealed record Member(SpriteJob Job, string Key, byte[] Source);

    /// <summary>
    /// Sprites pack into atlas groups: every sprite whose .meta says <c>atlas = name</c> shares that group's
    /// pages; a sprite without one gets a group of its own. A group is rebuilt as a whole when any member,
    /// its settings, or the packer changes, and is otherwise taken from the cache.
    /// </summary>
    private Stats BuildSprites(List<SpriteJob> jobs, string outDir, Dictionary<AssetId, (string Key, string File)> cache,
        ConcurrentDictionary<AssetId, string> newCache, ConcurrentBag<ManifestEntry> entries, ConcurrentDictionary<AssetId, string> seenIds,
        ConcurrentBag<string> errors, TextWriter log)
    {
        var groups = new Dictionary<string, List<Member>>(StringComparer.Ordinal);
        var failed = 0;
        foreach (var sj in jobs)
        {
            try
            {
                if (!seenIds.TryAdd(sj.Meta.Id, sj.Job.SourcePath))
                    throw new InvalidDataException($"duplicate guid {sj.Meta.Id}, also used by {seenIds[sj.Meta.Id]}. Delete one .meta to give it a new id.");
                var atlas = SpriteSettings.Atlas(sj.Meta);
                SpriteSettings.Pivot(sj.Meta); // validate early
                var group = atlas ?? "@" + sj.Job.Name;
                // Read once: the bytes that make the cache key are the bytes that get decoded.
                var bytes = File.ReadAllBytes(sj.Job.SourcePath);
                var key = CacheKey(bytes, sj.Importer.Name, sj.Importer.Version, sj.Meta);
                if (!groups.TryGetValue(group, out var list)) groups[group] = list = new List<Member>();
                list.Add(new Member(sj, key, bytes));
            }
            catch (Exception ex)
            {
                errors.Add($"{sj.Job.SourcePath}: {ex.Message}");
                failed++;
            }
        }

        int imported = 0, cachedCount = 0;
        Parallel.ForEach(groups.OrderBy(g => g.Key, StringComparer.Ordinal), kv =>
        {
            var (group, members) = (kv.Key, kv.Value.OrderBy(m => m.Job.Job.Name, StringComparer.Ordinal).ToList());
            try
            {
                var maxSizes = members.Select(m => SpriteSettings.Int(m.Job.Meta, "atlas_size", AtlasBuilder.DefaultMaxSize, 16, Formats.TextureFile.MaxDimension)).Distinct().ToList();
                if (maxSizes.Count > 1)
                    throw new InvalidDataException($"atlas '{group}': members disagree on atlas_size ({string.Join(", ", maxSizes)})");
                var maxSize = maxSizes[0];
                var groupKey = GroupKey(group, maxSize, members);

                // Cached when every member and every page recorded last time still carries this key.
                var outputs = cache.Where(c => c.Value.Key == groupKey).ToList();
                var pageOutputs = outputs.Where(c => c.Value.File.EndsWith(".rtex", StringComparison.Ordinal)).ToList();
                var hit = members.All(m => cache.TryGetValue(m.Job.Meta.Id, out var c) && c.Key == groupKey && File.Exists(Path.Combine(outDir, c.File)))
                    && pageOutputs.All(p => File.Exists(Path.Combine(outDir, p.Value.File)));
                if (hit)
                {
                    // Page ids are derived from the group name, so a cached page list is exactly 0..n-1.
                    for (var p = 0; p < pageOutputs.Count; p++)
                    {
                        var id = AtlasBuilder.PageId(group, p);
                        if (!cache.TryGetValue(id, out var c) || c.Key != groupKey) { hit = false; break; }
                    }
                }
                if (hit)
                {
                    for (var p = 0; p < pageOutputs.Count; p++)
                        Record(AtlasBuilder.PageId(group, p), AssetKind.Texture, AtlasBuilder.PageName(group, p), cache[AtlasBuilder.PageId(group, p)].File, groupKey);
                    foreach (var m in members)
                        Record(m.Job.Meta.Id, AssetKind.Sprite, m.Job.Job.Name, cache[m.Job.Meta.Id].File, groupKey);
                    Interlocked.Add(ref cachedCount, members.Count);
                    return;
                }

                var decoded = new AtlasMember[members.Count];
                var memberErrors = new ConcurrentBag<string>();
                Parallel.For(0, members.Count, i =>
                {
                    var m = members[i];
                    try
                    {
                        var input = new ImportInput(m.Job.Job.SourcePath, m.Source, m.Job.Meta);
                        var source = m.Job.Importer.Decode(input);
                        if (source.Frames.Count != source.DurationsMs.Count) throw new InvalidDataException("frame and duration counts differ");
                        var pivot = SpriteSettings.Pivot(m.Job.Meta) ?? source.Pivot ?? (0.5f, 0.5f);
                        decoded[i] = new AtlasMember(m.Job.Meta.Id, m.Job.Job.Name, source, pivot);
                    }
                    catch (Exception ex) { memberErrors.Add($"{m.Job.Job.SourcePath}: {ex.Message}"); }
                });
                if (!memberErrors.IsEmpty)
                {
                    foreach (var e in memberErrors) errors.Add(e);
                    if (members.Count > 1) errors.Add($"atlas '{group}' was not built because a member failed");
                    Interlocked.Add(ref failed, members.Count);
                    return;
                }

                var result = AtlasBuilder.Build(group, decoded, maxSize);
                for (var p = 0; p < result.Pages.Count; p++)
                {
                    var (id, name, texture) = result.Pages[p];
                    using var ms = new MemoryStream();
                    texture.Write(ms);
                    var file = id + ".rtex";
                    WriteAtomic(Path.Combine(outDir, file), ms.ToArray());
                    Record(id, AssetKind.Texture, name, file, groupKey, ms.Length);
                }
                foreach (var (id, sprite) in result.Sprites)
                {
                    using var ms = new MemoryStream();
                    sprite.Write(ms);
                    var file = id + ".rsprite";
                    WriteAtomic(Path.Combine(outDir, file), ms.ToArray());
                    Record(id, AssetKind.Sprite, members.First(m => m.Job.Meta.Id == id).Job.Job.Name, file, groupKey, ms.Length);
                }
                Interlocked.Add(ref imported, members.Count);
                log.WriteLine($"  packed    {(group.StartsWith('@') ? group[1..] : "atlas " + group)}: {members.Count} sprite(s), {result.Pages.Count} page(s) "
                    + string.Join(", ", result.Pages.Select(p => $"{p.Texture.Width}x{p.Texture.Height}")));
            }
            catch (Exception ex)
            {
                foreach (var m in members) errors.Add($"{m.Job.Job.SourcePath}: {ex.Message}");
                Interlocked.Add(ref failed, members.Count);
            }
        });
        return new Stats(imported, cachedCount, failed);

        void Record(AssetId id, AssetKind kind, string name, string file, string key, long size = -1)
        {
            if (size < 0) size = new FileInfo(Path.Combine(outDir, file)).Length;
            newCache[id] = $"{key} {file}";
            entries.Add(new ManifestEntry(id, kind, name, file, key, size));
        }
    }

    private static Stats BuildData(List<(Job Job, MetaFile Meta)> jobs, string outDir, Dictionary<AssetId, (string Key, string File)> cache,
        ConcurrentDictionary<AssetId, string> newCache, ConcurrentBag<ManifestEntry> entries, ConcurrentDictionary<AssetId, string> seenIds,
        ConcurrentBag<string> errors, TextWriter log)
    {
        var byName = new Dictionary<string, AssetId>(StringComparer.Ordinal);
        var byId = new Dictionary<AssetId, string>();
        foreach (var e in entries) (byName[e.Name], byId[e.Id]) = (e.Id, e.Name);
        foreach (var (job, meta) in jobs) (byName[job.Name], byId[meta.Id]) = (meta.Id, job.Name);
        int imported = 0, cachedCount = 0, failed = 0;
        foreach (var (job, meta) in jobs)
        {
            try
            {
                if (!seenIds.TryAdd(meta.Id, job.SourcePath))
                    throw new InvalidDataException($"duplicate guid {meta.Id}, also used by {seenIds[meta.Id]}. Delete one .meta to give it a new id.");
                var source = File.ReadAllBytes(job.SourcePath);
                var (output, key) = DataAssets.Compile(job.SourcePath, source, outDir, meta, byName, byId);
                var fileName = meta.Id + DataAssets.OutputExtension;
                var path = Path.Combine(outDir, fileName);
                if (cache.TryGetValue(meta.Id, out var c) && c.Key == key && File.Exists(path)
                    // The inspector saves into the built file too: if the source was then put back, the key matches but the file does not.
                    && File.ReadAllBytes(path).AsSpan().SequenceEqual(output)) cachedCount++;
                else
                {
                    WriteAtomic(path, output);
                    imported++;
                    log.WriteLine($"  built     {job.Name}");
                }
                newCache[meta.Id] = $"{key} {fileName}";
                entries.Add(new ManifestEntry(meta.Id, AssetKind.Data, job.Name, fileName, key, new FileInfo(path).Length));
            }
            catch (Exception ex)
            {
                errors.Add($"{job.SourcePath}: {ex.Message}");
                failed++;
            }
        }
        return new Stats(imported, cachedCount, failed);
    }

    private static string GroupKey(string group, int maxSize, IEnumerable<Member> members)
    {
        var sb = new StringBuilder($"atlas\0{AtlasBuilder.Version}\0{group}\0{maxSize}");
        foreach (var m in members) sb.Append('\0').Append(m.Job.Meta.Id).Append('\0').Append(m.Job.Job.Name).Append('\0').Append(m.Key);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    internal static string CacheKey(byte[] source, IImporter importer, MetaFile meta, IEnumerable<string>? dependencies = null) =>
        CacheKey(source, importer.Name, importer.Version, meta, dependencies);

    internal static string CacheKey(byte[] source, string importerName, int importerVersion, MetaFile meta, IEnumerable<string>? dependencies = null)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(source);
        h.AppendData(Encoding.UTF8.GetBytes($"\0{importerName}\0{importerVersion}\0{meta.CanonicalSettings}"));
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
            if ((name.EndsWith(".rtex", StringComparison.Ordinal) || name.EndsWith(".rshader", StringComparison.Ordinal)
                 || name.EndsWith(".rsprite", StringComparison.Ordinal) || name.EndsWith(".rmap", StringComparison.Ordinal) || name.EndsWith(".rmodel", StringComparison.Ordinal) || name.EndsWith(".rsound", StringComparison.Ordinal) || name.EndsWith(".rfont", StringComparison.Ordinal) || name.EndsWith(DataAssets.OutputExtension, StringComparison.Ordinal)) && !live.Contains(name))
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
