using System.Diagnostics;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

public sealed record BotOptions
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 7777;
    public int Count { get; init; } = 50;
    public double Seconds { get; init; } = 30;
    /// <summary>They come in one after another, as players do.</summary>
    public int JoinPerSecond { get; init; } = 20;
    public ulong ProtocolId { get; init; }
    /// <summary>The server's key: the bots mint their own tokens with it.</summary>
    public byte[] TokenKey { get; init; } = [];
    public double TickRate { get; init; } = 20;
    public double Loss { get; init; }
    public int DelayMs { get; init; }
}

/// <summary>What a crowd of bots saw of a server.</summary>
public sealed record BotReport
{
    public int Asked { get; init; }
    public int Joined { get; init; }
    /// <summary>Joined, and lost the connection before the end.</summary>
    public int Dropped { get; init; }
    public string FirstProblem { get; init; } = "";
    public double AverageRoundTripMs { get; init; }
    public double WorstRoundTripMs { get; init; }
    /// <summary>Of the snapshots that a full rate would have brought, how many the average bot and the worst one got. 0 to 1.</summary>
    public double AverageSnapshots { get; init; }
    public double WorstSnapshots { get; init; }
    /// <summary>Per bot, once all of them were in.</summary>
    public double InKBPerSecond { get; init; }
    public double OutKBPerSecond { get; init; }
    public double AverageThingsSeen { get; init; }

    /// <summary>Everybody got in and stayed, and the server kept its rate for each of them.</summary>
    public bool Good => Joined == Asked && Dropped == 0 && WorstSnapshots >= 0.9;

    public override string ToString() => $"""
        {Joined} of {Asked} bots joined, {Dropped} were dropped{(FirstProblem.Length > 0 ? $" ({FirstProblem})" : "")}
        snapshots: {AverageSnapshots:P0} of full rate on average, {WorstSnapshots:P0} for the worst off
        each bot: in {InKBPerSecond:F1} KB/s, out {OutKBPerSecond:F1} KB/s, sees {AverageThingsSeen:F0} things
        round trip: {AverageRoundTripMs:F0} ms on average, {WorstRoundTripMs:F0} ms at worst
        """;
}

/// <summary>What a bot does this tick. Send RPCs through <paramref name="net"/> now and then too.</summary>
public delegate TInput BotMind<out TInput>(NetClient net, int bot, uint tick);

/// <summary>
/// Players that are not there: real clients without a window, all in this one process, to see how many a server holds before
/// people find out. On a server with rooms they fill one after another. Run them on another machine than the server, or both
/// slow each other down.
/// </summary>
public static class Bots
{
    private sealed class Bot<TInput>(NetClient net, LobbyClient? lobby) where TInput : unmanaged, IRpcMessage<TInput>
    {
        public readonly NetClient Net = net;
        public readonly LobbyClient? Lobby = lobby;
        public readonly InputSender<TInput> Inputs = new();
        public bool Asked, Joined, InRoom;
        public long SnapshotsBefore, InBefore, OutBefore;
        public double RoundTrips, WorstRoundTrip;
        public int Samples;
    }

