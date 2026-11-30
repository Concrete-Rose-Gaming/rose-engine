using System.Numerics;
using Rose.Net;
using Rose.Serialization;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests;

public class ConnectTokenTests
{
    private const ulong Protocol = 0xABCDEF;

    [Fact]
    public void IssuedTokenRoundTripsThroughTextAndOpens()
    {
        var key = ConnectTokenAuthority.NewSecretKey();
        using var authority = new ConnectTokenAuthority(key, Protocol);
        var token = authority.Issue(4242, TimeSpan.FromMinutes(5));
        Assert.True(ConnectToken.TryParse(token.Encode(), out var parsed));
        Assert.Equal(token.ExpiresUnixSeconds, parsed.ExpiresUnixSeconds);
        Assert.True(authority.TryOpen(parsed.Sealed, parsed.ExpiresUnixSeconds, DateTimeOffset.UtcNow, out var data, out _));
        Assert.Equal(4242UL, data.AccountId);
        Assert.Equal(parsed.ClientToServerKey, data.ClientToServerKey);
        Assert.Equal(parsed.ServerToClientKey, data.ServerToClientKey);
    }

    [Fact]
    public void WrongKeyWrongProtocolTamperingAndExpiryAreRefused()
    {
        var key = ConnectTokenAuthority.NewSecretKey();
        using var authority = new ConnectTokenAuthority(key, Protocol);
        var token = authority.Issue(1, TimeSpan.FromMinutes(5));
        var now = DateTimeOffset.UtcNow;

        using var otherKey = new ConnectTokenAuthority(ConnectTokenAuthority.NewSecretKey(), Protocol);
        Assert.False(otherKey.TryOpen(token.Sealed, token.ExpiresUnixSeconds, now, out _, out var r1));
        Assert.Equal("invalid token", r1);

        using var otherProtocol = new ConnectTokenAuthority(key, Protocol + 1);
        Assert.False(otherProtocol.TryOpen(token.Sealed, token.ExpiresUnixSeconds, now, out _, out _));

        // The client cannot extend its own token: the expiry is bound into the seal.
        Assert.False(authority.TryOpen(token.Sealed, token.ExpiresUnixSeconds + 3600, now, out _, out _));

        for (var i = 0; i < token.Sealed.Length; i += 7)
        {
            var tampered = (byte[])token.Sealed.Clone();
            tampered[i] ^= 0x40;
            Assert.False(authority.TryOpen(tampered, token.ExpiresUnixSeconds, now, out _, out _));
        }

        Assert.False(authority.TryOpen(token.Sealed, token.ExpiresUnixSeconds, now.AddMinutes(6), out _, out var r2));
        Assert.Equal("token expired", r2);
        Assert.False(authority.TryOpen(token.Sealed.AsSpan(1), token.ExpiresUnixSeconds, now, out _, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rose1.")]
    [InlineData("rose1.!!!!")]
    [InlineData("rose2.AAAA")]
    [InlineData("rose1.AAAA")]
    public void GarbageTokensDoNotParse(string? text) => Assert.False(ConnectToken.TryParse(text, out _));

    [Fact]
    public void KeyFilesRoundTripAndAreNotOverwritten()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rose-key-{Guid.NewGuid():N}.key");
        try
        {
            var key = ConnectTokenAuthority.NewSecretKey();
            ConnectTokenAuthority.WriteKeyFile(path, key);
            Assert.Equal(key, ConnectTokenAuthority.ReadKeyFile(path));
            Assert.Throws<IOException>(() => ConnectTokenAuthority.WriteKeyFile(path, key));
            File.WriteAllText(path, "not base64 at all");
            Assert.Throws<InvalidDataException>(() => ConnectTokenAuthority.ReadKeyFile(path));
            File.WriteAllText(path, Convert.ToBase64String(new byte[16]));
            Assert.Throws<InvalidDataException>(() => ConnectTokenAuthority.ReadKeyFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PacketCipherTests
{
    private static (PacketCipher Client, PacketCipher Server) Pair()
    {
        var c2s = ConnectTokenAuthority.NewSecretKey();
        var s2c = ConnectTokenAuthority.NewSecretKey();
        return (new PacketCipher(c2s, s2c, isServer: false), new PacketCipher(c2s, s2c, isServer: true));
    }

    private static byte[] Seal(PacketCipher c, Lane lane, byte[] plain)
    {
        var buffer = new byte[plain.Length + PacketCipher.Overhead];
        Assert.Equal(buffer.Length, c.Seal(lane, plain, buffer));
        return buffer;
    }

    private static bool Open(PacketCipher c, Lane lane, byte[] packet, out byte[] plain)
    {
        var buffer = new byte[packet.Length];
        var ok = c.TryOpen(lane, packet, buffer, out var length);
        plain = buffer[..length];
        return ok;
    }

    [Fact]
    public void BothDirectionsRoundTrip()
    {
        var (client, server) = Pair();
        Assert.True(Open(server, Lane.Reliable, Seal(client, Lane.Reliable, [1, 2, 3]), out var a));
        Assert.Equal([1, 2, 3], a);
        Assert.True(Open(client, Lane.Unreliable, Seal(server, Lane.Unreliable, [9]), out var b));
        Assert.Equal([9], b);
        Assert.True(Open(client, Lane.Unreliable, Seal(server, Lane.Unreliable, []), out var empty));
        Assert.Empty(empty);
    }

    [Fact]
    public void ForgedReflectedAndCrossLanePacketsAreRejected()
    {
        var (client, server) = Pair();
        var packet = Seal(client, Lane.Unreliable, [1, 2, 3, 4]);
        for (var i = 0; i < packet.Length; i++)
        {
            var bad = (byte[])packet.Clone();
            bad[i] ^= 1;
            Assert.False(Open(server, Lane.Unreliable, bad, out _));
        }
        // A packet bounced back at its sender, or replayed into the other lane, does not open.
        Assert.False(Open(client, Lane.Unreliable, packet, out _));
        Assert.False(Open(server, Lane.Reliable, packet, out _));
        Assert.False(Open(server, Lane.Unreliable, packet[..10], out _));
        Assert.True(Open(server, Lane.Unreliable, packet, out _));
        Assert.True(server.Rejected > packet.Length);
    }

    [Fact]
    public void UnreliableLaneAcceptsReorderingButNotReplay()
    {
        var (client, server) = Pair();
        var packets = Enumerable.Range(0, 2000).Select(i => Seal(client, Lane.Unreliable, [(byte)i])).ToArray();
        Assert.True(Open(server, Lane.Unreliable, packets[10], out _));
        Assert.True(Open(server, Lane.Unreliable, packets[3], out _));
        Assert.False(Open(server, Lane.Unreliable, packets[3], out _));
        Assert.False(Open(server, Lane.Unreliable, packets[10], out _));
        Assert.True(Open(server, Lane.Unreliable, packets[1500], out _));
        // Far behind the newest: outside the replay window.
        Assert.False(Open(server, Lane.Unreliable, packets[4], out _));
        Assert.True(Open(server, Lane.Unreliable, packets[1000], out _));
        Assert.False(Open(server, Lane.Unreliable, packets[1000], out _));
        Assert.True(Open(server, Lane.Unreliable, packets[1999], out _));
    }

    [Fact]
    public void ReliableLaneMustArriveInExactOrder()
    {
        var (client, server) = Pair();
        var p1 = Seal(client, Lane.Reliable, [1]);
        var p2 = Seal(client, Lane.Reliable, [2]);
        var p3 = Seal(client, Lane.Reliable, [3]);
        Assert.False(Open(server, Lane.Reliable, p2, out _));
        Assert.True(Open(server, Lane.Reliable, p1, out _));
        Assert.False(Open(server, Lane.Reliable, p1, out _));
        Assert.True(Open(server, Lane.Reliable, p2, out _));
        Assert.True(Open(server, Lane.Reliable, p3, out _));
    }
}

public class SnapshotFragmentTests
{
    private static byte[] Fragment(uint tick, uint lastInput, int index, int count, byte[] data)
    {
        var w = new BitWriter();
        SnapshotFragments.Write(w, tick, lastInput, index, count, data);
        return w.ToArray();
    }

    private static bool Add(SnapshotAssembler a, byte[] message, out byte[] snapshot, out uint tick, out uint lastInput)
    {
        var r = new BitReader(message);
        Assert.Equal(2, r.ReadByte()); // MessageKind.SnapshotFragment
        return a.Add(ref r, out snapshot, out tick, out lastInput);
    }

    private static byte[][] Split(byte[] payload, int chunk, uint tick, uint lastInput = 0)
    {
        var count = (payload.Length + chunk - 1) / chunk;
        return Enumerable.Range(0, count).Select(i => Fragment(tick, lastInput, i, count, payload[(i * chunk)..Math.Min(payload.Length, (i + 1) * chunk)])).ToArray();
    }

    [Fact]
    public void ReassemblesOutOfOrderAndIgnoresDuplicates()
    {
        var payload = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
        var parts = Split(payload, 1200, tick: 9, lastInput: 31);
        var a = new SnapshotAssembler();
        var order = new[] { 4, 0, 2, 2, 3 };
        foreach (var i in order) Assert.False(Add(a, parts[i], out _, out _, out _));
        Assert.True(Add(a, parts[1], out var snapshot, out var tick, out var lastInput));
        Assert.Equal(payload, snapshot);
        Assert.Equal(9u, tick);
        Assert.Equal(31u, lastInput);
        // Late pieces of a delivered tick are stale.
        Assert.False(Add(a, parts[0], out _, out _, out _));
        Assert.True(a.Discarded >= 2);
    }

    [Fact]
    public void ANewerCompleteTickAbandonsOlderPartialOnes()
    {
        var a = new SnapshotAssembler();
        var old = Split(new byte[3000], 1000, tick: 5);
        var newer = Split(new byte[10], 1000, tick: 6);
        Assert.False(Add(a, old[0], out _, out _, out _));
        Assert.True(Add(a, newer[0], out _, out var t, out _));
        Assert.Equal(6u, t);
        Assert.Equal(1, a.Abandoned);
        Assert.False(Add(a, old[1], out _, out _, out _));
    }

    [Fact]
    public void BoundsTheNumberOfTicksInFlight()
    {
        var a = new SnapshotAssembler(maxPending: 2);
        for (uint t = 10; t < 20; t++) Assert.False(Add(a, Split(new byte[200], 100, t)[0], out _, out _, out _));
        // The newest two survive and can still complete.
        Assert.True(Add(a, Split(new byte[200], 100, 19)[1], out _, out var tick, out _));
        Assert.Equal(19u, tick);
    }

    [Fact]
    public void MalformedHeadersThrow()
    {
        var a = new SnapshotAssembler(maxFragmentBytes: 100);
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(0, 0, 0, 1, [1]), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(1, 0, 2, 2, [1]), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(1, 0, 0, 0, [1]), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(1, 0, 0, 1, []), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(1, 0, 0, 1, new byte[101]), out _, out _, out _));
        Assert.False(Add(a, Fragment(3, 0, 0, 2, [1]), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(3, 0, 1, 3, [1]), out _, out _, out _));
        Assert.Throws<InvalidDataException>(() => Add(a, Fragment(3, 5, 1, 2, [1]), out _, out _, out _));
    }
}

public class InputStreamTests
{
    private static Steer S(float x, bool jump = false) => new() { Move = new Vector2(x, 0), Jump = jump };

    private static void Deliver(InputSender<Steer> sender, InputQueue<Steer> queue)
    {
        var w = new BitWriter();
        sender.Write(w);
        var r = new BitReader(w.AsSpan());
        queue.Receive(ref r);
    }

    [Fact]
    public void RedundancyCoversLostPacketsAndDuplicatesAreDropped()
    {
        var sender = new InputSender<Steer>();
        var queue = new InputQueue<Steer>(maxBuffered: 8);
        sender.Push(S(0.25f));
        sender.Push(S(0.5f));
        // First two packets lost; the third carries all three inputs.
        sender.Push(S(0.75f, jump: true));
        Deliver(sender, queue);
        Deliver(sender, queue);
        Assert.Equal(3, queue.Count);
        Assert.True(queue.TryDequeue(out var a) && a.Move.X == 0.25f);
        Assert.True(queue.TryDequeue(out var b) && b.Move.X == 0.5f);
        Assert.True(queue.TryDequeue(out var c) && c.Move.X == 0.75f && c.Jump);
        Assert.False(queue.TryDequeue(out _));
        Assert.Equal(3u, queue.LastProcessed);
        Assert.Equal(1, queue.Starved);

        sender.Acknowledge(queue.LastProcessed);
        Assert.Empty(sender.Unacknowledged());
        sender.Push(S(-1));
        Assert.Equal([4u], sender.Unacknowledged().Select(u => u.Sequence));
    }

    [Fact]
    public void FloodingInputsCannotBuyExtraMovement()
    {
        var sender = new InputSender<Steer>();
        var queue = new InputQueue<Steer>(maxBuffered: 3);
        for (var i = 0; i < 10; i++) sender.Push(S(1));
        Deliver(sender, queue);
        Assert.Equal(3, queue.Count);
        Assert.Equal(7, queue.Skipped);
        Assert.Equal(7u, queue.LastProcessed);
        var applied = 0;
        while (queue.TryDequeue(out _)) applied++;
        Assert.Equal(3, applied);
        Assert.Equal(10u, queue.LastProcessed);
    }

    [Fact]
    public void SenderSendsAtMostSixteenAndKeepsHistoryForReplay()
    {
        var sender = new InputSender<Steer>();
        for (var i = 1; i <= 40; i++) sender.Push(S(i / 64f));
        var w = new BitWriter();
        sender.Write(w);
        var r = new BitReader(w.AsSpan());
        Assert.Equal(40u, r.ReadVarUInt32());
        Assert.Equal(16, r.ReadByte());
        Assert.Equal(40, sender.Unacknowledged().Count());
        Assert.True(sender.TryGet(1, out var first) && first.Move.X == 1 / 64f);
        Assert.False(sender.TryGet(41, out _));
    }

    [Theory]
    [InlineData(5u, 17)]   // more than a packet may carry
    [InlineData(2u, 3)]    // more inputs than sequence numbers
    public void MalformedInputPacketsThrow(uint newest, int count)
    {
        var w = new BitWriter();
        w.WriteVarUInt(newest);
        w.WriteByte((byte)count);
        var queue = new InputQueue<Steer>();
        Assert.Throws<InvalidDataException>(() =>
        {
            var r = new BitReader(w.AsSpan());
            queue.Receive(ref r);
        });
        var truncated = new BitWriter();
        truncated.WriteVarUInt(3);
        truncated.WriteByte(2);
        Assert.Throws<InvalidDataException>(() =>
        {
            var r = new BitReader(truncated.AsSpan());
            queue.Receive(ref r);
        });
    }
}

public class RpcTests
{
    [Fact]
    public void MessagesRoundTripThroughTheirHandler()
    {
        var handlers = new RpcHandlers(RpcDirection.ToServer);
        Chat? got = null;
        RpcSender from = default;
        handlers.On<Chat>((RpcSender s, in Chat c) => { got = c; from = s; });
        var w = new BitWriter();
        RpcHandlers.Write(w, new Chat { Channel = -3, Volume = 0.74f, Shout = true, Target = new NetId(77) });
        var r = new BitReader(w.AsSpan());
        Assert.True(handlers.Dispatch(new RpcSender(5), RpcHandlers.ReadId(ref r), ref r));
        Assert.Equal(-3, got!.Value.Channel);
        Assert.Equal(0.5f, got.Value.Volume); // quantized to 0.5
        Assert.True(got.Value.Shout);
        Assert.Equal(77u, got.Value.Target.Value);
        Assert.Equal(5u, from.ClientId);
    }

    [Fact]
    public void ATableOnlyTakesMessagesGoingItsWay()
    {
        var server = new RpcHandlers(RpcDirection.ToServer);
        Assert.Throws<InvalidOperationException>(() => server.On<Ping>((RpcSender _, in Ping _) => { }));
        var client = new RpcHandlers(RpcDirection.ToClient);
        Assert.Throws<InvalidOperationException>(() => client.On<Chat>((RpcSender _, in Chat _) => { }));
        // A server never handling Ping means a client cannot make it run one.
        var w = new BitWriter();
        RpcHandlers.Write(w, new Ping { Tick = 3 });
        var r = new BitReader(w.AsSpan());
        Assert.False(server.Dispatch(new RpcSender(1), RpcHandlers.ReadId(ref r), ref r));
    }

    [Fact]
    public void SchemaFingerprintCoversEveryMessage()
    {
        var all = Rose.Tests.RpcMessages.Register(new RpcSchema());
        Assert.Equal(Rose.Tests.RpcMessages.Count, all.Count);
        Assert.True(all.Contains<Chat>());
        var fewer = new RpcSchema().Register<Chat>().Register<Ping>();
        Assert.NotEqual(all.Fingerprint, fewer.Fingerprint);
        Assert.Equal(all.Fingerprint, Rose.Tests.RpcMessages.Register(new RpcSchema()).Fingerprint);
        Assert.Throws<InvalidOperationException>(() => all.Register<Chat>());
    }

    [Fact]
    public void TruncatedBodiesThrowInvalidData()
    {
        var handlers = new RpcHandlers(RpcDirection.ToServer).On<Chat>((RpcSender _, in Chat _) => { });
        var w = new BitWriter();
        RpcHandlers.Write(w, new Chat { Channel = 1_000_000, Volume = 100, Target = new NetId(uint.MaxValue) });
        var full = w.ToArray();
        for (var cut = 1; cut < full.Length; cut++)
        {
            var bytes = full[..cut];
            Assert.ThrowsAny<InvalidDataException>(() =>
            {
                var r = new BitReader(bytes);
                handlers.Dispatch(default, RpcHandlers.ReadId(ref r), ref r);
            });
        }
    }
}

public class InterpolationTests
{
    [Fact]
    public void BracketBlendsBetweenReceivedSnapshotsAndBridgesGaps()
    {
        var schema = Rose.Tests.ReplicatedComponents.Register(new ReplicationSchema());
        var server = new World();
        var e = server.Create();
        server.AssignNetId(e);
        var replicator = new ServerReplicator(schema, 1);
        var client = new ClientReplicator(schema, new World());
        var w = new BitWriter();
        foreach (var tick in new uint[] { 1, 2, 4, 5 }) // tick 3 is lost
        {
            server.Set(e, new Position { Value = new Vector2(tick * 10, 0) });
            replicator.WriteSnapshot(server, tick, w);
            Assert.Equal(ReceiveResult.Applied, client.Receive(w.AsSpan()));
        }
        var id = server.GetNetId(e);

        Assert.True(client.TryGetBracket(1.5, out var a, out var b, out var t));
        Assert.Equal((1u, 2u, 0.5f), (a.Tick, b.Tick, t));
        Assert.True(client.TryGetBracket(3.0, out a, out b, out t));
        Assert.Equal((2u, 4u, 0.5f), (a.Tick, b.Tick, t));
        Assert.True(a.TryGet(id, out Position pa));
        Assert.True(b.TryGet(id, out Position pb));
        Assert.Equal(30f, Vector2.Lerp(pa.Value, pb.Value, t).X);
        // Past the newest: hold the newest.
        Assert.True(client.TryGetBracket(9, out a, out b, out _));
        Assert.Equal((5u, 5u), (a.Tick, b.Tick));
        Assert.False(client.TryGetBracket(double.NaN, out _, out _, out _));
    }

    [Fact]
    public void ClockTracksTheServerAndSnapsAfterAStall()
    {
        var clock = new InterpolationClock(delayTicks: 2);
        Assert.Equal(0, clock.Advance(0.05, 20));
        uint tick = 10;
        clock.OnSnapshot(tick);
        clock.Advance(0.0, 20);
        Assert.Equal(8, clock.RenderTick, 3);
        for (var i = 0; i < 200; i++)
        {
            if (i % 3 == 0) clock.OnSnapshot(++tick); // snapshots every 3 frames of 1/60 s = 20 Hz
            clock.Advance(1 / 60.0, 20);
        }
        Assert.InRange(clock.RenderTick, tick - 2.5, tick - 0.5);
        clock.OnSnapshot(tick + 100);
        clock.Advance(1 / 60.0, 20);
        Assert.InRange(clock.RenderTick, tick + 97, tick + 99);
    }
}

public class InputActionTests
{
    [Fact]
    public void AxisCombinesKeysAndNormalizesDiagonals()
    {
        var input = new Input();
        var move = input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W).Bind(Key.Left, Key.Right, Key.Down, Key.Up);
        input.SetKey(Key.D, true);
        Assert.Equal(Vector2.UnitX, move.Value);
        input.SetKey(Key.W, true);
        Assert.Equal(1f, move.Value.Length(), 5);
        Assert.True(move.Value.X > 0 && move.Value.Y > 0);
        input.SetKey(Key.Right, true); // same direction twice is not faster
        Assert.Equal(1f, move.Value.Length(), 5);
        input.SetKey(Key.A, true);     // left and right cancel... mostly: two rights, one left
        input.SetKey(Key.Right, false);
        Assert.Equal(Vector2.UnitY, move.Value);
        input.ReleaseAll();
        Assert.Equal(Vector2.Zero, move.Value);
    }

    [Fact]
    public void ButtonPressIsLatchedUntilTaken()
    {
        var input = new Input();
        var wave = input.Button("Wave").Bind(Key.Space, Key.Enter);
        input.SetKey(Key.Space, true);
        input.SetKey(Key.Space, false); // a tap shorter than a tick
        Assert.False(wave.IsDown);
        Assert.True(wave.TakePress());
        Assert.False(wave.TakePress());
        input.SetKey(Key.Space, true);
        input.SetKey(Key.Enter, true); // second key while held: still one press
        Assert.True(wave.TakePress());
        Assert.False(wave.TakePress());
        Assert.Same(wave, input.Button("Wave"));
        input.SetKey((Key)60000, true); // out of range: ignored
    }
}
