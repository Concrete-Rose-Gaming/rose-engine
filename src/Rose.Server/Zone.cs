using Rose.Net;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Server;

/// <summary>One running copy of a game's rules and the players in it: what a <see cref="ZoneServer{TInput}"/> has one of and a <see cref="LobbyServer{TInput}"/> has one of per started room.</summary>
internal sealed class Zone<TInput>(IZoneRules<TInput> rules, int maxBufferedInputs) where TInput : unmanaged, IRpcMessage<TInput>
{
    private sealed class Player(Entity entity, int maxBuffered)
    {
        public readonly Entity Entity = entity;
        public readonly InputQueue<TInput> Inputs = new(maxBuffered);
    }

    private readonly Dictionary<uint, Player> _players = new();

    public IZoneRules<TInput> Rules => rules;
    public World World => rules.World;
    public int PlayerCount => _players.Count;

    public bool TryGetPlayer(NetConnection connection, out Entity player)
    {
        var found = _players.TryGetValue(connection.ClientId, out var p);
        player = found ? p!.Entity : default;
        return found;
    }

    public InputQueue<TInput>? InputsOf(NetConnection connection) =>
        _players.TryGetValue(connection.ClientId, out var p) ? p.Inputs : null;

    public void Join(NetConnection c)
    {
        var entity = rules.SpawnPlayer(c);
        if (!World.IsAlive(entity)) throw new InvalidOperationException("SpawnPlayer returned a dead entity");
        if (!World.GetNetId(entity).IsValid) World.AssignNetId(entity);
        if (!World.Has<NetOwner>(entity)) World.Set(entity, new NetOwner(c.ClientId));
        _players[c.ClientId] = new Player(entity, maxBufferedInputs);
        c.Tag = entity;
    }

    public void Leave(NetConnection c)
    {
        if (!_players.Remove(c.ClientId, out var p)) return;
        rules.DespawnPlayer(c, p.Entity);
        c.Tag = null;
    }

    /// <summary>False if this client has no player here.</summary>
    public bool Receive(NetConnection c, ref BitReader input)
    {
        if (!_players.TryGetValue(c.ClientId, out var p)) return false;
        p.Inputs.Receive(ref input);
        return true;
    }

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
    }
}
