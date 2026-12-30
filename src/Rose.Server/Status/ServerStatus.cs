using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Rose.Net;
using Rose.Sim;

namespace Rose.Server;

/// <summary>What a host tells about itself, beside its players.</summary>
/// <param name="Rooms">Null for a server with a single zone.</param>
/// <param name="SavesWaiting">Players whose progress is still to be written.</param>
/// <param name="SavesFailing">The last try to write failed.</param>
public readonly record struct HostNumbers(int Things, int? Rooms, int RoomsPlaying, int SavesWaiting, bool SavesFailing);

public sealed record PlayerStatus
{
    public uint Client { get; init; }
    /// <summary>As text in the JSON: a browser rounds numbers this big.</summary>
    [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
    public ulong Account { get; init; }
    /// <summary>The account's name, if it signed in here since the server started.</summary>
    public string? Name { get; init; }
    public string? Room { get; init; }
    public int RoundTripMs { get; init; }
    public double InKB { get; init; }
    public double OutKB { get; init; }
    /// <summary>Messages dropped because it sent too many.</summary>
    public long Throttled { get; init; }
    public double Minutes { get; init; }
}

/// <summary>How a server is doing: one second of it. KB are per second.</summary>
public sealed record ServerStatus
{
    public string Server { get; init; } = "";
    public DateTimeOffset At { get; init; }
    public double UpSeconds { get; init; }
    public int Players { get; init; }
    public int MaxPlayers { get; init; }
    public int? Rooms { get; init; }
    public int RoomsPlaying { get; init; }
    public int Things { get; init; }
    /// <summary>What a tick may take before the server falls behind.</summary>
    public double TickBudgetMs { get; init; }
    public double TickMs { get; init; }
    public double SlowestTickMs { get; init; }
    public long TicksDropped { get; init; }
    public double InKB { get; init; }
    public double OutKB { get; init; }
    public double MemoryMB { get; init; }
    /// <summary>Of one core.</summary>
    public double CpuPercent { get; init; }
    public long Refused { get; init; }
    public int SavesWaiting { get; init; }
    public bool SavesFailing { get; init; }
    /// <summary>Errors in the log since the server started, and the last of them.</summary>
    public long Errors { get; init; }
    public string? LastError { get; init; }
    public IReadOnlyList<PlayerStatus> Who { get; init; } = [];

    /// <summary>What needs a look, in a few words, or null if all is well.</summary>
    public string? Trouble =>
        SavesFailing ? "what players have can't be saved"
        : SlowestTickMs > TickBudgetMs ? $"a tick took {SlowestTickMs:F0} ms of the {TickBudgetMs:F0} there are"
        : Players >= MaxPlayers ? "the server is full"
        : null;

    /// <summary>For Prometheus and what reads its format.</summary>
    public string ToMetrics()
    {
        var text = new StringBuilder();
        void Add(string name, string type, string help, double value) =>
            text.Append(CultureInfo.InvariantCulture, $"# HELP rose_{name} {help}\n# TYPE rose_{name} {type}\nrose_{name} {value}\n");
        Add("up_seconds", "gauge", "Since the server started", UpSeconds);
        Add("players", "gauge", "Players on the server", Players);
        Add("players_max", "gauge", "Players it takes", MaxPlayers);
        if (Rooms is { } rooms) Add("rooms", "gauge", "Rooms open", rooms);
        Add("things", "gauge", "Networked entities", Things);
        Add("tick_ms", "gauge", "Average tick over the last second", TickMs);
        Add("tick_slowest_ms", "gauge", "Slowest tick of the last second", SlowestTickMs);
        Add("ticks_dropped_total", "counter", "Ticks skipped because the server fell behind", TicksDropped);
        Add("in_kilobytes_per_second", "gauge", "Traffic in", InKB);
        Add("out_kilobytes_per_second", "gauge", "Traffic out", OutKB);
        Add("memory_megabytes", "gauge", "Memory in use", MemoryMB);
        Add("cpu_percent", "gauge", "Of one core", CpuPercent);
        Add("refused_total", "counter", "Connections refused", Refused);
        Add("saves_waiting", "gauge", "Players still to be written", SavesWaiting);
        Add("saves_failing", "gauge", "1 while players can't be saved", SavesFailing ? 1 : 0);
        Add("errors_total", "counter", "Errors in the log", Errors);
        return text.ToString();
    }
}

/// <summary>A point of the last ten minutes, for the page's lines.</summary>
public readonly record struct StatusPoint(long T, int Players, double TickMs, double SlowestTickMs, double InKB, double OutKB);

internal sealed record StatusPage(ServerStatus Now, string? Trouble, IReadOnlyList<StatusPoint> History);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StatusPage))]
internal sealed partial class StatusJson : JsonSerializerContext;

