using System.Reflection;
using Rose.Multiplayer;
using Rose.Net;
using Rose.Scenes;
using SDL3;

namespace Rose.Editor;

/// <summary>
/// What is beside a game that is tried out: its way online, a server of its own on this computer from the moment somebody needs
/// one, and the windows of other players. All of it ends when playing does.
/// </summary>
internal sealed class Trial : IDisposable
{
    public const int MostPlayers = 4;

    private readonly EditorProject _project;
    private readonly byte[]? _scripts;
    private readonly string _playerFolder, _engineContent;
    private readonly (string Name, string Text)? _scene;
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly OnlineGame _game;
    private readonly ConnectTokenAuthority _authority;
    private readonly OnlineConnection _connection;
    private readonly Lock _gate = new();
    private readonly List<Helper> _helpers = new();
    private Task<int>? _port;
    private Helper? _server;
    private bool _over;

    /// <param name="playerFolder">Has the program that exported games use.</param>
    /// <param name="scene">The open one, as it is on the screen.</param>
    public Trial(EditorProject project, Assembly? assembly, byte[]? scripts, SceneHost host, string playerFolder, string engineContent, (string Name, string Text)? scene)
    {
        (_project, _scripts, _playerFolder, _engineContent, _scene) = (project, scripts, playerFolder, engineContent, scene);
        ServerScene = project.Info.OnlineScene.Length > 0 ? project.Info.OnlineScene : project.Info.StartScene;
        _game = new OnlineGame(project.TrialFolder, project.Info, OnlineGame.MarkOf(assembly));
        _authority = new ConnectTokenAuthority(_key, _game.ProtocolId);
        _connection = new OnlineConnection(_game, host, Ask);
    }

    public IConnection Connection => _connection;
    private string ServerScene { get; set; }

    /// <summary>Everybody goes straight to the server.</summary>
    /// <param name="scene">What it begins in, if not what the project says.</param>
    /// <param name="editor">The editor's window: the others open on the same screen.</param>
    public void Begin(int players, string? scene, nint editor)
    {
        if (scene is not null) ServerScene = scene;
        _connection.Join("", "");
        var screen = SDL.GetDisplayUsableBounds(SDL.GetDisplayForWindow(editor), out var bounds) ? bounds : new SDL.Rect { W = 1280, H = 720 };
        var (width, height) = (_project.Info.Width, _project.Info.Height);
        var scale = MathF.Min(1, MathF.Min(screen.W * 0.36f / width, screen.H * 0.36f / height));
        (width, height) = ((int)(width * scale), (int)(height * scale));
        _ = Open();

        async Task Open()
        {
            try
            {
                var port = await Server().ConfigureAwait(false);
                for (var n = 2; n <= players; n++)
                {
                    // Bottom right, top right, bottom left: over the editor's panels more than over its scene.
                    var x = n == 4 ? screen.X + 12 : screen.X + screen.W - width - 12;
                    var y = n == 3 ? screen.Y + 60 : screen.Y + screen.H - height - 12;
                    Start($"Player {n}", port, "--size", $"{width}x{height}", "--beside", $"{x},{y}", "--no-sound");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { } // the way there has told already
        }
    }

    private async Task<Way> Ask(string name, string password)
    {
        try
        {
            var port = await Server().ConfigureAwait(false);
            var account = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
            if (name.Length > 0) _server!.Name(account, name);
            return new Way("127.0.0.1", port, _authority.Issue(account, TimeSpan.FromMinutes(5)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!_over) Log.Error($"The server did not start: {ex.Message}");
            return new Way("", 0, null, "The server did not start");
        }
    }

    /// <summary>The port of the server, which starts if there is none.</summary>
    private Task<int> Server()
    {
        lock (_gate) return _port ??= Task.Run(async () =>
        {
            _project.Exporter.WriteTrial(_scripts, _engineContent, _scene, ServerScene);
            _server = Start(Helper.Server, 0) ?? throw new IOException("playing has ended");
            return await _server.Port.ConfigureAwait(false);
        });
    }

    private Helper? Start(string name, int port, params string[] arguments)
    {
        var program = GameExporter.PlayerProgram(_playerFolder);
        lock (_gate)
        {
            if (_over) return null;
            var helper = new Helper(program, _project.TrialFolder, name, port, _key, arguments, Log.Write);
            _helpers.Add(helper);
            return helper;
        }
    }

    public void Dispose()
    {
        lock (_gate) _over = true;
        _connection.Dispose();
        // The players first, or they would say that the server is gone.
        foreach (var h in _helpers.AsEnumerable().Reverse()) h.Dispose();
        // It may be in the middle of writing the files that the next one writes.
        try { _port?.Wait(); }
        catch (AggregateException) { }
        _authority.Dispose();
    }
}
