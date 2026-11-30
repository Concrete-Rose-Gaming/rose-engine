using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Net;

public sealed record NetServerOptions
{
    /// <summary>UDP port. 0 picks a free one (see <see cref="NetServer.Port"/>).</summary>
    public int Port { get; init; } = 7777;
    /// <summary>Address to listen on. "0.0.0.0" for every IPv4 interface, "127.0.0.1" for this machine only.</summary>
    public string BindAddress { get; init; } = "0.0.0.0";
    public int MaxClients { get; init; } = 100;
    /// <summary>Identifies the game and build family; tokens and clients for another id are refused.</summary>
    public ulong ProtocolId { get; init; }
    /// <summary>The 32-byte secret shared with whoever issues connect tokens.</summary>
    public byte[] TokenKey { get; init; } = [];
    public double TickRate { get; init; } = 20;
    public int DisconnectTimeoutMs { get; init; } = 10_000;
    /// <summary>Messages a client may send per second before the rest are dropped (bursts of twice that are fine).</summary>
    public int MessagesPerSecond { get; init; } = 120;
    /// <summary>Make outgoing unreliable traffic lossy and late, for testing.</summary>
    public LinkConditioner? Conditioner { get; init; }
}

/// <summary>One connected client, as the server sees it.</summary>
public sealed class NetConnection
{
    internal NetConnection(uint clientId, ulong accountId, IPEndPoint endPoint, SecureLink link, ServerReplicator replicator)
    {
        ClientId = clientId;
        AccountId = accountId;
        EndPoint = endPoint;
        Link = link;
        Replicator = replicator;
    }

    /// <summary>This session's id: what <see cref="NetOwner"/> and <see cref="RpcSender"/> carry.</summary>
    public uint ClientId { get; }
    /// <summary>The account named in the connect token.</summary>
    public ulong AccountId { get; }
    public IPEndPoint EndPoint { get; }
    public ServerReplicator Replicator { get; }
    /// <summary>Newest input sequence processed for this client; sent back in every snapshot.</summary>
    public uint LastProcessedInput { get; set; }
    /// <summary>Free for the game (the player entity, the input queue).</summary>
    public object? Tag { get; set; }
    public bool IsConnected { get; internal set; }
    public int RoundTripMs => Link.Peer.RoundTripTime;
    public long BytesSent => Link.BytesSent;
    public long BytesReceived => Link.BytesReceived;
    /// <summary>Messages dropped for going over the rate limit.</summary>
    public long Throttled { get; internal set; }
    /// <summary>Snapshots skipped because they would not fit in <see cref="SnapshotFragments.MaxFragments"/> packets.</summary>
    public long OversizeSnapshots { get; internal set; }

    internal SecureLink Link { get; }
    internal double Tokens;
    internal long LastRefill;
    internal Guid TokenId;
    /// <summary>Kicked: waiting for LiteNetLib's disconnect event; ignore anything else it sent.</summary>
    internal bool Closing;

    public override string ToString() => $"client {ClientId} ({EndPoint})";
}

public delegate void InputHandler(NetConnection connection, ref BitReader reader);

/// <summary>
/// The server end of the transport: accepts clients that present a valid connect token and a
/// matching build, encrypts everything after that, sends each client its own delta snapshots (cut
/// into packets as needed), takes acks, RPCs and inputs, and drops clients that misbehave.
/// Single-threaded from the caller's side: LiteNetLib's socket threads only queue events, and every
/// event and callback here runs inside <see cref="Poll"/>.
/// </summary>
public sealed class NetServer : IDisposable
{
    private readonly ReplicationSchema _schema;
    private readonly RpcSchema _rpcSchema;
    private readonly NetServerOptions _options;
    private readonly ConnectTokenAuthority _tokens;
    private readonly NetManager _manager;
    private readonly Dictionary<int, NetConnection> _byPeer = new();
    private readonly List<NetConnection> _connections = new();
    private readonly Dictionary<Guid, (IPEndPoint EndPoint, long Expires)> _usedTokens = new();
    private readonly BitWriter _message = new(2048);
    private readonly BitWriter _snapshot = new(8192);
    private readonly byte[] _receive = new byte[SecureLink.MaxMessageBytes + PacketCipher.Overhead];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private uint _nextClientId = 1;
    private uint _tick;

