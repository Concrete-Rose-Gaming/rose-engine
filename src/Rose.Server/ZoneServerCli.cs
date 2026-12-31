using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>
/// The command line every Rose zone server shares:
/// <code>
/// server keygen [--out server.key]                          make the secret token key (keep it private)
/// server token --key server.key [--account N] [--hours H]   issue a connect token to someone without an account
/// server run --key server.key [--port 7777] [--bind 0.0.0.0] [--max-clients 100]
///            [--ticks N] [--net-loss 0..1] [--net-delay ms]  run the zone until Ctrl+C or SIGTERM
///            [--rooms N [--room-size 8]]                    instead of one shared zone, up to N private rooms with codes
///            [--status 7780]                                a page that shows how the server is doing, on this machine only
///                                                           (ADDRESS:PORT for others too: it has no password)
///            [--accounts DIR [--new-accounts no]]           players make accounts and sign in, on TCP with the same port number;
///                                                           what they have is kept there too
///            [--backups DIR]                                make a backup of all that there once a day, and keep the last 14
/// server accounts --accounts DIR [--ban NAME [--reason TEXT] | --unban NAME | --new-password NAME | --delete NAME]
///                                                           without one of those, list them. Works while the server runs
/// server backup --accounts DIR --backups DIR                copy accounts and what players have to a zip file. Works while the server runs
/// server restore --accounts DIR --from FILE                 put one back, where there are no accounts
/// server bots --key server.key [--connect HOST:7777] [--count 50] [--seconds 30] [--net-loss 0..1] [--net-delay ms]
///                                                           fill a running server with players that aren't there, and say how it held up
/// </code>
/// </summary>
public static class ZoneServerCli
{
    /// <param name="tickRate">The game's simulation rate. Fixed by the game, not a flag: its movement code assumes it.</param>
    /// <param name="createLobby">Makes the host for <c>--rooms</c>. Leave it out if the game has no rooms.</param>
    /// <param name="runBots">Runs <see cref="Bots"/> that play this game, for the <c>bots</c> command.</param>
    public static int Run(string[] args, string name, ulong protocolId, double tickRate, Func<NetServerOptions, IZoneHost> createZone,
        Func<NetServerOptions, LobbyOptions, IZoneHost>? createLobby = null, Func<BotOptions, CancellationToken, BotReport>? runBots = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(createZone);
        var usage = $"""
            usage:
              {name} keygen [--out server.key]
              {name} token --key server.key [--account N] [--hours H]
              {name} run --key server.key [--port 7777] [--bind 0.0.0.0] [--max-clients 100] [--ticks N] [--net-loss 0..1] [--net-delay ms]{(createLobby is null ? "" : " [--rooms N [--room-size 8]]")} [--accounts DIR [--new-accounts yes|no] [--backups DIR]] [--status PORT|ADDRESS:PORT]
              {name} accounts --accounts DIR [--ban NAME [--reason TEXT] | --unban NAME | --new-password NAME | --delete NAME]
              {name} backup --accounts DIR --backups DIR
              {name} restore --accounts DIR --from FILE{(runBots is null ? "" : $"\n  {name} bots --key server.key [--connect HOST:7777] [--count 50] [--seconds 30] [--net-loss 0..1] [--net-delay ms]")}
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
            string[]? allowed = args[0] switch
            {
                "keygen" => ["out"],
                "token" => ["key", "account", "hours"],
                "run" when createLobby is not null => ["key", "port", "bind", "max-clients", "ticks", "net-loss", "net-delay", "accounts", "new-accounts", "backups", "status", "rooms", "room-size"],
                "run" => ["key", "port", "bind", "max-clients", "ticks", "net-loss", "net-delay", "accounts", "new-accounts", "backups", "status"],
                "bots" when runBots is not null => ["key", "connect", "count", "seconds", "net-loss", "net-delay"],
                "backup" => ["accounts", "backups"],
                "restore" => ["accounts", "from"],
                "accounts" => ["accounts", "ban", "reason", "unban", "new-password", "delete"],
                _ => null,
            };
            if (allowed is null) return Fail($"unknown command '{args[0]}'\n{usage}");
            foreach (var flag in flags.Keys)
                if (!allowed.Contains(flag)) return Fail($"{args[0]} does not take --{flag}\n{usage}");
            return args[0] switch
            {
                "keygen" => Keygen(flags),
                "token" => Token(flags, protocolId),
                "accounts" => Accounts(flags),
                "backup" => Backup(flags),
                "restore" => Restore(flags),
                "bots" => RunBots(flags, protocolId, tickRate, runBots!),
                _ => RunZone(flags, name, protocolId, tickRate, createZone, createLobby),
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

    private static int Backup(Dictionary<string, string> flags)
    {
        if (!flags.TryGetValue("accounts", out var accounts) || !flags.TryGetValue("backups", out var into)) return Fail("--accounts and --backups are required: the folder to copy, and the one to put the copy in");
        Console.WriteLine(new Backups(accounts, into).Make());
        return 0;
    }

    private static int Restore(Dictionary<string, string> flags)
    {
        if (!flags.TryGetValue("accounts", out var accounts) || !flags.TryGetValue("from", out var file)) return Fail("--accounts and --from are required: where the accounts go, and the backup");
        Backups.Restore(file, accounts);
        Console.WriteLine($"{Directory.GetFiles(accounts, "player-*.json").Length} account(s) are back in {accounts}");
        return 0;
    }

    private static int Accounts(Dictionary<string, string> flags)
    {
        if (!flags.TryGetValue("accounts", out var folder)) return Fail("--accounts is required: the folder that run --accounts uses");
        if (!Directory.Exists(folder)) return Fail($"There is no folder {folder}");
        var asked = flags.Keys.Where(k => k is "ban" or "unban" or "new-password" or "delete").ToArray();
        if (asked.Length > 1) return Fail("One change at a time");
        if (flags.ContainsKey("reason") && asked is not ["ban"]) return Fail("--reason only makes sense with --ban");
        using var accounts = new AccountFolder(folder);
        if (asked.Length == 0)
        {
            var count = 0;
            foreach (var a in accounts.All())
            {
                count++;
                Console.WriteLine($"{a.Name,-LoginRules.MaxName} {a.Id,19}  made {a.Created:yyyy-MM-dd}, last here {a.LastSignIn:yyyy-MM-dd HH:mm} UTC{(a.Banned is null ? "" : $"  BANNED {a.Banned}")}");
            }
            Console.WriteLine($"{count} account(s)");
            return 0;
        }
        var name = flags[asked[0]];
        string? password = null;
        var found = asked[0] switch
        {
            // The remembered sign-ins stay: they open nothing while the ban lasts, and after it they may be a player's only way back.
            "ban" => accounts.Change(name, a => a with { Banned = flags.GetValueOrDefault("reason", "") }),
            "unban" => accounts.Change(name, a => a with { Banned = null }),
            "delete" => Delete(),
            _ => SetPassword(),
        };
        if (!found) return Fail($"There is no account called {name}");
        Console.WriteLine(asked[0] switch
        {
            "ban" => $"{name} is banned. If they are playing now, they can go on until they leave.",
            "unban" => $"{name} can sign in again.",
            "delete" => $"{name} is gone, with everything saved for them. If they are playing now, they can go on until they leave.",
            _ => $"The new password of {name} is {password}. They should change it once they are in.",
        });
        return 0;

        bool Delete()
        {
            if (accounts.Find(name) is not { } account || !accounts.Remove(name)) return false;
            using var players = new PlayerFolder(PlayerFolder.Of(folder));
            players.Delete(account.Id);
            return true;
        }

        bool SetPassword()
        {
            var hash = Passwords.Hash(password = Passwords.Random());
            return accounts.Change(name, a => a with { Password = hash, Sessions = [] });
        }
    }

    private static int RunBots(Dictionary<string, string> flags, ulong protocolId, double tickRate, Func<BotOptions, CancellationToken, BotReport> run)
    {
        var server = flags.GetValueOrDefault("connect", "127.0.0.1:7777");
        var colon = server.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(server.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
            return Fail($"--connect wants HOST:PORT, got '{server}'");
        var (loss, delay) = Link(flags);
        var options = new BotOptions
        {
            Host = server[..colon], Port = port, ProtocolId = protocolId, TokenKey = Key(flags), TickRate = tickRate,
            Count = Get(flags, "count", 50), Seconds = Get(flags, "seconds", 30.0), Loss = loss, DelayMs = delay,
        };
        if (options.Count is < 1 or > 4000) return Fail("--count must be 1 to 4000");
        if (!(options.Seconds is > 0 and <= 86400)) return Fail("--seconds must be more than 0, and at most a day");
        using var cancel = new CancellationTokenSource();
        using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; cancel.Cancel(); });
        Console.WriteLine($"{options.Count} bots on {server} for {options.Seconds:0.#} seconds, after they are all in");
        // A line for every bot that comes and goes, or doesn't care for a message, helps nobody.
        Log.MinLevel = LogLevel.Error;
        var report = run(options, cancel.Token);
        Console.WriteLine(report);
        Console.WriteLine(report.Good ? "GOOD: the server kept up" : "NOT GOOD: the server did not keep up, or turned some away");
        return report.Good ? 0 : 1;
    }

    private static (double Loss, int Delay) Link(Dictionary<string, string> flags)
    {
        var loss = Get(flags, "net-loss", 0.0);
        var delay = Get(flags, "net-delay", 0);
        if (!(loss is >= 0 and <= 1)) throw new ArgumentException("--net-loss must be a fraction from 0 to 1");
        if (delay is < 0 or > 10_000) throw new ArgumentException("--net-delay must be 0 to 10000 ms");
        return (loss, delay);
    }


    private static int RunZone(Dictionary<string, string> flags, string name, ulong protocolId, double tickRate, Func<NetServerOptions, IZoneHost> createZone,
        Func<NetServerOptions, LobbyOptions, IZoneHost>? createLobby)
    {
        var (loss, delay) = Link(flags);
        var options = new NetServerOptions
        {
            Port = Get(flags, "port", 7777),
            BindAddress = flags.GetValueOrDefault("bind", "0.0.0.0"),
            MaxClients = Get(flags, "max-clients", 100),
            ProtocolId = protocolId,
            TokenKey = Key(flags),
            TickRate = tickRate,
            Conditioner = loss > 0 || delay > 0 ? new LinkConditioner(loss, delay) : null,
            OneSessionPerAccount = flags.ContainsKey("accounts"),
        };
        if (options.Port is < 0 or > 65535) return Fail("--port must be 0 to 65535");
        var maxTicks = Get(flags, "ticks", 0L);
        if (maxTicks < 0) return Fail("--ticks must be 0 (run until stopped) or more");
        if (options.MaxClients is < 1 or > 4000) return Fail("--max-clients must be 1 to 4000");

        LobbyOptions? lobby = null;
        if (flags.ContainsKey("rooms"))
        {
            lobby = new LobbyOptions { MaxRooms = Get(flags, "rooms", 0), RoomSize = Get(flags, "room-size", 8) };
            if (lobby.MaxRooms is < 1 or > 1000) return Fail("--rooms must be 1 to 1000");
            if (lobby.RoomSize is < 1 or > 100) return Fail("--room-size must be 1 to 100");
        }
        else if (flags.ContainsKey("room-size")) return Fail("--room-size only makes sense with --rooms");

        if (flags.TryGetValue("new-accounts", out var open) && (open is not ("yes" or "no") || !flags.ContainsKey("accounts")))
            return Fail("--new-accounts is yes or no, and only makes sense with --accounts");
        IPEndPoint? statusAt = null;
        if (flags.TryGetValue("status", out var at))
        {
            if (int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var statusPort) && statusPort is >= 1 and <= 65535) statusAt = new IPEndPoint(IPAddress.Loopback, statusPort);
            else if (!at.Contains(':') || !IPEndPoint.TryParse(at, out statusAt) || statusAt.Port == 0) return Fail($"--status wants a port, or ADDRESS:PORT, got '{at}'");
        }
        if (flags.ContainsKey("backups") && !flags.ContainsKey("accounts")) return Fail("--backups only makes sense with --accounts");
        if (flags.ContainsKey("accounts") && options.Port == 0) return Fail("--accounts needs a --port of its own, not 0");

        using var zone = lobby is null ? createZone(options) : createLobby!(options, lobby);
        using var cancel = new CancellationTokenSource();
        // Ctrl+C, and SIGTERM from systemd or docker: stop the loop so clients are told the server is going.
        // Declared after the token source, so they are unregistered before it is disposed.
        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            cancel.Cancel();
        }
        using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);

        using var accounts = flags.TryGetValue("accounts", out var folder) ? new AccountFolder(folder) : null;
        using var login = accounts is null ? null : new LoginServer(accounts, LoginServer.LoadCertificate(Path.Combine(folder!, "login.pfx")), new LoginOptions
        {
            Port = options.Port,
            BindAddress = options.BindAddress,
            ProtocolId = protocolId,
            TokenKey = options.TokenKey,
            NewAccounts = open != "no",
        });
        if (login is not null)
        {
            zone.RememberPlayers(new PlayerFolder(PlayerFolder.Of(folder!)));
            login.Deleted += zone.Forget;
            zone.Net.NameOf = login.NameOf;
        }
        try { login?.Start(); }
        catch (InvalidOperationException ex) { return Fail(ex.Message); }
        if (login is not null) Log.Info($"Players sign in on TCP {login.Port}. The address for the game: <this server>:{login.Port}#{login.Code}");

        using var backups = flags.TryGetValue("backups", out var into) ? new Backups(folder!, into).EveryDay() : null;

        // Looks at the server every second, for its page and for the line in the log.
        var board = new StatusBoard(zone, name, options.MaxClients, tickRate, login is null ? null : login.NameOf);
        using var page = statusAt is null ? null : new StatusServer(board, statusAt);
        try { page?.Start(); }
        catch (InvalidOperationException ex) { return Fail(ex.Message); }
        if (page is not null) Log.Info($"How the server is doing: http://{page.EndPoint}{(IPAddress.IsLoopback(page.EndPoint.Address) ? "" : " (anyone who can reach that address can see it)")}");
        Log.Written += OnLog;
        void OnLog(LogLevel level, string message) { if (level == LogLevel.Error) board.Error(message); }

        var report = Stopwatch.StartNew();
        HeadlessStats stats;
        try
        {
            stats = zone.Run(new HeadlessOptions { TickRate = tickRate, MaxTicks = maxTicks, OnDropped = board.Dropped }, _ =>
            {
                board.Update();
                if (report.Elapsed.TotalSeconds < 10) return;
                report.Restart();
                var now = board.Now;
                Log.Info($"{zone.Status}, tick {now.TickMs:F1} ms (slowest {board.SlowestTick(10):F1}), out {now.OutKB:F1} KB/s, in {now.InKB:F1} KB/s");
            }, cancel.Token);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(ex.Message);
        }
        finally { Log.Written -= OnLog; }
        Log.Info($"Stopped after {stats.Ticks} ticks: avg {stats.AverageTickMs:F2} ms, slowest {stats.SlowestTickMs:F2} ms, {stats.DroppedTicks} dropped");
        return 0;
    }
}
