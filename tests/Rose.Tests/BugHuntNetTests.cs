using System.Net;
using System.Reflection;
using LiteNetLib;
using Rose.Net;
using Rose.Serialization;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>Regression tests from the M3 transport bug hunt: each comment describes the attack as found; the test asserts the fix. Real loopback UDP, like ZoneTests.</summary>
[Collection("network")]
public sealed class BugHuntNetTests : IDisposable
{
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly ZoneServer<PlayerInput> _zone;
    private readonly List<NetClient> _clients = new();
    private readonly List<NetManager> _raw = new();
    private uint _tick;

    public BugHuntNetTests()
    {
        _zone = SandboxZone.Create(new NetServerOptions
        {
            Port = 0,
            BindAddress = "127.0.0.1",
            ProtocolId = SandboxZone.ProtocolId,
            TokenKey = _key,
        }, 4);
        _zone.Start();
    }

    public void Dispose()
    {
        foreach (var c in _clients) c.Dispose();
        foreach (var m in _raw) m.Stop();
        _zone.Dispose();
    }

    private ConnectToken Token(ulong account = 1)
    {
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        return authority.Issue(account, TimeSpan.FromMinutes(5));
    }

    private NetClient NewClient()
    {
        var c = new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(),
            new NetClientOptions { ProtocolId = SandboxZone.ProtocolId });
        _clients.Add(c);
        return c;
    }

    private void Tick()
    {
        _zone.Tick(new Time(PlayerMovement.Step, 0, 0, _tick * PlayerMovement.Step, _tick, ++_tick));
        foreach (var c in _clients) c.Poll();
        foreach (var m in _raw) m.PollEvents();
    }

    private bool Until(Func<bool> done, int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (done()) return true;
            Tick();
            Thread.Sleep(2);
        }
        return done();
    }

    /// <summary>Poll both ends without ticking (no snapshots, so no acks eat the rate budget).</summary>
    private void PollFor(int ms)
    {
        var deadline = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < deadline)
        {
            _zone.Net.Poll();
            foreach (var c in _clients) c.Poll();
            Thread.Sleep(2);
        }
    }

    /// <summary>The LiteNetLib peer under a NetClient: sending raw bytes through it puts exactly the
    /// datagrams on the wire that an attacker spoofing (or replaying from) the client's address would.</summary>
    private static NetPeer PeerOf(NetClient c) =>
        (NetPeer)typeof(NetClient).GetField("_peer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c)!;

    private static byte[] SealedWave(ConnectToken token)
    {
        using var cipher = new PacketCipher(token.ClientToServerKey, token.ServerToClientKey, isServer: false);
        var plain = new BitWriter();
        NetProtocol.Begin(plain, MessageKind.Rpc);
        RpcHandlers.Write(plain, new Wave());
        var output = new byte[plain.ByteLength + PacketCipher.Overhead];
        cipher.Seal(Lane.Reliable, plain.AsSpan(), output);
        return output;
    }

    // 1. A connect token can be used for any number of sessions from the same address, and every
    //    session restarts the AES-GCM sequence (= nonce) at 1 under the same two keys.
    [Fact]
    public void PacketsRecordedInAnEarlierSessionDoNotReplay()
    {
        var token = Token(7);
        var c = NewClient();
        var waves = 0;
        c.Rpcs.On<Waved>((RpcSender _, in Waved _) => waves++);

        // Session 1: the client waves. Its first reliable packet is exactly SealedWave(token)
        // (AES-GCM is deterministic for a fixed key, nonce and plaintext); an eavesdropper records it.
        c.Connect("127.0.0.1", _zone.Net.Port, token);
        Assert.True(Until(() => c.State == NetClientState.Connected && _zone.PlayerCount == 1));
        var recorded = SealedWave(token);
        c.Send(new Wave());
        Assert.True(Until(() => waves == 1));
        c.Disconnect();
        Assert.True(Until(() => _zone.PlayerCount == 0));

        // Session 2: same token, same socket. The server accepts it (no one-time use).
        c.Connect("127.0.0.1", _zone.Net.Port, token);
        Assert.True(Until(() => c.State == NetClientState.Connected && _zone.PlayerCount == 1), $"{c.State} {c.DisconnectReason}");
        for (var i = 0; i < SandboxZone.WaveCooldownTicks + 2; i++) Tick();

        // The recorded session-1 packet is replayed into session 2: it authenticates (same key,
        // same nonce) and the server acts on a Wave this session never sent.
        waves = 0;
        PeerOf(c).Send(recorded, DeliveryMethod.ReliableOrdered);
        Until(() => waves > 0, 1500);
        Assert.True(waves == 0, "a packet recorded in an earlier session was accepted: nonce/key reuse across sessions");
    }

    // 2. Rejected is a lifetime counter fed by packets nobody authenticated, so anyone who can put
    //    201 datagrams on the wire with a victim's source address (spoofing, or replaying any one of
    //    its captured packets) gets that victim kicked. The token bucket is also charged before
    //    authentication, so the same junk starves the victim's real traffic.
    [Fact]
    public void UnauthenticatedJunkFromAVictimsAddressDoesNotKickTheVictim()
    {
        var victim = NewClient();
        victim.Connect("127.0.0.1", _zone.Net.Port, Token(9));
        Assert.True(Until(() => victim.State == NetClientState.Connected && _zone.PlayerCount == 1));
        var peer = PeerOf(victim);
        var junk = new byte[40];
        // Spread over a few seconds so the rate limiter is not what drops them.
        for (var burst = 0; burst < 6; burst++)
        {
            for (var i = 0; i < 40; i++) peer.Send(junk, DeliveryMethod.Unreliable);
            PollFor(600);
        }
        PollFor(500);
        var conn = _zone.Net.Connections.SingleOrDefault();
        Assert.True(victim.State == NetClientState.Connected,
            $"rejected {conn?.Link.Rejected} throttled {conn?.Throttled}; victim was dropped: {victim.Refusal} '{victim.DisconnectReason}' after forged packets it never sent");
    }

    // 3. The connect request is plaintext and the server spawns a player as soon as LiteNetLib
    //    connects, without the client proving it holds the session keys. Anyone who sees the request
    //    (same Wi-Fi, a router) can replay it from their own address first: a ghost player joins, the
    //    token is bound to the attacker's address, and the real owner is refused.
    [Fact]
    public void ReplayedConnectRequestSpawnsNoGhostAndTheOwnerGetsIn()
    {
        var token = Token(11);
        var request = NetProtocol.WriteConnectRequest(token, SandboxSimulation.CreateSchema().Fingerprint, SandboxZone.CreateRpcSchema().Fingerprint, new byte[NetProtocol.SaltSize]);

        var attacker = new NetManager(new EventBasedNetListener());
        _raw.Add(attacker);
        Assert.True(attacker.Start());
        attacker.Connect(new IPEndPoint(IPAddress.Loopback, _zone.Net.Port), request);
        // The replayer opens a UDP connection but cannot prove it holds the keys, so no player spawns.
        Assert.False(Until(() => _zone.PlayerCount > 0, 1000));

        var owner = NewClient();
        owner.Connect("127.0.0.1", _zone.Net.Port, token);
        Until(() => owner.State != NetClientState.Connecting);
        Assert.True(owner.State == NetClientState.Connected,
            $"owner refused ({owner.Refusal}: {owner.DisconnectReason}) while a keyless replayer holds a player slot ({_zone.PlayerCount} player)");
    }

    // 4. NetServer never lowers LiteNetLib's MaxFragmentsCount, so a client can make the server
    //    reassemble reliable messages of tens of megabytes (SecureLink only drops them afterwards,
    //    silently, without counting or kicking).
    [Fact]
    public void ClientStreamingAHugeMessageIsKicked()
    {
        var c = NewClient();
        c.Connect("127.0.0.1", _zone.Net.Port, Token(31));
        Assert.True(Until(() => c.State == NetClientState.Connected));
        var before = _zone.Net.BytesReceived;
        var blob = new byte[8 * 1024 * 1024];
        // Our own client refuses to build such a message; an attacker's LiteNetLib would not.
        var clientManager = (NetManager)typeof(NetClient).GetField("_manager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c)!;
        clientManager.MaxFragmentsCount = ushort.MaxValue;
        PeerOf(c).Send(blob, DeliveryMethod.ReliableOrdered);
        Until(() => _zone.Net.BytesReceived - before > blob.Length || c.State != NetClientState.Connected, 20_000);
        var manager = (NetManager)typeof(NetServer).GetField("_manager", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_zone.Net)!;
        Assert.True(c.State != NetClientState.Connected,
            $"server took {(_zone.Net.BytesReceived - before) / 1024} KB of one message (MaxFragmentsCount {manager.MaxFragmentsCount}) and the sender is still connected");
        Assert.Equal(NetRefusal.ProtocolViolation, c.Refusal);
    }

    // 5. TakeToken runs before decryption, so a reliable packet dropped by the rate limiter never
    //    advances PacketCipher._nextReliable. Every later reliable packet is then "out of order":
    //    the client's reliable lane is dead for good, and its next 200 reliable messages get it kicked.
    [Fact]
    public void ReliableLaneSurvivesAThrottledBurst()
    {
        var c = NewClient();
        var waves = 0;
        c.Rpcs.On<Waved>((RpcSender _, in Waved _) => waves++);
        c.Connect("127.0.0.1", _zone.Net.Port, Token(41));
        Assert.True(Until(() => c.State == NetClientState.Connected && _zone.PlayerCount == 1));
        // A burst over the 2 x 120 bucket (a spammy button, a macro). The extras should just be dropped.
        for (var i = 0; i < 300; i++) c.Send(new Wave());
        PollFor(1500);
        for (var i = 0; i < SandboxZone.WaveCooldownTicks + 2; i++) { Tick(); Thread.Sleep(10); }
        waves = 0;
        // Much later, at a polite rate, one more wave.
        c.Send(new Wave());
        for (var i = 0; i < 100 && waves == 0; i++) { Tick(); Thread.Sleep(20); }
        var conn = _zone.Net.Connections.SingleOrDefault();
        Assert.True(waves > 0, $"a wave sent at a normal rate after the burst was never handled (throttled {conn?.Throttled}, rejected {conn?.Link.Rejected})");
    }
}