    public NetServer(ReplicationSchema schema, RpcSchema rpcSchema, NetServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(rpcSchema);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxClients is < 1 or > 4000) throw new ArgumentOutOfRangeException(nameof(options), "MaxClients must be 1 to 4000");
        if (!(options.TickRate > 0)) throw new ArgumentOutOfRangeException(nameof(options), "TickRate must be positive");
        _schema = schema;
        _rpcSchema = rpcSchema;
        _options = options;
        _tokens = new ConnectTokenAuthority(options.TokenKey, options.ProtocolId);
        _manager = new NetManager(new Listener(this))
        {
            AutoRecycle = true,
            DisconnectTimeout = options.DisconnectTimeoutMs,
            EnableStatistics = true,
            UnconnectedMessagesEnabled = false,
            IPv6Enabled = false,
        };
    }

    /// <summary>Handlers for client-to-server RPCs. Register before <see cref="Start"/>.</summary>
    public RpcHandlers Rpcs { get; } = new(RpcDirection.ToServer);
    /// <summary>Called with each input packet; the game feeds it to that client's <see cref="InputQueue{T}"/>.</summary>
    public InputHandler? InputReceived { get; set; }
    public event Action<NetConnection>? Connected;
    public event Action<NetConnection, string>? Disconnected;

    public IReadOnlyList<NetConnection> Connections => _connections;
    public int Port => _manager.LocalPort;
    public bool IsRunning => _manager.IsRunning;
    public long BytesSent => _manager.Statistics.BytesSent;
    public long BytesReceived => _manager.Statistics.BytesReceived;
    /// <summary>Connect requests refused, by any reason.</summary>
    public long Refused { get; private set; }

    public void Start()
    {
        if (_manager.IsRunning) return;
        if (!IPAddress.TryParse(_options.BindAddress, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException($"BindAddress '{_options.BindAddress}' is not an IPv4 address");
        if (!_manager.Start(address, IPAddress.IPv6Any, _options.Port))
            throw new InvalidOperationException($"Could not listen on {_options.BindAddress}:{_options.Port} (is the port in use?)");
        Log.Info($"Server listening on {_options.BindAddress}:{Port} (UDP), schema {_schema.Fingerprint:x8}, rpc {_rpcSchema.Fingerprint:x8}");
    }

    /// <summary>Process everything that arrived: connects, disconnects, acks, RPCs, inputs.</summary>
    public void Poll()
    {
        _manager.PollEvents();
        _options.Conditioner?.Flush();
        PruneTokens();
    }

    /// <summary>Encode and send this tick's snapshot to every connected client.</summary>
    public void SendSnapshots(World world, uint tick)
    {
        ArgumentNullException.ThrowIfNull(world);
        _tick = tick;
        foreach (var c in _connections)
        {
            if (!c.IsConnected || c.Closing) continue;
            c.Replicator.WriteSnapshot(world, tick, _snapshot);
            var payload = _snapshot.AsSpan();
            var chunk = SnapshotFragments.ChunkSize(c.Link.Peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable));
            var count = SnapshotFragments.CountFor(payload.Length, chunk);
            if (count > SnapshotFragments.MaxFragments)
            {
                if (c.OversizeSnapshots++ == 0)
                    Log.Warn($"Snapshot for {c} is {payload.Length} bytes, over {SnapshotFragments.MaxFragments} packets; not sent (interest management lands in M5)");
                continue;
            }
            for (var i = 0; i < count; i++)
            {
                var start = i * chunk;
                SnapshotFragments.Write(_message, tick, c.LastProcessedInput, i, count, payload.Slice(start, Math.Min(chunk, payload.Length - start)));
                c.Link.Send(Lane.Unreliable, _message);
            }
        }
    }

    public void Send<T>(NetConnection connection, in T message) where T : unmanaged, IRpcMessage<T>
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (T.RpcDirection != RpcDirection.ToClient) throw new InvalidOperationException($"{T.RpcName} is not a [ClientRpc]");
        if (!connection.IsConnected || connection.Closing) return;
        NetProtocol.Begin(_message, MessageKind.Rpc);
        RpcHandlers.Write(_message, message);
        connection.Link.Send(SecureLink.LaneOf(T.RpcDelivery), _message);
    }

    public void Broadcast<T>(in T message, NetConnection? except = null) where T : unmanaged, IRpcMessage<T>
    {
        foreach (var c in _connections)
            if (!ReferenceEquals(c, except)) Send(c, message);
    }

    public void Kick(NetConnection connection, NetRefusal reason, string message)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.Closing) return;
        connection.Closing = true;
        Log.Warn($"Dropping {connection}: {reason} ({message})");
        _manager.DisconnectPeer(connection.Link.Peer, NetProtocol.WriteRefusal(reason, message));
    }

    public void Stop()
    {
        if (!_manager.IsRunning) return;
        _manager.DisconnectAll(NetProtocol.WriteRefusal(NetRefusal.ServerShutdown, "server shutting down"));
        _manager.PollEvents();
        _manager.Stop();
    }

    public void Dispose()
    {
        Stop();
        foreach (var c in _connections) c.Link.Dispose();
        _connections.Clear();
        _byPeer.Clear();
        _tokens.Dispose();
    }

    // ---- events (all on the Poll thread) ----

    private void OnConnectionRequest(ConnectionRequest request)
    {
        var data = request.Data.GetRemainingBytesSpan();
        if (!NetProtocol.TryReadConnectRequest(data, out var r)) { Refuse(request, NetRefusal.BadRequest, "not a Rose client"); return; }
        if (r.ProtocolId != _options.ProtocolId) { Refuse(request, NetRefusal.WrongProtocol, "wrong game or protocol"); return; }
        if (r.SchemaFingerprint != _schema.Fingerprint || r.RpcFingerprint != _rpcSchema.Fingerprint)
        {
            Refuse(request, NetRefusal.BuildMismatch, $"client build does not match the server (server schema {_schema.Fingerprint:x8}/{_rpcSchema.Fingerprint:x8})");
            return;
        }
        if (!_tokens.TryOpen(r.Sealed, r.Expires, DateTimeOffset.UtcNow, out var token, out var why))
        {
            Refuse(request, why == "token expired" ? NetRefusal.TokenExpired : NetRefusal.InvalidToken, why);
            return;
        }
        var endPoint = request.RemoteEndPoint;
        if (_usedTokens.TryGetValue(token.TokenId, out var used) && !used.EndPoint.Equals(endPoint))
        {
            Refuse(request, NetRefusal.TokenInUse, "this connect token was already used from another address");
            return;
        }
        foreach (var c in _connections)
        {
            if (c.TokenId != token.TokenId) continue;
            Refuse(request, NetRefusal.TokenInUse, "this connect token is already connected");
            return;
        }
        if (_connections.Count >= _options.MaxClients) { Refuse(request, NetRefusal.ServerFull, "server is full"); return; }

        var peer = request.Accept();
        if (peer is null) return;
        _usedTokens[token.TokenId] = (endPoint, token.ExpiresUnixSeconds);
        var clientId = _nextClientId++;
        var link = new SecureLink(peer, new PacketCipher(token.ClientToServerKey, token.ServerToClientKey, isServer: true), _options.Conditioner);
        var connection = new NetConnection(clientId, token.AccountId, endPoint, link, new ServerReplicator(_schema, clientId))
        {
            TokenId = token.TokenId,
            Tokens = _options.MessagesPerSecond * 2,
            LastRefill = _clock.ElapsedMilliseconds,
        };
        _byPeer[peer.Id] = connection;
        _connections.Add(connection);
    }

    private void Refuse(ConnectionRequest request, NetRefusal reason, string message)
    {
        Refused++;
        Log.Info($"Refused {request.RemoteEndPoint}: {message}");
        request.Reject(NetProtocol.WriteRefusal(reason, message));
    }

    private void OnPeerConnected(NetPeer peer)
    {
        if (!_byPeer.TryGetValue(peer.Id, out var c) || !ReferenceEquals(c.Link.Peer, peer)) { peer.Disconnect(); return; }
        c.IsConnected = true;
        NetProtocol.Begin(_message, MessageKind.Welcome);
        _message.WriteVarUInt(c.ClientId);
        _message.WriteDouble(_options.TickRate);
        _message.WriteVarUInt(_tick);
        c.Link.Send(Lane.Reliable, _message);
        Log.Info($"Connected {c}, account {c.AccountId}");
        Connected?.Invoke(c);
    }

    private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
    {
        if (!_byPeer.TryGetValue(peer.Id, out var c) || !ReferenceEquals(c.Link.Peer, peer)) return;
        _byPeer.Remove(peer.Id);
        _connections.Remove(c);
        var wasConnected = c.IsConnected;
        c.IsConnected = false;
        c.Link.Dispose();
        var reason = info.Reason.ToString();
        Log.Info($"Disconnected {c}: {reason}");
        if (wasConnected) Disconnected?.Invoke(c, reason);
    }

    private void OnReceive(NetPeer peer, NetPacketReader packet, DeliveryMethod method)
    {
        if (!_byPeer.TryGetValue(peer.Id, out var c) || !ReferenceEquals(c.Link.Peer, peer) || !c.IsConnected || c.Closing) return;
        if (!TakeToken(c)) return;
        if (!c.Link.TryOpen(method, packet.GetRemainingBytesSpan(), _receive, out var length))
        {
            // Forged or replayed: drop quietly. A flood of them means the client is broken or hostile.
            if (c.Link.Rejected > 200) Kick(c, NetRefusal.ProtocolViolation, "too many packets failed authentication");
            return;
        }
        try
        {
            var reader = new BitReader(_receive.AsSpan(0, length));
            switch ((MessageKind)reader.ReadByte())
            {
                case MessageKind.Ack:
                    c.Replicator.Acknowledge(reader.ReadVarUInt32());
                    break;
                case MessageKind.Rpc:
                    var id = RpcHandlers.ReadId(ref reader);
                    if (!Rpcs.Dispatch(new RpcSender(c.ClientId), id, ref reader))
                        throw new InvalidDataException($"RPC {id} is not handled by this server");
                    break;
                case MessageKind.Input:
                    if (InputReceived is null) throw new InvalidDataException("this server takes no input");
                    InputReceived(c, ref reader);
                    break;
                default:
                    throw new InvalidDataException("unexpected message kind");
            }
        }
        catch (InvalidDataException ex)
        {
            Kick(c, NetRefusal.ProtocolViolation, ex.Message);
        }
    }

    /// <summary>Token bucket per client, refilled with real time.</summary>
    private bool TakeToken(NetConnection c)
    {
        var now = _clock.ElapsedMilliseconds;
        var rate = _options.MessagesPerSecond;
        c.Tokens = Math.Min(rate * 2, c.Tokens + (now - c.LastRefill) * rate / 1000.0);
        c.LastRefill = now;
        if (c.Tokens >= 1)
        {
            c.Tokens -= 1;
            return true;
        }
        if (++c.Throttled % 1000 == 1) Log.Warn($"{c} is over its message rate ({c.Throttled} dropped)");
        return false;
    }

    private void PruneTokens()
    {
        if (_usedTokens.Count == 0) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<Guid>? expired = null;
        foreach (var (id, t) in _usedTokens)
            if (t.Expires <= now) (expired ??= new()).Add(id);
        if (expired is not null) foreach (var id in expired) _usedTokens.Remove(id);
    }

    private sealed class Listener(NetServer server) : INetEventListener
    {
        public void OnConnectionRequest(ConnectionRequest request) => server.OnConnectionRequest(request);
        public void OnPeerConnected(NetPeer peer) => server.OnPeerConnected(peer);
        public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info) => server.OnPeerDisconnected(peer, info);
        public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod method) => server.OnReceive(peer, reader, method);
        public void OnNetworkError(IPEndPoint endPoint, SocketError error) => Log.Warn($"Network error from {endPoint}: {error}");
        public void OnNetworkReceiveUnconnected(IPEndPoint endPoint, NetPacketReader reader, UnconnectedMessageType type) { }
        public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
        public void OnMessageDelivered(NetPeer peer, object userData) { }
        public void OnNtpResponse(LiteNetLib.Utils.NtpPacket packet) { }
        public void OnPeerAddressChanged(NetPeer peer, IPEndPoint previousAddress) { }
    }
}
