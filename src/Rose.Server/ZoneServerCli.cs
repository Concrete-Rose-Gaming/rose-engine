using System.Diagnostics;
using System.Globalization;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>
/// The command line every Rose zone server shares:
/// <code>
/// server keygen [--out server.key]                          make the secret token key (keep it private)
/// server token --key server.key [--account N] [--hours H]   issue a connect token (until the login service, M4)
/// server run --key server.key [--port 7777] [--bind 0.0.0.0] [--max-clients 100] [--tick-rate 20]
///            [--ticks N] [--net-loss 0..1] [--net-delay ms]  run the zone until Ctrl+C
/// </code>
/// </summary>
public static class ZoneServerCli
{
    public static int Run(string[] args, string name, ulong protocolId, Func<NetServerOptions, IZoneHost> createZone)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(createZone);
        var usage = $"""
            usage:
              {name} keygen [--out server.key]
              {name} token --key server.key [--account N] [--hours H]
              {name} run --key server.key [--port 7777] [--bind 0.0.0.0] [--max-clients 100] [--tick-rate 20] [--ticks N] [--net-loss 0..1] [--net-delay ms]
            """;
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(usage);
            return args.Length == 0 ? 2 : 0;
        }
        Dictionary<string, string> flags;
        try { flags = ParseFlags(args.AsSpan(1)); }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"{ex.Message}\n{usage}");
            return 2;
        }
        try
        {
            return args[0] switch
            {
                "keygen" => Keygen(flags),
                "token" => Token(flags, protocolId),
                "run" => RunZone(flags, protocolId, createZone),
                _ => Fail($"unknown command '{args[0]}'\n{usage}"),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
        {
            return Fail(ex.Message);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    private static Dictionary<string, string> ParseFlags(ReadOnlySpan<string> args)
    {
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"unexpected argument '{args[i]}'");
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"{args[i]} needs a value");
            flags[args[i][2..]] = args[++i];
        }
        return flags;
    }

    private static T Get<T>(Dictionary<string, string> flags, string key, T fallback) where T : IParsable<T> =>
        flags.TryGetValue(key, out var v) ? T.Parse(v, CultureInfo.InvariantCulture) : fallback;

    private static byte[] Key(Dictionary<string, string> flags) =>
        flags.TryGetValue("key", out var path) ? ConnectTokenAuthority.ReadKeyFile(path) : throw new ArgumentException("--key is required (make one with: keygen --out server.key)");

    private static int Keygen(Dictionary<string, string> flags)
    {
        var path = flags.GetValueOrDefault("out", "server.key");
        if (File.Exists(path)) return Fail($"{path} already exists; delete it first if you really want a new key (old tokens stop working)");
        ConnectTokenAuthority.WriteKeyFile(path, ConnectTokenAuthority.NewSecretKey());
        Console.WriteLine($"Wrote {path}. Keep it secret: anyone with it can mint tokens for your server.");
        return 0;
    }

    private static int Token(Dictionary<string, string> flags, ulong protocolId)
    {
        var hours = Get(flags, "hours", 24.0);
        if (!(hours > 0 && hours <= 24 * 365)) return Fail("--hours must be between 0 and 8760");
        var account = Get(flags, "account", (ulong)Random.Shared.NextInt64(1, long.MaxValue));
        using var authority = new ConnectTokenAuthority(Key(flags), protocolId);
        Console.WriteLine(authority.Issue(account, TimeSpan.FromHours(hours)).Encode());
        return 0;
    }

    private static int RunZone(Dictionary<string, string> flags, ulong protocolId, Func<NetServerOptions, IZoneHost> createZone)
    {
        var loss = Get(flags, "net-loss", 0.0);
        var delay = Get(flags, "net-delay", 0);
        var tickRate = Get(flags, "tick-rate", 20.0);
        if (!(tickRate is > 0 and <= 1000)) return Fail("--tick-rate must be between 0 and 1000");
        var options = new NetServerOptions
        {
            Port = Get(flags, "port", 7777),
            BindAddress = flags.GetValueOrDefault("bind", "0.0.0.0"),
            MaxClients = Get(flags, "max-clients", 100),
            ProtocolId = protocolId,
            TokenKey = Key(flags),
            TickRate = tickRate,
            Conditioner = loss > 0 || delay > 0 ? new LinkConditioner(loss, delay) : null,
        };
        if (options.Port is < 0 or > 65535) return Fail("--port must be 0 to 65535");
        var maxTicks = Get(flags, "ticks", 0L);

        using var zone = createZone(options);
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => cancel.Cancel();

        var report = Stopwatch.StartNew();
        long lastSent = 0, lastReceived = 0;
        HeadlessStats stats;
        try
        {
            stats = zone.Run(new HeadlessOptions { TickRate = tickRate, MaxTicks = maxTicks }, _ =>
            {
                if (report.Elapsed.TotalSeconds < 10) return;
                var seconds = report.Elapsed.TotalSeconds;
                report.Restart();
                var sent = zone.Net.BytesSent;
                var received = zone.Net.BytesReceived;
                Log.Info($"{zone.Net.Connections.Count} player(s), {zone.World.NetEntityCount} entities, " +
                         $"out {(sent - lastSent) / seconds / 1024:F1} KB/s, in {(received - lastReceived) / seconds / 1024:F1} KB/s");
                lastSent = sent;
                lastReceived = received;
            }, cancel.Token);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(ex.Message);
        }
        Log.Info($"Stopped after {stats.Ticks} ticks: avg {stats.AverageTickMs:F2} ms, slowest {stats.SlowestTickMs:F2} ms, {stats.DroppedTicks} dropped");
        return 0;
    }
}
