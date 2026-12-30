using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Rose.Serialization;
using Rose.Sim;

namespace Rose.Net;

public enum NetClientState { Disconnected, Connecting, Connected }

public sealed record NetClientOptions
{
    public ulong ProtocolId { get; init; }
    public int DisconnectTimeoutMs { get; init; } = 10_000;
    /// <summary>Make outgoing unreliable traffic lossy and late, for testing.</summary>
    public LinkConditioner? Conditioner { get; init; }
}

/// <summary>
/// The client end of the transport. Connects with a <see cref="ConnectToken"/>, reassembles and
/// applies snapshots into its world (acknowledging each), and sends RPCs and input. Like the server,
/// every event and callback runs inside <see cref="Poll"/> on the caller's thread.
/// </summary>
public sealed class NetClient : IDisposable
{
    private readonly ReplicationSchema _schema;
    private readonly RpcSchema _rpcSchema;
    private readonly NetClientOptions _options;
    private readonly NetManager _manager;
    private readonly BitWriter _message = new(1024);
    private readonly byte[] _receive = new byte[SecureLink.MaxMessageBytes + PacketCipher.Overhead];
    private SnapshotAssembler _assembler = new();
    /// <summary>RPCs the log has been told about: once each is enough.</summary>
    private readonly HashSet<ushort> _unhandled = new();
    private SecureLink? _link;
    private NetPeer? _peer;

    public NetClient(ReplicationSchema schema, RpcSchema rpcSchema, World world, NetClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(rpcSchema);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(options);
        _schema = schema;
        _rpcSchema = rpcSchema;
        _options = options;
        Conditioner = options.Conditioner ?? new LinkConditioner();
        Replicator = new ClientReplicator(schema, world, traffic: Traffic);
        _manager = new NetManager(new Listener(this))
        {
            AutoRecycle = true,
            DisconnectTimeout = options.DisconnectTimeoutMs,
            EnableStatistics = true,
            IPv6Enabled = false,
            // Nothing the server sends is bigger than SecureLink.MaxMessageBytes: refuse to buffer more.
            MaxFragmentsCount = 64,
        };
    }

    /// <summary>Replaced on every new connection (the server's ticks start over).</summary>
    public ClientReplicator Replicator { get; private set; }
    public World World => Replicator.World;
    /// <summary>Handlers for server-to-client RPCs.</summary>
    public RpcHandlers Rpcs { get; } = new(RpcDirection.ToClient);
    /// <summary>What the traffic is made of, once it is turned on.</summary>
    public NetTraffic Traffic { get; } = new();
    /// <summary>Makes what this client sends arrive late or not at all, for trying a game on a bad connection.</summary>
    public LinkConditioner Conditioner { get; }
    public NetClientState State { get; private set; }
    /// <summary>This session's id, from the server's welcome. 0 until connected.</summary>
    public uint ClientId { get; private set; }
    public double ServerTickRate { get; private set; }
    /// <summary>Why the last connection ended or was refused.</summary>
    public NetRefusal Refusal { get; private set; }
    public string DisconnectReason { get; private set; } = "";
    public int RoundTripMs => _peer?.RoundTripTime ?? 0;
    public long BytesSent => _manager.Statistics.BytesSent;
    public long BytesReceived => _manager.Statistics.BytesReceived;
    public long SnapshotsApplied { get; private set; }
    public long SnapshotsLost => _assembler.Abandoned;
    public long FragmentsDiscarded => _assembler.Discarded;
    public long PacketsRejected => _link?.Rejected ?? 0;

    public event Action? Welcomed;
    /// <summary>A snapshot was applied: its tick and the newest input of ours the server had processed.</summary>
    public event Action<uint, uint>? SnapshotApplied;
    public event Action<string>? Disconnected;

    public void Connect(string host, int port, ConnectToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (State != NetClientState.Disconnected) throw new InvalidOperationException("Already connected or connecting");
        if (token.ProtocolId != _options.ProtocolId) throw new ArgumentException("The token is for a different game or protocol", nameof(token));
        var address = Resolve(host);
        if (!_manager.IsRunning && !_manager.Start()) throw new InvalidOperationException("Could not open a UDP socket");
        Refusal = NetRefusal.None;
        DisconnectReason = "";
        State = NetClientState.Connecting;
        Span<byte> salt = stackalloc byte[NetProtocol.SaltSize];
        System.Security.Cryptography.RandomNumberGenerator.Fill(salt);
        _peer = _manager.Connect(new IPEndPoint(address, port), NetProtocol.WriteConnectRequest(token, _schema.Fingerprint, _rpcSchema.Fingerprint, salt));
        if (_peer is null)
        {
            State = NetClientState.Disconnected;
            throw new InvalidOperationException($"Could not start connecting to {host}:{port}");
        }
        _link = new SecureLink(_peer, PacketCipher.ForSession(token.ClientToServerKey, token.ServerToClientKey, salt, isServer: false), Conditioner);
        Log.Info($"Connecting to {address}:{port}");
    }