/// <summary>Looks at a host once a second and keeps the last ten minutes. <see cref="Update"/> on the thread that ticks; the rest from any.</summary>
public sealed class StatusBoard(IZoneHost host, string name, int maxPlayers, double tickRate, Func<ulong, string?>? nameOf = null)
{
    private const int Points = 600;

    private readonly Stopwatch _up = Stopwatch.StartNew();
    private readonly Queue<StatusPoint> _history = new();
    private readonly Dictionary<uint, (long In, long Out, long Since)> _players = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private double _last;
    private long _lastIn, _lastOut, _errors, _dropped;
    private TimeSpan _lastCpu;
    private string? _lastError;

    public ServerStatus Now { get; private set; } = new();

    /// <summary>Count an error in the log. From any thread.</summary>
    public void Error(string message)
    {
        Interlocked.Increment(ref _errors);
        _lastError = message;
    }

    /// <summary>For <see cref="HeadlessOptions.OnDropped"/>.</summary>
    public void Dropped(int ticks) => _dropped += ticks;

    /// <summary>After every tick.</summary>
    public void Update()
    {
        var now = _up.Elapsed.TotalSeconds;
        var seconds = now - _last;
        if (seconds < 1) return;
        _last = now;
        var (_, average, slowest) = host.TickTimes.Take();
        var numbers = host.Numbers;
        var (bytesIn, bytesOut) = (host.Net.BytesReceived, host.Net.BytesSent);
        _process.Refresh();
        var cpu = _process.TotalProcessorTime;
        var who = new List<PlayerStatus>(host.Net.Connections.Count);
        foreach (var c in host.Net.Connections)
        {
            var before = _players.TryGetValue(c.ClientId, out var b) ? b : (0, 0, Stopwatch.GetTimestamp());
            _players[c.ClientId] = (c.BytesReceived, c.BytesSent, before.Since);
            who.Add(new PlayerStatus
            {
                Client = c.ClientId, Account = c.AccountId, Name = nameOf?.Invoke(c.AccountId), Room = host.RoomOf(c), RoundTripMs = c.RoundTripMs,
                InKB = (c.BytesReceived - before.In) / seconds / 1024, OutKB = (c.BytesSent - before.Out) / seconds / 1024,
                Throttled = c.Throttled, Minutes = Stopwatch.GetElapsedTime(before.Since).TotalMinutes,
            });
        }
        if (_players.Count > who.Count)
            foreach (var gone in _players.Keys.Except(who.Select(p => p.Client)).ToArray()) _players.Remove(gone);
        var status = new ServerStatus
        {
            Server = name, At = DateTimeOffset.UtcNow, UpSeconds = now, Players = who.Count, MaxPlayers = maxPlayers,
            Rooms = numbers.Rooms, RoomsPlaying = numbers.RoomsPlaying, Things = numbers.Things,
            TickBudgetMs = 1000 / tickRate, TickMs = average, SlowestTickMs = slowest, TicksDropped = _dropped,
            InKB = (bytesIn - _lastIn) / seconds / 1024, OutKB = (bytesOut - _lastOut) / seconds / 1024,
            MemoryMB = _process.WorkingSet64 / 1048576.0, CpuPercent = (cpu - _lastCpu).TotalSeconds / seconds * 100,
            Refused = host.Net.Refused, SavesWaiting = numbers.SavesWaiting, SavesFailing = numbers.SavesFailing,
            Errors = Interlocked.Read(ref _errors), LastError = _lastError, Who = who,
        };
        (_lastIn, _lastOut, _lastCpu) = (bytesIn, bytesOut, cpu);
        lock (_history)
        {
            if (_history.Count == Points) _history.Dequeue();
            _history.Enqueue(new StatusPoint(status.At.ToUnixTimeSeconds(), who.Count, average, slowest, status.InKB, status.OutKB));
            Now = status;
        }
    }

    /// <summary>The slowest tick of the last so many seconds, in ms.</summary>
    public double SlowestTick(int seconds)
    {
        lock (_history) return _history.TakeLast(seconds).Select(p => p.SlowestTickMs).DefaultIfEmpty().Max();
    }

    internal StatusPage Page()
    {
        lock (_history) return new StatusPage(Now, Now.Trouble, _history.ToArray());
    }
}
