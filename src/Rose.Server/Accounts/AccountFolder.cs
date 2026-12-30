using System.Text.Json;
using System.Text.Json.Serialization;
using Rose.Net;

namespace Rose.Server;

/// <summary>
/// Accounts as files in a folder, one each, that a person can read, copy and back up. Needs nothing installed, and is right
/// for a server on one machine with up to some ten thousand accounts.
/// </summary>
public sealed class AccountFolder : IAccountStore
{
    private const string Before = "player-", After = ".json";
    private readonly string _folder;

    public AccountFolder(string folder)
    {
        _folder = Path.GetFullPath(folder);
        ServerFiles.CreatePrivateFolder(_folder);
    }

    public Account? Find(string name)
    {
        if (!LoginRules.IsName(name)) return null;
        try { return Read(PathOf(name)); }
        catch (FileNotFoundException) { return null; }
    }

    public bool Add(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (!LoginRules.IsName(account.Name)) throw new ArgumentException($"'{account.Name}' is not a name an account can have", nameof(account));
        using var alone = ServerFiles.Lock(_folder);
        var path = PathOf(account.Name);
        if (File.Exists(path)) return false;
        Write(path, account);
        return true;
    }

    public bool Change(string name, Func<Account, Account> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        using var alone = ServerFiles.Lock(_folder);
        if (Find(name) is not { } account) return false;
        Write(PathOf(name), change(account));
        return true;
    }

    public bool Remove(string name)
    {
        using var alone = ServerFiles.Lock(_folder);
        if (Find(name) is null) return false;
        File.Delete(PathOf(name));
        return true;
    }

    public IEnumerable<Account> All() =>
        Directory.GetFiles(_folder, Before + "*" + After).Order(StringComparer.Ordinal).Select(Read).ToList();

    public void Dispose() { }

    /// <summary>The words before the name also keep names such as "con" from being files that Windows can't have.</summary>
    private string PathOf(string name) => Path.Combine(_folder, Before + name.ToLowerInvariant() + After);

    private static Account Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize(ServerFiles.ReadAll(path), AccountJson.Default.Account) ?? throw new InvalidDataException($"{path} is empty");
        }
        catch (JsonException ex) { throw new InvalidDataException($"{path} is not an account file: {ex.Message}", ex); }
    }

    private static void Write(string path, Account account) =>
        ServerFiles.Replace(path, JsonSerializer.SerializeToUtf8Bytes(account, AccountJson.Default.Account));
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Account))]
internal sealed partial class AccountJson : JsonSerializerContext;

/// <summary>Files that hold what players own: whole or not there at all, and for nobody else on the machine to read.</summary>
internal static class ServerFiles
{
    public static void CreatePrivateFolder(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    /// <summary>Hold a folder for one change, against other threads and other processes. Dispose it to let go.</summary>
    public static IDisposable Lock(string folder)
    {
        var path = Path.Combine(folder, ".lock");
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && Environment.TickCount64 < deadline) { Thread.Sleep(5); }
        }
    }

    /// <summary>Write a file so that a crash or a power cut leaves the old one or the new one, never half of one.</summary>
    public static void Replace(string path, ReadOnlySpan<byte> bytes)
    {
        var part = path + ".part";
        using (var stream = CreatePrivate(part))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        Retry(() => File.Move(part, path, overwrite: true));
    }

    public static byte[] ReadAll(string path)
    {
        byte[] bytes = [];
        Retry(() => bytes = File.ReadAllBytes(path));
        return bytes;
    }

    /// <summary>On Windows a file that another thread is just reading can't be replaced, nor read while it is replaced: both are over in a moment.</summary>
    private static void Retry(Action action)
    {
        for (var tries = 0; ; tries++)
        {
            try { action(); return; }
            catch (Exception ex) when (OperatingSystem.IsWindows() && tries < 100 && ex is (IOException and not FileNotFoundException) or UnauthorizedAccessException) { Thread.Sleep(5); }
        }
    }
}
