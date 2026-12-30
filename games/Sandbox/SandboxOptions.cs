using System.Globalization;

namespace Sandbox;

/// <summary>
/// The Sandbox's own command-line flags, read under either host (dev or release):
/// <code>
/// (none)                       listen mode on this machine only: host the zone in-process and join it
/// --listen PORT                listen mode open to others on UDP PORT (others join with --connect)
/// --connect HOST:PORT          join a dedicated server (sandbox-server run) or a listen host
/// --connect HOST:PORT#CODE     the same with the server's code, for one that has accounts: with --sign-in or --new-account
/// --sign-in NAME               sign in there. The password comes from ROSE_PASSWORD, or is asked for in the terminal
/// --new-account NAME           make an account there first, then sign in with it
/// --token TOKEN                the connect token to join with (sandbox-server token --key ...)
/// --key FILE                   the server's secret key: a listen host uses it, a client mints its own token (dev only)
/// --create-room                open a private room on that server (it must run with --rooms); the code is in the window title
/// --open-room                  the same, but anybody on the server can find it and join
/// --any-room                   join an open room with whoever is there, or open one if there is none
/// --room CODE                  join a friend's room by its code
/// --name NAME                  what the others in the room see you as
/// --net-loss 0..1              drop this fraction of outgoing unreliable packets (testing)
/// --net-delay MS               delay outgoing unreliable packets (testing)
/// --bot                        walk in circles and wave on its own (testing, load)
/// --show-paths                 draw where the wandering creatures are headed (listen mode only)
/// --headless [--ticks N] [--unpaced]   release build only: the 1,000-entity replication benchmark, no window
/// </code>
/// </summary>
public sealed record SandboxOptions
{
    public string? ConnectHost { get; init; }
    public int ConnectPort { get; init; }
    public int? ListenPort { get; init; }
    public string? Token { get; init; }
    /// <summary>The server's address with its code, if one was given.</summary>
    public Rose.Net.ServerAddress? Login { get; init; }
    public string? Account { get; init; }
    public bool NewAccount { get; init; }
    public string? KeyFile { get; init; }
    public bool CreateRoom { get; init; }
    public bool OpenRoom { get; init; }
    public bool AnyRoom { get; init; }
    public Rose.Net.RoomCode? Room { get; init; }
    public bool WantsRoom => CreateRoom || OpenRoom || AnyRoom || Room is not null;
    public string? Name { get; init; }
    public double Loss { get; init; }
    public int DelayMs { get; init; }
    public bool Headless { get; init; }
    public long Ticks { get; init; }
    public bool Unpaced { get; init; }
    public bool Bot { get; init; }
    public bool ShowPaths { get; init; }

    public bool IsClientOnly => ConnectHost is not null;

    /// <summary>Unknown flags are left for the engine. Throws <see cref="ArgumentException"/> on a bad value.</summary>
    public static SandboxOptions Parse(IReadOnlyList<string> args)
    {
        var o = new SandboxOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var flag = args[i];
            string Value() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{flag} needs a value");
            switch (flag)
            {
                case "--connect":
                    var target = Value();
                    if (target.Contains('#'))
                    {
                        if (!Rose.Net.ServerAddress.TryParse(target, out var login)) throw new ArgumentException($"--connect wants HOST:PORT#CODE as the server printed it, got '{target}'");
                        o = o with { ConnectHost = login.Host, ConnectPort = login.Port, Login = login };
                        break;
                    }
                    var colon = target.LastIndexOf(':');
                    if (colon <= 0 || !int.TryParse(target.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                        throw new ArgumentException($"--connect wants HOST:PORT, got '{target}'");
                    o = o with { ConnectHost = target[..colon].Trim('[', ']'), ConnectPort = port };
                    break;
                case "--listen":
                    var v = Value();
                    if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var lp) || lp is < 1 or > 65535)
                        throw new ArgumentException($"--listen wants a port from 1 to 65535, got '{v}'");
                    o = o with { ListenPort = lp };
                    break;
                case "--sign-in": o = o with { Account = Value() }; break;
                case "--new-account": o = o with { Account = Value(), NewAccount = true }; break;
                case "--token": o = o with { Token = Value() }; break;
                case "--key": o = o with { KeyFile = Value() }; break;
                case "--create-room": o = o with { CreateRoom = true }; break;
                case "--open-room": o = o with { OpenRoom = true }; break;
                case "--any-room": o = o with { AnyRoom = true }; break;
                case "--room":
                    var r = Value();
                    if (!Rose.Net.RoomCode.TryParse(r, out var code)) throw new ArgumentException($"--room wants a 5-character room code, got '{r}'");
                    o = o with { Room = code };
                    break;
                case "--name": o = o with { Name = Value() }; break;
                case "--net-loss":
                    var l = Value();
                    if (!double.TryParse(l, NumberStyles.Float, CultureInfo.InvariantCulture, out var loss) || loss is < 0 or > 1)
                        throw new ArgumentException($"--net-loss wants a fraction from 0 to 1, got '{l}'");
                    o = o with { Loss = loss };
                    break;
                case "--net-delay":
                    var d = Value();
                    if (!int.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out var delay) || delay > 10_000)
                        throw new ArgumentException($"--net-delay wants milliseconds from 0 to 10000, got '{d}'");
                    o = o with { DelayMs = delay };
                    break;
                case "--headless": o = o with { Headless = true }; break;
                case "--unpaced": o = o with { Unpaced = true }; break;
                case "--bot": o = o with { Bot = true }; break;
                case "--show-paths": o = o with { ShowPaths = true }; break;
                case "--ticks":
                    var t = Value();
                    if (!long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
                        throw new ArgumentException($"--ticks wants a whole number, got '{t}'");
                    o = o with { Ticks = ticks };
                    break;
            }
        }
        if (o.ConnectHost is not null && o.ListenPort is not null) throw new ArgumentException("Use --connect or --listen, not both");
        if (o.Account is not null && o.Login is null) throw new ArgumentException("--sign-in and --new-account need --connect HOST:PORT#CODE, as the server printed it");
        if (o.ConnectHost is not null && o.Account is null && o.Token is null && o.KeyFile is null) throw new ArgumentException("--connect needs --sign-in, --token or --key");
        if (o.ConnectHost is null && o.Token is not null) throw new ArgumentException("--token only makes sense with --connect");
        if ((o.CreateRoom ? 1 : 0) + (o.OpenRoom ? 1 : 0) + (o.AnyRoom ? 1 : 0) + (o.Room is null ? 0 : 1) > 1) throw new ArgumentException("Use one of --create-room, --open-room, --any-room and --room");
        if (o.ConnectHost is null && o.WantsRoom) throw new ArgumentException("--create-room, --open-room, --any-room and --room need --connect to a server running with --rooms");
        return o;
    }
}
