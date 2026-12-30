using System.Globalization;
using System.IO.Compression;

namespace Rose.Server;

/// <summary>
/// Copies of a server's accounts folder, with what players have in it: one zip file each, which holds everything as it was at
/// one moment. Made while the server runs too, by it or by another process. The newest <see cref="Most"/> are kept.
/// </summary>
public sealed class Backups(string accounts, string folder)
{
    public const int Most = 14;
    private const string Before = "rose-", Pattern = "yyyy-MM-dd-HHmmss";

    /// <summary>The newest last.</summary>
    public IReadOnlyList<string> All() => !Directory.Exists(folder) ? [] :
        Directory.GetFiles(folder, Before + "*.zip").Where(f => When(f) is not null).Order(StringComparer.Ordinal).ToArray();

    private static DateTime? When(string file) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file)[Before.Length..], Pattern, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when) ? when : null;

    /// <summary>Make one now, and say where it is.</summary>
    public string Make()
    {
        if (!Directory.Exists(accounts)) throw new DirectoryNotFoundException($"There is no accounts folder {accounts}");
        ServerFiles.CreatePrivateFolder(folder);
        var path = Path.Combine(folder, Before + DateTime.UtcNow.ToString(Pattern, CultureInfo.InvariantCulture) + ".zip");
        var part = path + ".part";
        var saves = PlayerFolder.Of(accounts);
        try
        {
            using (var file = ServerFiles.CreatePrivate(part))
            {
                // Nothing changes in either folder while they are copied, so nobody's things are in it twice or not at all.
                using var noAccounts = ServerFiles.Lock(accounts);
                using var noSaves = Directory.Exists(saves) ? ServerFiles.Lock(saves) : null;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    AddAll(zip, accounts, "");
                    if (Directory.Exists(saves)) AddAll(zip, saves, Path.GetFileName(saves) + "/");
                }
                file.Flush(flushToDisk: true);
            }
            File.Move(part, path, overwrite: true);
        }
        finally { File.Delete(part); }
        var all = All();
        for (var i = 0; i < all.Count - Most; i++) File.Delete(all[i]);
        return path;
    }

    private static void AddAll(ZipArchive zip, string from, string into)
    {
        foreach (var file in Directory.EnumerateFiles(from))
            if (Path.GetExtension(file) is ".json" or ".pfx") zip.CreateEntryFromFile(file, into + Path.GetFileName(file), CompressionLevel.Fastest);
    }

    /// <summary>Put a backup back, in an accounts folder that is empty or not there yet.</summary>
    public static void Restore(string backup, string accounts)
    {
        if (Directory.Exists(accounts) && Directory.EnumerateFileSystemEntries(accounts).Any())
            throw new IOException($"{accounts} has accounts in it. Stop the server and move that folder away first");
        using var zip = ZipFile.OpenRead(backup);
        if (!zip.Entries.Any(e => e.FullName == "login.pfx")) throw new InvalidDataException($"{backup} is not a backup of a server");
        ServerFiles.CreatePrivateFolder(accounts);
        ServerFiles.CreatePrivateFolder(PlayerFolder.Of(accounts));
        foreach (var entry in zip.Entries)
        {
            using var from = entry.Open();
            var to = Path.GetFullPath(Path.Combine(accounts, entry.FullName));
            if (!to.StartsWith(Path.GetFullPath(accounts) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidDataException($"{backup} has a file for another folder: {entry.FullName}");
            using var file = ServerFiles.CreatePrivate(to);
            from.CopyTo(file);
        }
    }

    /// <summary>Make one a day for as long as the server runs. Dispose what this returns to stop.</summary>
    public IDisposable EveryDay()
    {
        Timer timer = null!;
        timer = new Timer(_ =>
        {
            var next = TimeSpan.FromHours(1);
            try
            {
                var due = (All().LastOrDefault() is { } last ? When(last)!.Value.AddDays(1) : DateTime.MinValue) - DateTime.UtcNow;
                if (due <= TimeSpan.Zero) Log.Info($"Backup made: {Make()}");
                else if (due < next) next = due;
            }
            catch (Exception ex) { Log.Error($"Could not make a backup, trying again in an hour: {ex.Message}"); }
            try { timer.Change(next, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { } // the server stopped meanwhile
        });
        timer.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
        return timer;
    }
}
