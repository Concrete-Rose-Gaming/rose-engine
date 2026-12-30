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
    /// <summary>Reliable messages (RPCs) a client may send per second; bursts of twice that are fine, the rest are dropped.</summary>
    public int MessagesPerSecond { get; init; } = 120;
    /// <summary>How long a client has, after its UDP connection opens, to prove it holds the session keys.</summary>
    public int HelloTimeoutMs { get; init; } = 5_000;
    /// <summary>
    /// Raw bytes a client may send per second, averaged over a second. Inputs and RPCs need a few KB;
    /// a client that streams more (say, a huge fragmented message LiteNetLib will only throw away) is kicked.
    /// </summary>
    public int MaxBytesPerSecond { get; init; } = 64 * 1024;
    /// <summary>
    /// An account plays from one place at a time: when it joins again, the older session ends first. For servers whose tokens
    /// name real accounts. Without it only a second use of the same token does that.
    /// </summary>
    public bool OneSessionPerAccount { get; init; }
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
    /// <summary>What the account is called, if the server has accounts.</summary>
    public string? Name { get; internal set; }
    /// <summary>Newest input sequence processed for this client; sent back in every snapshot.</summary>
    public uint LastProcessedInput { get; set; }
    /// <summary>Free for the game (the player entity, the input queue).</summary>
    public object? Tag { get; set; }
    /// <summary>The account was deleted while it was here: nothing more is saved for it.</summary>
    internal bool Forgotten { get; set; }
    /// <summary>Joined: the client proved it holds the session keys. Until then it gets nothing and can do nothing.</summary>
    public bool IsConnected { get; internal set; }
    public int RoundTripMs => Link.Peer.RoundTripTime;
    public long BytesSent => Link.BytesSent;
    public long BytesReceived => Link.BytesReceived;
    /// <summary>Messages dropped for going over the rate limit.</summary>
    public long Throttled { get; internal set; }
    /// <summary>Snapshots skipped because they would not fit in <see cref="SnapshotFragments.MaxFragments"/> packets.</summary>
    public long OversizeSnapshots { get; internal set; }

    internal SecureLink Link { get; }
    internal readonly BitWriter Snapshot = new(4096);
    internal double Tokens;
    internal long LastRefill;
    internal Guid TokenId;
    internal Guid Salt;
    internal long TokenExpires;
    internal long AcceptedAt;
    internal long BandwidthWindowStart;
    internal long BandwidthWindowBytes;
    /// <summary>Unreliable packets (acks, inputs) get their own, larger budget, checked before decrypting.</summary>
    internal double UnreliableTokens;
    internal long ReliableThrottled;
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
public sealed class NetServer : IZoneNet, IDisposable
{
    private readonly ReplicationSchema _schema;
    private readonly RpcSchema _rpcSchema;
    private readonly NetServerOptions _options;
    private readonly ConnectTokenAuthority _tokens;
    private readonly NetManager _manager;
    private readonly List<NetConnection> _connections = new();
    private readonly List<NetConnection> _joined = new();
    // Salts already used with each token, so a recorded connect request cannot be replayed into a session.
    private readonly Dictionary<Guid, (long Expires, HashSet<Guid> Salts)> _usedSalts = new();
    private long _refusalsLogged;
    private readonly BitWriter _message = new(2048);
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
            // Clients never need to send more than SecureLink.MaxMessageBytes: refuse to reassemble more.
            MaxFragmentsCount = 32,
        };
    }

    /// <summary>Handlers for client-to-server RPCs. Register before <see cref="Start"/>.</summary>
    public RpcHandlers Rpcs { get; } = new(RpcDirection.ToServer);
    /// <summary>
    /// For a server that runs several zones: the handlers of the zone a client is in, or null if it is in none.
    /// Asked for every RPC <see cref="Rpcs"/> does not handle; with no zone the message is ignored, because one
    /// sent just before leaving is normal.
    /// </summary>
    public Func<NetConnection, RpcHandlers?>? ZoneRpcs { get; set; }
    /// <summary>Called with each input packet; the game feeds it to that client's <see cref="InputQueue{T}"/>.</summary>
    public InputHandler? InputReceived { get; set; }
    /// <summary>What an account is called. The program that has the accounts sets it.</summary>
    public Func<ulong, string?>? NameOf { get; set; }

    public event Action<NetConnection>? Connected;
    public event Action<NetConnection, string>? Disconnected;

    /// <summary>Clients that have joined (proved their keys). Connections still in the handshake are not listed.</summary>
    public IReadOnlyList<NetConnection> Connections => _joined;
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
        var now = _clock.ElapsedMilliseconds;
        foreach (var c in _connections)
        {
            if (c.Closing) continue;
            if (!c.IsConnected && now - c.AcceptedAt > _options.HelloTimeoutMs)
            {
                Kick(c, NetRefusal.ProtocolViolation, "did not complete the handshake");
                continue;
            }
            if (now - c.BandwidthWindowStart >= 1000)
            {
                var received = c.Link.Peer.Statistics.BytesReceived;
                var seconds = (now - c.BandwidthWindowStart) / 1000.0;
                if (received - c.BandwidthWindowBytes > _options.MaxBytesPerSecond * seconds)
                    Kick(c, NetRefusal.ProtocolViolation, "sending too much");
                c.BandwidthWindowStart = now;
                c.BandwidthWindowBytes = received;
            }
        }
    }

    /// <summary>What one client is to be sent of a tick.</summary>
    /// <param name="Interest">Only what is near <paramref name="Player"/>. Null for everything.</param>
    public readonly record struct View(NetConnection To, World World, InterestGrid? Interest = null, Entity Player = default);

    /// <summary>
    /// Encode and send this tick's snapshots, one to each client. Encoding is spread over the machine's cores, so nothing may
    /// change the worlds meanwhile. Ticks must increase, even if a client is shown a different world from last time.
    /// </summary>
    public void SendSnapshots(IReadOnlyList<View> views, uint tick)
    {
        ArgumentNullException.ThrowIfNull(views);
        _tick = tick;
        // Below this, waking other threads takes longer than the work.
        if (views.Count < 8) foreach (var v in views) Encode(v);
        else Parallel.For(0, views.Count, i => Encode(views[i]));
        foreach (var v in views) SendSnapshot(v.To, tick);

        void Encode(in View v)
        {
            if (!v.To.Closing) v.To.Replicator.WriteSnapshot(v.World, tick, v.To.Snapshot, v.Interest, v.Player);
        }
    }

    private void SendSnapshot(NetConnection c, uint tick)
    {
        if (c.Closing) return;
        var payload = c.Snapshot.AsSpan();
        var chunk = SnapshotFragments.ChunkSize(c.Link.Peer.GetMaxSinglePacketSize(DeliveryMethod.Unreliable));
        var count = SnapshotFragments.CountFor(payload.Length, chunk);
        if (count > SnapshotFragments.MaxFragments)
        {
            if (c.OversizeSnapshots++ == 0)
                Log.Warn($"Snapshot for {c} is {payload.Length} bytes, over {SnapshotFragments.MaxFragments} packets; not sent (rules that implement ILimitsSight send each player only what is near)");
            return;
        }
        for (var i = 0; i < count; i++)
        {
            var start = i * chunk;
            SnapshotFragments.Write(_message, tick, c.LastProcessedInput, i, count, payload.Slice(start, Math.Min(chunk, payload.Length - start)));
            c.Link.Send(Lane.Unreliable, _message);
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
        foreach (var c in _joined)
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
        _joined.Clear();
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
        var salt = new Guid(r.Salt);
        if (_usedSalts.TryGetValue(token.TokenId, out var used) && used.Salts.Contains(salt))
        {
            Refuse(request, NetRefusal.InvalidToken, "replayed connect request");
            return;
        }
        if (_connections.Count >= _options.MaxClients) { Refuse(request, NetRefusal.ServerFull, "server is full"); return; }

        // Accepting opens the UDP connection only. The client joins when its first encrypted message
        // (Hello) proves it holds the session keys; a replayed request cannot produce one.
        var peer = request.Accept();
        if (peer is null) return;
        var clientId = _nextClientId++;
        var link = new SecureLink(peer, PacketCipher.ForSession(token.ClientToServerKey, token.ServerToClientKey, r.Salt, isServer: true), _options.Conditioner);
        var connection = new NetConnection(clientId, token.AccountId, request.RemoteEndPoint, link, new ServerReplicator(_schema, clientId))
        {
            TokenId = token.TokenId,
            Name = NameOf?.Invoke(token.AccountId),
            Salt = salt,
            TokenExpires = token.ExpiresUnixSeconds,
            AcceptedAt = _clock.ElapsedMilliseconds,
            BandwidthWindowStart = _clock.ElapsedMilliseconds,
            Tokens = _options.MessagesPerSecond * 2,
            UnreliableTokens = UnreliableBurst,
            LastRefill = _clock.ElapsedMilliseconds,
        };
        peer.Tag = connection;
        _connections.Add(connection);
    }

    private void Refuse(ConnectionRequest request, NetRefusal reason, string message)
    {
        Refused++;
        // Junk requests cost nothing to send: don't let them flood the log.
        if (++_refusalsLogged <= 50 || _refusalsLogged % 1000 == 0) Log.Info($"Refused {request.RemoteEndPoint}: {message} ({Refused} refused so far)");
        request.Reject(NetProtocol.WriteRefusal(reason, message));
    }

    private static NetConnection? ConnectionOf(LiteNetPeer peer) =>
        peer.Tag is NetConnection c && ReferenceEquals(c.Link.Peer, peer) ? c : null;

    private void OnPeerConnected(NetPeer peer)
    {
        if (ConnectionOf(peer) is null) peer.Disconnect();
    }

    /// <summary>The client proved it holds the keys: it joins, and any older session on the same token ends.</summary>
    private void Join(NetConnection c)
    {
        if (!_usedSalts.TryGetValue(c.TokenId, out var used)) _usedSalts[c.TokenId] = used = (c.TokenExpires, new HashSet<Guid>());
        if (!used.Salts.Add(c.Salt)) { Kick(c, NetRefusal.InvalidToken, "replayed connect request"); return; }
        foreach (var other in _connections.ToArray())
        {
            if (ReferenceEquals(other, c)) continue;
            if (other.TokenId == c.TokenId) Kick(other, NetRefusal.TokenInUse, "this connect token was used again from somewhere else");
            else if (_options.OneSessionPerAccount && other.AccountId == c.AccountId) Kick(other, NetRefusal.AccountInUse, "this account joined from somewhere else");
            else continue;
            // Gone before the new one joins, so the game has saved the player before it loads them again.
            if (other.IsConnected) Remove(other, "replaced");
        }
        c.IsConnected = true;
        _joined.Add(c);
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
        if (ConnectionOf(peer) is { } c) Remove(c, info.Reason.ToString());
    }

    private void Remove(NetConnection c, string reason)
    {
        c.Link.Peer.Tag = null;
        _connections.Remove(c);
        _joined.Remove(c);
        var wasConnected = c.IsConnected;
        c.IsConnected = false;
        c.Link.Dispose();
        if (wasConnected) Log.Info($"Disconnected {c}: {reason}");
        if (wasConnected) Disconnected?.Invoke(c, reason);
    }

    private void OnReceive(NetPeer peer, NetPacketReader packet, DeliveryMethod method)
    {
        if (ConnectionOf(peer) is not { } c || c.Closing) return;
        // Unreliable packets are budgeted before decrypting (cheap to drop, cheap to resend next tick).
        // Reliable ones never are: LiteNetLib has already acked them, and the reliable lane needs every one in order.
        if (method == DeliveryMethod.Unreliable && !TakeUnreliable(c)) return;
        // Forged, replayed or oversized: drop quietly. Never kick for these: anyone can spoof a client's address.
        if (!c.Link.TryOpen(method, packet.GetRemainingBytesSpan(), _receive, out var length)) return;
        try
        {
            var reader = new BitReader(_receive.AsSpan(0, length));
            var kind = (MessageKind)reader.ReadByte();
            if (!c.IsConnected)
            {
                if (kind != MessageKind.Hello || method != DeliveryMethod.ReliableOrdered) throw new InvalidDataException("expected the handshake first");
                Join(c);
                return;
            }
            if (method == DeliveryMethod.ReliableOrdered && !TakeReliable(c)) return;
            switch (kind)
            {
                case MessageKind.Ack:
                    c.Replicator.Acknowledge(reader.ReadVarUInt32());
                    break;
                case MessageKind.Rpc:
                    var id = RpcHandlers.ReadId(ref reader);
                    var handlers = Rpcs.Handles(id) || ZoneRpcs is null ? Rpcs : ZoneRpcs(c);
                    if (handlers is not null && !handlers.Dispatch(new RpcSender(c.ClientId), id, ref reader))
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

    private double UnreliableBurst => Math.Max(240, _options.TickRate * 12);

    private void Refill(NetConnection c)
    {
        var now = _clock.ElapsedMilliseconds;
        var seconds = (now - c.LastRefill) / 1000.0;
        c.LastRefill = now;
        c.Tokens = Math.Min(_options.MessagesPerSecond * 2, c.Tokens + seconds * _options.MessagesPerSecond);
        // Acks and inputs arrive about once per tick each; allow plenty of headroom for bursts.
        c.UnreliableTokens = Math.Min(UnreliableBurst, c.UnreliableTokens + seconds * UnreliableBurst / 2);
    }

    private bool TakeUnreliable(NetConnection c)
    {
        Refill(c);
        if (c.UnreliableTokens >= 1)
        {
            c.UnreliableTokens -= 1;
            return true;
        }
        c.Throttled++;
        return false;
    }

    /// <summary>
    /// Budget for authenticated reliable messages. Over budget they are dropped (already decrypted, so the
    /// lane stays in step); a client that keeps it up for long is spamming on purpose and is dropped.
    /// </summary>
    private bool TakeReliable(NetConnection c)
    {
        Refill(c);
        if (c.Tokens >= 1)
        {
            c.Tokens -= 1;
            return true;
        }
        c.Throttled++;
        if (++c.ReliableThrottled % 100 == 1) Log.Warn($"{c} is over its message rate ({c.ReliableThrottled} dropped)");
        if (c.ReliableThrottled > _options.MessagesPerSecond * 10) Kick(c, NetRefusal.ProtocolViolation, "message flood");
        return false;
    }

    private void PruneTokens()
    {
        if (_usedSalts.Count == 0) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<Guid>? expired = null;
        foreach (var (id, t) in _usedSalts)
            if (t.Expires <= now) (expired ??= new()).Add(id);
        if (expired is not null) foreach (var id in expired) _usedSalts.Remove(id);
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