    private static IPAddress Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        var addresses = Dns.GetHostAddresses(host);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? throw new ArgumentException($"{host} has no IPv4 address");
    }

    public void Poll()
    {
        _manager.PollEvents();
        Conditioner.Flush();
    }

    public void Send<T>(in T message) where T : unmanaged, IRpcMessage<T>
    {
        if (T.RpcDirection != RpcDirection.ToServer) throw new InvalidOperationException($"{T.RpcName} is not a [ServerRpc]");
        if (State != NetClientState.Connected || _link is null) return;
        NetProtocol.Begin(_message, MessageKind.Rpc);
        RpcHandlers.Write(_message, message);
        if (Traffic.IsOn) Traffic.Add(new NetTraffic.Kind(T.RpcName, true, true), _message.AsSpan().Length * 8L);
        _link.Send(SecureLink.LaneOf(T.RpcDelivery), _message);
    }

    /// <summary>Send every unconfirmed input. Call once per client tick after pushing that tick's input.</summary>
    public void SendInputs<T>(InputSender<T> inputs) where T : unmanaged, IRpcMessage<T>
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (State != NetClientState.Connected || _link is null) return;
        NetProtocol.Begin(_message, MessageKind.Input);
        inputs.Write(_message);
        if (Traffic.IsOn) Traffic.Add(NetTraffic.Inputs, _message.AsSpan().Length * 8L);
        _link.Send(Lane.Unreliable, _message);
    }

    public void Disconnect()
    {
        if (_peer is not null && State != NetClientState.Disconnected) _manager.DisconnectPeer(_peer);
        Closed("disconnected by client");
    }

    public void Dispose()
    {
        Disconnect();
        _manager.Stop();
    }

    private void Closed(string reason)
    {
        if (State == NetClientState.Disconnected && _link is null) return;
        State = NetClientState.Disconnected;
        ClientId = 0;
        DisconnectReason = reason;
        _link?.Dispose();
        _link = null;
        _peer = null;
        // Nothing the old session replicated is valid any more.
        var world = Replicator.World;
        foreach (var e in world.NetEntities.ToArray()) world.Destroy(e);
        Replicator = new ClientReplicator(_schema, world, traffic: Traffic);
        _assembler = new SnapshotAssembler();
        Disconnected?.Invoke(reason);
    }

    // ---- events (all on the Poll thread) ----

    private void OnReceive(NetPeer peer, NetPacketReader packet, DeliveryMethod method)
    {
        if (!ReferenceEquals(peer, _peer) || _link is null) return;
        if (!_link.TryOpen(method, packet.GetRemainingBytesSpan(), _receive, out var length)) return;
        try
        {
            var reader = new BitReader(_receive.AsSpan(0, length));
            switch ((MessageKind)reader.ReadByte())
            {
                case MessageKind.Welcome:
                    ClientId = reader.ReadVarUInt32();
                    ServerTickRate = reader.ReadDouble();
                    if (ClientId == 0 || !(ServerTickRate is > 0 and < 10_000)) throw new InvalidDataException("Bad welcome");
                    reader.ReadVarUInt32();
                    State = NetClientState.Connected;
                    Log.Info($"Joined as client {ClientId}, server at {ServerTickRate} Hz");
                    Welcomed?.Invoke();
                    break;
                case MessageKind.SnapshotFragment:
                    if (_assembler.Add(ref reader, out var snapshot, out var tick, out var lastInput)
                        && Replicator.Receive(snapshot) == ReceiveResult.Applied)
                    {
                        SnapshotsApplied++;
                        NetProtocol.Begin(_message, MessageKind.Ack);
                        _message.WriteVarUInt(tick);
                        _link.Send(Lane.Unreliable, _message);
                        SnapshotApplied?.Invoke(tick, lastInput);
                    }
                    break;
                case MessageKind.Rpc:
                    var id = RpcHandlers.ReadId(ref reader);
                    if (Traffic.IsOn) Traffic.Add(new NetTraffic.Kind(_rpcSchema.NameOf(id), true, false), length * 8L);
                    if (!Rpcs.Dispatch(RpcSender.Server, id, ref reader) && _unhandled.Add(id)) Log.Warn($"Server sent RPC {id}, which this client does not handle");
                    break;
                default:
                    throw new InvalidDataException("unexpected message kind");
            }
        }
        catch (InvalidDataException ex)
        {
            // An authenticated message we cannot read means the builds disagree: leave rather than guess.
            Log.Error($"Bad message from server: {ex.Message}");
            Disconnect();
        }
    }

    /// <summary>The UDP connection is up: prove we hold the session keys, so the server lets us in.</summary>
    private void OnConnected(NetPeer peer)
    {
        if (!ReferenceEquals(peer, _peer) || _link is null) return;
        NetProtocol.Begin(_message, MessageKind.Hello);
        _link.Send(Lane.Reliable, _message);
    }

    private void OnDisconnected(NetPeer peer, DisconnectInfo info)
    {
        if (!ReferenceEquals(peer, _peer)) return;
        var reason = info.Reason.ToString();
        if (info.AdditionalData is { AvailableBytes: > 0 } data)
        {
            var (refusal, message) = NetProtocol.ReadRefusal(data.GetRemainingBytesSpan());
            Refusal = refusal;
            if (message.Length > 0) reason = message;
        }
        Log.Info($"Disconnected: {reason}");
        Closed(reason);
    }

    private sealed class Listener(NetClient client) : INetEventListener
    {
        public void OnConnectionRequest(ConnectionRequest request) => request.Reject();
        public void OnPeerConnected(NetPeer peer) => client.OnConnected(peer);
        public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info) => client.OnDisconnected(peer, info);
        public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod method) => client.OnReceive(peer, reader, method);
        public void OnNetworkError(IPEndPoint endPoint, SocketError error) => Log.Warn($"Network error: {error}");
        public void OnNetworkReceiveUnconnected(IPEndPoint endPoint, NetPacketReader reader, UnconnectedMessageType type) { }
        public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
        public void OnMessageDelivered(NetPeer peer, object userData) { }
        public void OnNtpResponse(LiteNetLib.Utils.NtpPacket packet) { }
        public void OnPeerAddressChanged(NetPeer peer, IPEndPoint previousAddress) { }
    }
}
