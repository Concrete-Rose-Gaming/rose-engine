using Rose.Net;
using Rose.Scenes;

namespace Rose.Multiplayer;

/// <summary>Where to connect, and with what. Or, without a token, why not.</summary>
internal sealed record Way(string Host, int Port, ConnectToken? Token, string Problem = "");

/// <summary>What <see cref="Scene.GoOnline"/> uses: asks for a token, connects, and lets the server's scene take the place of the game's own until one of the two leaves.</summary>
/// <param name="ask">Finds the way for a player with this name and password. Both can be empty.</param>
internal sealed class OnlineConnection(OnlineGame game, SceneHost host, Func<string, string, Task<Way>> ask) : IConnection, IDisposable
{
    private Task<Way>? _asked;
    private SceneClient? _client;
    private bool _leaves;
    private (string Name, RoomWish Wish, string Code) _wants;

    /// <summary>Knows what the player was called the last time.</summary>
    public Func<string>? NameBefore { get; init; }
    public string LastName => NameBefore?.Invoke() ?? "";

    public ConnectionState State => _client is { IsIn: true } ? ConnectionState.Online : _asked is not null || _client is not null ? ConnectionState.Connecting : ConnectionState.Offline;
    public string Problem { get; private set; } = "";
    /// <summary>For tests: the zone's port, where that is not the one that the way names.</summary>
    internal int? Port { get; set; }
    /// <summary>What it is connected with, while it is.</summary>
    public SceneClient? Client => _client;

    public string Room => _client?.Room ?? "";

    public void Join(string name, string password, RoomWish wish = RoomWish.Any, string code = "")
    {
        if (State != ConnectionState.Offline) return;
        Problem = wish == RoomWish.Code && !RoomCode.TryParse(code, out _) ? LobbyClient.Describe(RoomRefusal.NoSuchRoom) : "";
        if (Problem.Length > 0) return;
        _wants = (name, wish, code);
        _asked = ask(name, password);
    }

    public void Leave() => _leaves = State != ConnectionState.Offline;

    public void FixedUpdate(ScenePlayer play, float seconds)
    {
        if (_leaves) End(play, "");
        if (_asked is { IsCompleted: true } asked)
        {
            _asked = null;
            var way = asked.IsCompletedSuccessfully ? asked.Result : new Way("", 0, null, "Something went wrong on the way to the server");
            if (asked.Exception is { } ex) Log.Error($"Could not go online: {ex.InnerException}");
            if (way.Token is null) Problem = way.Problem;
            else Connect(play, way);
        }
        if (_client is null) { play.StepHere(seconds); return; }
        _client.FixedUpdate(seconds);
        if (_client.Refusal is { } refusal) End(play, refusal);
        else if (_client.Net.State == NetClientState.Disconnected)
            End(play, _client.Net.Refusal != NetRefusal.None ? _client.Net.DisconnectReason : _client.IsIn ? "The connection to the server was lost" : "Can't reach the server");
    }

    public void Update(ScenePlayer play, float seconds)
    {
        if (_client is null) play.UpdateHere(seconds);
        else _client.Update(seconds);
    }

    private void Connect(ScenePlayer play, Way way)
    {
        _client = new SceneClient(game, host, play) { Wants = _wants };
        try { _client.Net.Connect(way.Host, Port ?? way.Port, way.Token!); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            Log.Error($"Could not connect: {ex.Message}");
            End(play, "Can't reach the server");
        }
    }

    private void End(ScenePlayer play, string problem)
    {
        var wasIn = _client is { IsIn: true };
        _leaves = false;
        _asked = null;
        _client?.Dispose();
        _client = null;
        Problem = problem;
        if (wasIn) play.GoAlone(game.StartScene);
    }

    public void Dispose() => _client?.Dispose();

    /// <param name="memory">Where the computer remembers who plays on it, or null for nowhere.</param>
    public static OnlineConnection WithAccounts(OnlineGame game, SceneHost host, ServerAddress address, string? memory)
    {
        var signIn = new SignIn(game, address, memory);
        return new OnlineConnection(game, host, signIn.Ask) { NameBefore = () => signIn.LastName };
    }

    /// <summary>For a server without accounts, as when a game is tried out: a token that is there already.</summary>
    public static Func<string, string, Task<Way>> WithToken(string host, int port, Func<ConnectToken> token) => (_, _) => Task.FromResult(new Way(host, port, token()));
}
