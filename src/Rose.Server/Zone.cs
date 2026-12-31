using System.Runtime.InteropServices;
using System.Text.Json;
using Rose.Data;
using Rose.Net;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Server;

/// <summary>One running copy of a game's rules and the players in it: what a <see cref="ZoneServer{TInput}"/> has one of and a <see cref="LobbyServer{TInput}"/> has one of per started room.</summary>
/// <param name="keeper">Remembers players between visits, if the server has a place for it and the rules have something to remember.</param>
internal sealed class Zone<TInput>(IZoneRules<TInput> rules, int maxBufferedInputs, PlayerKeeper? keeper = null) : IPlayerSaves where TInput : unmanaged, IRpcMessage<TInput>
{
    private sealed class Player(Entity entity, int maxBuffered)
    {
        public readonly Entity Entity = entity;
        public readonly InputQueue<TInput> Inputs = new(maxBuffered);
        /// <summary>What the game remembers of them, and that as it was last handed to the keeper.</summary>
        public DataAsset? Save;
        public string? Saved;
        public long SaveAt;
    }

    private readonly Dictionary<uint, Player> _players = new();

    public IZoneRules<TInput> Rules => rules;
    public World World => rules.World;
    /// <summary>Null if everybody is sent everything.</summary>
    public InterestGrid? Interest { get; } = rules is ILimitsSight { Sight: { } sight } limits ? new InterestGrid(sight, limits.TryGetPlace) : null;
    public int PlayerCount => _players.Count;

    public bool TryGetPlayer(NetConnection connection, out Entity player)
    {
        var found = _players.TryGetValue(connection.ClientId, out var p);
        player = found ? p!.Entity : default;
        return found;
    }

    public InputQueue<TInput>? InputsOf(NetConnection connection) =>
        _players.TryGetValue(connection.ClientId, out var p) ? p.Inputs : null;

    private IRemembersPlayers? Remembers => keeper is null ? null : rules as IRemembersPlayers;

    /// <summary>Get the rules ready. Before anyone joins.</summary>
    public void Init()
    {
        Remembers?.AttachSaves(this);
        rules.Init();
    }

    /// <summary>Read what was saved for a player. False, with the reason in the log, if this build can't make sense of it.</summary>
    public bool TryRead(NetConnection c, string? text, out DataAsset? save)
    {
        save = Remembers?.NewSave();
        if (save is null || text is null) return true;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var unknown = new List<string>();
            DataJson.Read(save, doc.RootElement, (_, name) => throw new DataException($"'{name}' is an asset, which a save can't hold: keep its name instead"), anyNumber: true, unknown: unknown);
            if (unknown.Count > 0) Log.Warn($"What was saved for account {c.AccountId} has {string.Join(", ", unknown)}, which this build doesn't know and won't keep");
            return true;
        }
        catch (Exception ex) when (ex is DataException or JsonException)
        {
            Log.Error($"What was saved for account {c.AccountId} can't be read: {ex.Message}");
            return false;
        }
    }

    public void Join(NetConnection c, DataAsset? save = null)
    {
        var entity = rules.SpawnPlayer(c);
        if (!World.IsAlive(entity)) throw new InvalidOperationException("SpawnPlayer returned a dead entity");
        if (!World.GetNetId(entity).IsValid) World.AssignNetId(entity);
        if (!World.Has<NetOwner>(entity)) World.Set(entity, new NetOwner(c.ClientId));
        _players[c.ClientId] = new Player(entity, maxBufferedInputs) { Save = save, SaveAt = Environment.TickCount64 + PlayerKeeper.SaveEveryMs };
        c.Tag = entity;
        if (save is not null) Remembers!.Load(c, entity, save);
    }

    /// <summary>What was saved for them, if anything is.</summary>
    public string? Leave(NetConnection c)
    {
        if (!_players.Remove(c.ClientId, out var p)) return null;
        Keep(c, p);
        rules.DespawnPlayer(c, p.Entity);
        c.Tag = null;
        return p.Saved;
    }

    /// <summary>False if this client has no player here.</summary>
    public bool Receive(NetConnection c, ref BitReader input)
    {
        if (!_players.TryGetValue(c.ClientId, out var p)) return false;
        p.Inputs.Receive(ref input);
        return true;
    }

    public NetServer.View ViewOf(NetConnection c) => new(c, World, Interest, _players.GetValueOrDefault(c.ClientId) is { } p ? Interest is null ? p.Entity : ((ILimitsSight)rules).EyesOf(p.Entity) : default);

    /// <summary>Apply at most one input per player, then run the rules.</summary>
    public void Tick(IReadOnlyList<NetConnection> connections, in Time time)
    {
        foreach (var c in connections)
        {
            if (!_players.TryGetValue(c.ClientId, out var p)) continue;
            if (p.Inputs.TryDequeue(out var input) && World.IsAlive(p.Entity))
                rules.ApplyInput(c, p.Entity, input, time);
            c.LastProcessedInput = p.Inputs.LastProcessed;
        }
        rules.Tick(time);
        if (Remembers is null) return;
        var now = Environment.TickCount64;
        foreach (var c in connections)
            if (_players.TryGetValue(c.ClientId, out var p) && now >= p.SaveAt) Keep(c, p);
    }

    /// <summary>Everyone, as one. Whoever can't be saved keeps what was saved of them before, and holds up nobody else.</summary>
    public void SaveAll(IReadOnlyList<NetConnection> connections)
    {
        var changed = new List<(ulong, string)>(connections.Count);
        foreach (var c in connections)
            if (_players.TryGetValue(c.ClientId, out var p) && TryWrite(c, p) is { } text) changed.Add((c.AccountId, text));
        keeper?.Keep(CollectionsMarshal.AsSpan(changed));
    }

    /// <summary>All of these or, if one of them can't be saved, none: something may be going from one to another.</summary>
    public void SaveNow(params ReadOnlySpan<NetConnection> players)
    {
        var changed = new List<(ulong, string)>(players.Length);
        foreach (var c in players)
            if (_players.TryGetValue(c.ClientId, out var p) && Write(c, p) is { } text) changed.Add((c.AccountId, text));
        keeper?.Keep(CollectionsMarshal.AsSpan(changed));
    }

    private void Keep(NetConnection c, Player p)
    {
        if (TryWrite(c, p) is { } text) keeper!.Keep([(c.AccountId, text)]);
    }

    /// <summary>For when nobody asked for it: a mistake in the game's saving is in the log, and the game goes on.</summary>
    private string? TryWrite(NetConnection c, Player p)
    {
        try { return Write(c, p); }
        catch (Exception ex)
        {
            Log.Error($"What account {c.AccountId} has could not be saved, so what was saved before stays: {ex}");
            return null;
        }
    }

    /// <summary>Null if there is nothing to save, or nothing new.</summary>
    private string? Write(NetConnection c, Player p)
    {
        p.SaveAt = Environment.TickCount64 + PlayerKeeper.SaveEveryMs;
        if (p.Save is not { } save || c.Forgotten) return null;
        // A player who is dead or away has no entity to look at: what the game last put in the save stands.
        if (World.IsAlive(p.Entity)) Remembers!.Save(c, p.Entity, save);
        var text = DataJson.Write(save, anyNumber: true);
        if (text == p.Saved) return null;
        return p.Saved = text;
    }
}
