using System.Text;
using System.Text.Json;
using Rose.Data;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>
/// For the rules of a zone (<see cref="IZoneRules{TInput}"/>) that keep something of a player between visits: where they
/// stood, what they carry. The game says what in a class of its own, a <see cref="DataAssetAttribute"/> class like any
/// other; the server reads it before the player comes in, and writes it every half a minute, when they leave and when the
/// server stops. Without a place to keep it (<c>--accounts</c>), every visit is a first one.
/// </summary>
/// <example>
/// <code>
/// [DataAsset]
/// public sealed partial class HeroSave : DataAsset
/// {
///     public int Gold;
///     public List&lt;string&gt; Bag = new();
/// }
/// </code>
/// </example>
public interface IRemembersPlayers<TSave> : IRemembersPlayers where TSave : DataAsset, new()
{
    /// <summary>
    /// Give a player who was just spawned what they had. On a first visit <paramref name="save"/> is as its class starts it.
    /// Called on every visit; what it holds may be from an older build of the game, so check what could have changed.
    /// </summary>
    void LoadPlayer(NetConnection connection, Entity player, TSave save);

    /// <summary>
    /// Put what the player has now in <paramref name="save"/>. It is the same object that <see cref="LoadPlayer"/> got, so a
    /// field left alone keeps what it held.
    /// </summary>
    void SavePlayer(NetConnection connection, Entity player, TSave save);

    DataAsset IRemembersPlayers.NewSave() => new TSave();
    void IRemembersPlayers.Load(NetConnection connection, Entity player, DataAsset save) => LoadPlayer(connection, player, (TSave)save);
    void IRemembersPlayers.Save(NetConnection connection, Entity player, DataAsset save) => SavePlayer(connection, player, (TSave)save);
}

/// <summary>What the server calls. Games implement <see cref="IRemembersPlayers{TSave}"/>.</summary>
public interface IRemembersPlayers
{
    /// <summary>Called once, before anyone joins: keep it to save at once when it matters.</summary>
    void AttachSaves(IPlayerSaves saves) { }
    DataAsset NewSave();
    void Load(NetConnection connection, Entity player, DataAsset save);
    void Save(NetConnection connection, Entity player, DataAsset save);
}

/// <summary>Saving out of turn.</summary>
public interface IPlayerSaves
{
    /// <summary>
    /// Save these players now, as one: after a crash either all of it happened or none. When something goes from one
    /// player to another, save both in the same tick that moves it, or a crash could leave it with both, or with neither.
    /// </summary>
    void SaveNow(params ReadOnlySpan<NetConnection> players);
}

/// <summary>Where what players have is kept, by account. Called from one thread at a time, and not from the one that ticks.</summary>
public interface IPlayerStore : IDisposable
{
    /// <summary>Null if nothing was ever saved.</summary>
    string? Load(ulong account);
    /// <summary>Save all of these or, if it throws, none.</summary>
    void Save(IReadOnlyDictionary<ulong, string> players);
    void Delete(ulong account);
}

/// <summary>
/// The players of a server and the store that remembers them. Reading and writing happen on a thread of its own, in the
/// order asked for, so a slow disk or database never holds up a tick. While the store can't be reached it keeps what is to
/// be written, tries again every second, and lets nobody in whom it can't look up: better that than a player who seems new.
/// </summary>
internal sealed class PlayerKeeper : IDisposable
{
    /// <summary>What a crash can cost a player, at most.</summary>
    public const int SaveEveryMs = 30_000;

    private readonly IPlayerStore _store;
    private readonly Thread _thread;
    private readonly object _gate = new();
    private readonly Queue<(ulong Account, NetConnection? For)> _asked = new(); // no connection: delete it
    private readonly List<(NetConnection For, string? Text, bool Found)> _answers = new();
    private Dictionary<ulong, string> _unsaved = new();
    private bool _stopping;
    private volatile int _failures;
    private int _writing;

    public PlayerKeeper(IPlayerStore store)
    {
        _store = store;
        _thread = new Thread(Work) { Name = "Rose player saves", IsBackground = true };
        _thread.Start();
    }

    /// <summary>Players still to be written.</summary>
    public int Waiting { get { lock (_gate) return _unsaved.Count + _writing; } }
    public bool IsFailing => _failures > 0;

    /// <summary>Look a player up. The answer comes out of <see cref="Answers"/>.</summary>
    public void Ask(NetConnection connection)
    {
        lock (_gate)
        {
            _asked.Enqueue((connection.AccountId, connection));
            Monitor.Pulse(_gate);
        }
    }

