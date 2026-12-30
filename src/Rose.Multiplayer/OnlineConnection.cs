using System.Text.Json;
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

    public ConnectionState State => _client is { IsIn: true } ? ConnectionState.Online : _asked is not null || _client is not null ? ConnectionState.Connecting : ConnectionState.Offline;
    public string Problem { get; private set; } = "";
    /// <summary>For tests: the zone's port, where that is not the one that the way names.</summary>
    internal int? Port { get; set; }
    /// <summary>What it is connected with, while it is.</summary>
    public SceneClient? Client => _client;

    public void Join(string name, string password)
    {
        if (State != ConnectionState.Offline) return;
        Problem = "";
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
        if (_client.Net.State == NetClientState.Disconnected)
            End(play, _client.Net.Refusal != NetRefusal.None ? _client.Net.DisconnectReason : _client.IsIn ? "The connection to the server was lost" : "Can't reach the server");
    }

    public void Update(ScenePlayer play, float seconds)
    {
        if (_client is null) play.UpdateHere(seconds);
        else _client.Update(seconds);
    }

    private void Connect(ScenePlayer play, Way way)
    {
        _client = new SceneClient(game, host, play);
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

    // ---- accounts ----

    /// <summary>
    /// The way to a server with accounts. Players need not know that they have one: the first time it is made for them, and what
    /// signs them in again is kept on their computer.
    /// </summary>
    /// <param name="memory">The file to keep it in, or null to forget it.</param>
    public static Func<string, string, Task<Way>> WithAccounts(OnlineGame game, ServerAddress address, string? memory) => async (name, password) =>
    {
        var client = new LoginClient(address, game.ProtocolId);
        LoginAnswer answer;
        if (password.Length > 0)
        {
            answer = await client.SignInAsync(name, password).ConfigureAwait(false);
            if (answer.Result == LoginResult.WrongNameOrPassword && await client.CreateAccountAsync(name, password).ConfigureAwait(false) is { Result: not LoginResult.NameTaken } made) answer = made;
        }
        else
        {
            answer = Remembered(memory, address) is { } session ? await client.ResumeAsync(session).ConfigureAwait(false) : new LoginAnswer(LoginResult.SessionEnded);
            if (answer.Result == LoginResult.SessionEnded)
            {
                var called = name.Length > 0 ? name : $"Guest-{Random.Shared.Next(100000, 1000000)}";
                answer = await client.CreateAccountAsync(called, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))).ConfigureAwait(false);
            }
        }
        if (!answer.Ok || answer.Token is null) return new Way("", 0, null, answer.Text);
        if (memory is not null && answer.Session is { } next) Remember(memory, address, next);
        return new Way(address.Host, address.Port, answer.Token);
    };

    private static string? Remembered(string? memory, ServerAddress address)
    {
        if (memory is null || !File.Exists(memory)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(memory));
            return doc.RootElement.TryGetProperty(address.Code, out var session) ? session.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    private static void Remember(string memory, ServerAddress address, string session)
    {
        try
        {
            using var file = new FileStream(memory + ".new", FileMode.Create);
            using (var w = new Utf8JsonWriter(file))
            {
                // One server: a game that moves to another one starts anew there.
                w.WriteStartObject();
                w.WriteString(address.Code, session);
                w.WriteEndObject();
            }
            file.Close();
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(memory + ".new", UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(memory + ".new", memory, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"The next time the player is a new one, because this cannot be kept: {ex.Message}"); }
    }

    /// <summary>For a server without accounts, as when a game is tried out: a token that is there already.</summary>
    public static Func<string, string, Task<Way>> WithToken(string host, int port, Func<ConnectToken> token) => (_, _) => Task.FromResult(new Way(host, port, token()));
}