    public static BotReport Run<TInput>(BotOptions options, Func<ReplicationSchema> createSchema, Func<RpcSchema> createRpcSchema, BotMind<TInput> mind, CancellationToken cancel = default)
        where TInput : unmanaged, IRpcMessage<TInput>
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createSchema);
        ArgumentNullException.ThrowIfNull(createRpcSchema);
        ArgumentNullException.ThrowIfNull(mind);
        if (options.Count is < 1 or > 4000) throw new ArgumentOutOfRangeException(nameof(options), "Count must be 1 to 4000");
        if (options.JoinPerSecond < 1) throw new ArgumentOutOfRangeException(nameof(options), "JoinPerSecond must be at least 1");
        using var authority = new ConnectTokenAuthority(options.TokenKey, options.ProtocolId);
        var bots = new Bot<TInput>[options.Count];
        for (var i = 0; i < bots.Length; i++)
        {
            var rpcs = createRpcSchema();
            var net = new NetClient(createSchema(), rpcs, new World(), new NetClientOptions
            {
                ProtocolId = options.ProtocolId,
                Conditioner = options.Loss > 0 || options.DelayMs > 0 ? new LinkConditioner(options.Loss, options.DelayMs, seed: i + 1) : null,
            });
            var bot = bots[i] = new Bot<TInput>(net, rpcs.Contains<CreateRoom>() ? new LobbyClient(net) : null);
            net.Welcomed += () => bot.Joined = true;
            net.SnapshotApplied += (_, input) => bot.Inputs.Acknowledge(input);
        }

        var watch = Stopwatch.StartNew();
        var step = 1 / options.TickRate;
        var measuring = false;
        double measuredFrom = 0;
        try
        {
            for (uint tick = 1; !cancel.IsCancellationRequested; tick++)
            {
                var now = watch.Elapsed.TotalSeconds;
                var due = Math.Min(bots.Length, (int)(now * options.JoinPerSecond) + 1);
                for (var i = 0; i < due; i++)
                {
                    if (bots[i].Asked) continue;
                    bots[i].Asked = true;
                    // A number of its own for each run and bot, so none takes another's place.
                    bots[i].Net.Connect(options.Host, options.Port, authority.Issue((ulong)Random.Shared.NextInt64(1, long.MaxValue), TimeSpan.FromMinutes(5)));
                }
                FillRooms(bots);
                Parallel.For(0, due, i => Play(bots[i], i, tick, mind));

                if (!measuring && due == bots.Length && now > (bots.Length - 1.0) / options.JoinPerSecond + 1)
                {
                    measuring = true;
                    measuredFrom = now;
                    foreach (var b in bots) (b.SnapshotsBefore, b.InBefore, b.OutBefore) = (b.Net.SnapshotsApplied, b.Net.BytesReceived, b.Net.BytesSent);
                }
                if (measuring && now - measuredFrom >= options.Seconds) break;
                var wait = tick * step - watch.Elapsed.TotalSeconds;
                if (wait > 0) Thread.Sleep(TimeSpan.FromSeconds(wait));
            }
            return Report(bots, measuring ? watch.Elapsed.TotalSeconds - measuredFrom : 0, options.TickRate);
        }
        finally
        {
            Parallel.ForEach(bots, b => b.Net.Dispose());
        }
    }

    private static void Play<TInput>(Bot<TInput> bot, int number, uint tick, BotMind<TInput> mind) where TInput : unmanaged, IRpcMessage<TInput>
    {
        bot.Net.Poll();
        if (bot.Net.State != NetClientState.Connected) return;
        bot.RoundTrips += bot.Net.RoundTripMs;
        bot.WorstRoundTrip = Math.Max(bot.WorstRoundTrip, bot.Net.RoundTripMs);
        bot.Samples++;
        // On a server with rooms there is nothing to play before the room starts.
        if (bot.Lobby is { IsOpen: true, Room: not { Phase: RoomPhase.Playing } }) return;
        bot.Inputs.Push(mind(bot.Net, number, tick));
        bot.Net.SendInputs(bot.Inputs);
    }

    /// <summary>The first of each roomful makes the room, the others join it by its code, and it starts when all are in.</summary>
    private static void FillRooms<TInput>(Bot<TInput>[] bots) where TInput : unmanaged, IRpcMessage<TInput>
    {
        var size = bots[0].Lobby?.RoomSize ?? 0;
        if (size == 0) return;
        for (var i = 0; i < bots.Length; i++)
        {
            var lobby = bots[i].Lobby!;
            if (!lobby.IsOpen) continue;
            var first = i / size * size;
            if (!bots[i].InRoom)
            {
                if (i == first) lobby.Create(PlayerName.From($"Bot {i}"));
                else if (bots[first].Lobby!.Room is { } room) lobby.Join(room.Code, PlayerName.From($"Bot {i}"));
                else continue;
                bots[i].InRoom = true;
            }
            else if (i == first && lobby.Room is { Phase: RoomPhase.Waiting } mine && mine.Players.Count == Math.Min(size, bots.Length - first)) lobby.Start();
        }
    }

    private static BotReport Report<TInput>(Bot<TInput>[] bots, double seconds, double tickRate) where TInput : unmanaged, IRpcMessage<TInput>
    {
        var joined = bots.Where(b => b.Joined).ToArray();
        var there = joined.Where(b => b.Net.State == NetClientState.Connected).ToArray();
        double Share(Bot<TInput> b) => seconds <= 0 ? 0 : Math.Min(1, (b.Net.SnapshotsApplied - b.SnapshotsBefore) / (seconds * tickRate));
        return new BotReport
        {
            Asked = bots.Length,
            Joined = joined.Length,
            Dropped = joined.Length - there.Length,
            FirstProblem = bots.Select(b => b.Net.DisconnectReason).FirstOrDefault(r => r.Length > 0) ?? "",
            AverageRoundTripMs = joined.Length == 0 ? 0 : joined.Average(b => b.Samples == 0 ? 0 : b.RoundTrips / b.Samples),
            WorstRoundTripMs = joined.Length == 0 ? 0 : joined.Max(b => b.WorstRoundTrip),
            AverageSnapshots = there.Length == 0 ? 0 : there.Average(Share),
            WorstSnapshots = there.Length == 0 ? 0 : there.Min(Share),
            InKBPerSecond = there.Length == 0 || seconds <= 0 ? 0 : there.Average(b => b.Net.BytesReceived - b.InBefore) / seconds / 1024,
            OutKBPerSecond = there.Length == 0 || seconds <= 0 ? 0 : there.Average(b => b.Net.BytesSent - b.OutBefore) / seconds / 1024,
            AverageThingsSeen = there.Length == 0 ? 0 : there.Average(b => b.Net.World.NetEntityCount),
        };
    }
}