    /// <summary>All of these belong together.</summary>
    public void Keep(ReadOnlySpan<(ulong Account, string Text)> players)
    {
        if (players.Length == 0) return;
        lock (_gate)
        {
            foreach (var (account, text) in players) _unsaved[account] = text;
            Monitor.Pulse(_gate);
        }
    }

    public void Delete(ulong account)
    {
        lock (_gate)
        {
            _unsaved.Remove(account);
            _asked.Enqueue((account, null));
            Monitor.Pulse(_gate);
        }
    }

    /// <summary>Hand over the players that were looked up since the last call. <c>Found</c> is false if the store could not say.</summary>
    public void Answers(Action<NetConnection, string?, bool> to)
    {
        (NetConnection For, string? Text, bool Found)[] ready;
        lock (_gate)
        {
            if (_answers.Count == 0) return;
            ready = _answers.ToArray();
            _answers.Clear();
        }
        foreach (var (c, text, found) in ready) to(c, text, found);
    }

    /// <summary>Write what is left. Gives up after half a minute of failing, and says whose progress was lost.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _stopping = true;
            Monitor.Pulse(_gate);
        }
        _thread.Join();
    }

    private void Work()
    {
        var giveUp = long.MaxValue;
        while (true)
        {
            Dictionary<ulong, string>? save = null;
            (ulong Account, NetConnection? For)? ask = null;
            string? waiting = null;
            lock (_gate)
            {
                while (!_stopping && _asked.Count == 0 && _unsaved.Count == 0) Monitor.Wait(_gate);
                if (_stopping && giveUp == long.MaxValue) giveUp = Environment.TickCount64 + 30_000;
                // Writing first: whoever comes back is then read as they left. While writing fails, look-ups still get their turn.
                if (_unsaved.Count > 0 && (_failures == 0 || _asked.Count == 0))
                {
                    save = _unsaved;
                    _unsaved = new Dictionary<ulong, string>();
                    _writing = save.Count;
                }
                else if (_asked.TryDequeue(out var next))
                {
                    ask = next;
                    waiting = _unsaved.GetValueOrDefault(next.Account);
                }
                else return; // stopping, and nothing left to do
            }
            if (ask is { } a) Look(a.Account, a.For, waiting);
            if (save is null || Write(save)) continue;
            if (Environment.TickCount64 > giveUp)
            {
                Log.Error($"Gave up saving {save.Count} player(s): {string.Join(", ", save.Keys)}");
                return;
            }
            Thread.Sleep(1000);
        }
    }

    private void Look(ulong account, NetConnection? connection, string? waiting)
    {
        string? text = null;
        var found = true;
        try
        {
            if (connection is null) _store.Delete(account);
            else text = waiting ?? _store.Load(account);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not {(connection is null ? "delete" : "load")} what was saved for account {account}: {ex.Message}");
            found = false;
        }
        if (connection is null) return;
        lock (_gate) _answers.Add((connection, text, found));
    }

    private bool Write(Dictionary<ulong, string> save)
    {
        try
        {
            _store.Save(save);
            if (_failures > 0) Log.Info($"Saving works again; {save.Count} player(s) written");
            _failures = 0;
            lock (_gate) _writing = 0;
            return true;
        }
        catch (Exception ex)
        {
            if (_failures++ % 30 == 0) Log.Error($"Could not save {save.Count} player(s), trying again every second: {ex.Message}");
            // Back in line, except those with something newer waiting.
            lock (_gate)
            {
                _writing = 0;
                foreach (var (account, text) in save) _unsaved.TryAdd(account, text);
            }
            return false;
        }
    }
}

/// <summary>
/// The door of a server: a player who connected is looked up first, if there is a store to look in, and then let in. All on
/// the thread that ticks.
/// </summary>
internal sealed class Arrivals(NetServer net, Func<NetConnection, string?, bool> letIn)
{
    private readonly HashSet<NetConnection> _waiting = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<ulong> _forget = new();
    /// <summary>Deleted since the server started. A token that was given out just before still opens the door, and no number is used twice.</summary>
    private readonly HashSet<ulong> _forgotten = new();

    public PlayerKeeper? Keeper { get; private set; }

    public void RememberPlayers(IPlayerStore store)
    {
        if (Keeper is not null) throw new InvalidOperationException("The server remembers players already");
        Keeper = new PlayerKeeper(store);
    }

