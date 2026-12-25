using Rose.Sim;

namespace Rose.Net;

/// <summary>
/// The network as one zone's rules see it: that zone's players and nobody else's. On a server with a
/// single zone it is the <see cref="NetServer"/> itself; with rooms, each room has its own.
/// </summary>
public interface IZoneNet
{
    /// <summary>Handlers for RPCs from this zone's players.</summary>
    RpcHandlers Rpcs { get; }
    IReadOnlyList<NetConnection> Connections { get; }
    void Send<T>(NetConnection connection, in T message) where T : unmanaged, IRpcMessage<T>;
    void Broadcast<T>(in T message, NetConnection? except = null) where T : unmanaged, IRpcMessage<T>;
    void Kick(NetConnection connection, NetRefusal reason, string message);
}
