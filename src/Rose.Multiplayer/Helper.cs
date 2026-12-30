using System.Diagnostics;
using System.Globalization;
using System.Text;
using Rose.Data;
using Rose.Net;
using Rose.Scenes;

namespace Rose.Multiplayer;

/// <summary>
/// A program beside the editor while a game is tried out with several players: the server, or the window of another player.
/// They talk through its input and output. The first line that it reads holds the server's port and key; what it logs comes
/// out with the level before it. It ends when its input does, so none is left over, not even when the editor crashes.
/// </summary>
internal sealed class Helper : IDisposable
{
    public const string Server = "Server";
    private const char Tells = '@';

    private readonly Process _process;
    private readonly TaskCompletionSource<int> _port = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="program">RosePlayer.</param>
    /// <param name="folder">What the export puts into Game.</param>
    /// <param name="name">What it is called in the log.</param>
    /// <param name="port">Of the server. For the server itself 0: it takes one that is free.</param>
    public Helper(string program, string folder, string name, int port, ReadOnlySpan<byte> key, IEnumerable<string> arguments, Action<LogLevel, string> log)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var a in (string[])["--game", folder, "--helper", name, .. arguments]) start.ArgumentList.Add(a);
        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) => Heard(e.Data);
        // Not from the game's log: some library's, or the runtime itself when all is lost.
        _process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } text) log(LogLevel.Warn, $"{name}: {text}"); };
        _process.Exited += (_, _) => _port.TrySetException(new IOException($"{name} ended before it was ready"));
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        Tell($"{port} {Convert.ToBase64String(key)}");

        void Heard(string? line)
        {
            if (line is not [Tells, var kind, ..]) return;
            var text = line[2..].Replace("\\n", "\n", StringComparison.Ordinal);
            if (kind == 'P') _port.TrySetResult(int.Parse(text, CultureInfo.InvariantCulture));
            else log((LogLevel)(kind - '0'), $"{name}: {text}");
        }
    }

    /// <summary>The server's port, once it runs.</summary>
    public Task<int> Port => _port.Task;

    /// <summary>Tells the server what a player calls themselves, before they come.</summary>
    public void Name(ulong account, string name) => Tell(string.Create(CultureInfo.InvariantCulture, $"{account} {name.ReplaceLineEndings(" ")}"));

    private void Tell(string line)
    {
        try
        {
            _process.StandardInput.WriteLine(line);
            _process.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { } // it has ended
    }

    public void Dispose()
    {
        try { _process.StandardInput.Close(); }
        catch (IOException) { }
        try { if (!_process.WaitForExit(2000)) _process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
        _port.TrySetException(new IOException("playing has ended"));
    }

    // ---- in the other program ----

    /// <summary>What the editor asked of this program.</summary>
    internal sealed class Order(int port, byte[] key)
    {
        internal readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string> Names = new();

        public int Serve(OnlineGame game, string folder)
        {
            var options = new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", MaxClients = 16, ProtocolId = game.ProtocolId, TokenKey = key, TickRate = OnlineGame.TickRate };
            var data = new DataStore(Path.Combine(folder, "Content"));
            using var zone = game.RoomSize > 0 ? game.CreateLobby(options, new Server.LobbyOptions { RoomSize = game.RoomSize }, data) : game.CreateServer(options, data);
            zone.Net.NameOf = account => Names.GetValueOrDefault(account);
            var told = false;
            zone.Run(new Sim.HeadlessOptions { TickRate = OnlineGame.TickRate }, _ =>
            {
                if (!told) Say('P', zone.Net.Port.ToString(CultureInfo.InvariantCulture));
                told = true;
            });
            return 0;
        }

        /// <summary>Goes straight to the server: the game is in the middle of being tried out.</summary>
        public IDisposable Join(OnlineGame game, SceneHost host)
        {
            var authority = new ConnectTokenAuthority(key, game.ProtocolId);
            var connection = new OnlineConnection(game, host, OnlineConnection.WithToken("127.0.0.1", port, () => authority.Issue((ulong)Random.Shared.NextInt64(1, long.MaxValue), TimeSpan.FromMinutes(5))));
            connection.Join("", "");
            return connection;
        }
    }

    private static StreamWriter? _out;

    private static void Say(char kind, string text)
    {
        lock (_out!) _out.WriteLine($"{Tells}{kind}{text.ReplaceLineEndings("\\n")}");
    }

    /// <summary>Become a helper: the log goes to the editor from now on, and the program ends when the editor is done with it.</summary>
    internal static Order Listen()
    {
        _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Log.Sink = (level, text) =>
        {
            try { Say((char)('0' + (int)level), text); }
            catch (IOException) { } // nobody listens any more: it ends in a moment
        };
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        if (input.ReadLine()?.Split(' ') is not [var port, var key]) throw new InvalidDataException("--helper is for Rose Editor to use");
        var order = new Order(int.Parse(port, CultureInfo.InvariantCulture), Convert.FromBase64String(key));
        new Thread(() =>
        {
            while (input.ReadLine() is { } line)
                if (line.IndexOf(' ') is > 0 and var space && ulong.TryParse(line.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var account))
                    order.Names[account] = line[(space + 1)..];
            // At once: there is nothing to keep, and the window's own thread may be anywhere.
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true, Name = "editor" }.Start();
        return order;
    }
}