    public void Add(NetConnection c)
    {
        DoForget();
        if (_forgotten.Contains(c.AccountId))
        {
            TurnAway(c);
            return;
        }
        if (Keeper is null)
        {
            letIn(c, null);
            return;
        }
        _waiting.Add(c);
        Keeper.Ask(c);
    }

    public bool IsWaiting(NetConnection c) => _waiting.Contains(c);

    public void Refuse(NetConnection c) => net.Kick(c, NetRefusal.PlayerNotLoaded, "the server could not load your progress; try again in a moment");

    public void Poll()
    {
        DoForget();
        Keeper?.Answers((c, saved, found) =>
        {
            _waiting.Remove(c);
            if (c.IsConnected && !c.Forgotten && (!found || !letIn(c, saved))) Refuse(c);
        });
    }

    private void DoForget()
    {
        while (_forget.TryDequeue(out var account))
        {
            _forgotten.Add(account);
            foreach (var c in net.Connections)
                if (c.AccountId == account) TurnAway(c);
            Keeper?.Delete(account);
        }
    }

    private void TurnAway(NetConnection c)
    {
        c.Forgotten = true;
        net.Kick(c, NetRefusal.Kicked, "this account was deleted");
    }

    public void Forget(ulong account) => _forget.Enqueue(account);

    /// <summary>Write everything that is still to be written, and wait for that.</summary>
    public void Finish()
    {
        DoForget();
        Keeper?.Dispose();
        Keeper = null;
        _waiting.Clear();
    }
}

/// <summary>
/// What players have as files in a folder, one each, named by the account's number. Of a deleted one an empty file stays: another
/// program may delete an account while its player is on the server, which would otherwise write what they have once more.
/// </summary>
public sealed class PlayerFolder : IPlayerStore
{
    private const string Together = "together.json";
    private readonly string _folder;

    /// <summary>Where it is for a server with this accounts folder.</summary>
    public static string Of(string accounts) => Path.Combine(accounts, "saves");

    public PlayerFolder(string folder)
    {
        _folder = Path.GetFullPath(folder);
        ServerFiles.CreatePrivateFolder(_folder);
        using var alone = ServerFiles.Lock(_folder);
        FinishTogether();
    }

    public string? Load(ulong account)
    {
        try { return Encoding.UTF8.GetString(ServerFiles.ReadAll(PathOf(account))); }
        catch (FileNotFoundException) { return null; }
    }

    public void Save(IReadOnlyDictionary<ulong, string> players)
    {
        using var alone = ServerFiles.Lock(_folder); // a backup may be reading
        // Left by a save that failed half way. It is older than this one, so it must not be what a crash is mended with.
        FinishTogether();
        // Several files can't be replaced in one step. So first all of it goes in one file: after a crash the next start
        // finds that whole and finishes the work, or doesn't find it and nothing has changed.
        if (players.Count > 1)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                foreach (var (account, text) in players) json.WriteString(account.ToString(System.Globalization.CultureInfo.InvariantCulture), text);
                json.WriteEndObject();
            }
            ServerFiles.Replace(Path.Combine(_folder, Together), buffer.ToArray());
        }
        foreach (var (account, text) in players) Write(account, text);
        if (players.Count > 1) File.Delete(Path.Combine(_folder, Together));
    }

    public void Delete(ulong account)
    {
        using var alone = ServerFiles.Lock(_folder);
        ServerFiles.Replace(DeletedPathOf(account), []);
        File.Delete(PathOf(account));
    }

    private void Write(ulong account, string text)
    {
        if (!IsDeleted(account)) ServerFiles.Replace(PathOf(account), Encoding.UTF8.GetBytes(text));
    }

    public void Dispose() { }

    private void FinishTogether()
    {
        var path = Path.Combine(_folder, Together);
        if (!File.Exists(path)) return;
        using (var doc = JsonDocument.Parse(File.ReadAllBytes(path)))
            foreach (var p in doc.RootElement.EnumerateObject())
                Write(ulong.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture), p.Value.GetString()!);
        File.Delete(path);
    }

    private bool IsDeleted(ulong account) => File.Exists(DeletedPathOf(account));
    private string DeletedPathOf(ulong account) => Path.ChangeExtension(PathOf(account), ".deleted");
    private string PathOf(ulong account) => Path.Combine(_folder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{account}.json"));
}
