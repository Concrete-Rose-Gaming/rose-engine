namespace Rose.Scenes;

/// <summary>A whole project as a game: opens its first scene and plays. The player that exported games use runs this.</summary>
/// <param name="folder">Holds project.rose, Scenes and the project's built content in Content.</param>
/// <param name="connect">Makes the way to the game's server, if it has one.</param>
/// <param name="project">The settings of the project.</param>
public sealed class SceneGame(string folder, GameProject project, Func<SceneHost, IDisposable?>? connect = null) : IGame
{
    /// <summary>Where the player's saved games and settings are. Null for nowhere.</summary>
    public string? OwnFolder { get; init; } = Saves.PlayerFolder(project.Name);

    private GameContext? _context;
    private SceneHost? _host;
    private ScenePlayer? _player;
    private PlayerSettings? _settings;

    /// <summary>Open the content and the first scene. The engine calls this.</summary>
    /// <param name="context">The engine's services.</param>
    public void Init(GameContext context)
    {
        context.Assets.Mount(Path.Combine(folder, "Content"));
        _context = context;
        _host = new SceneHost(context) { Quit = context.Quit };
        _host.Prefabs.Folder = Path.Combine(folder, "Prefabs");
        _host.Controls.Define(project.Controls);
        if (OwnFolder is { } own)
        {
            _host.Saves.Folder = Path.Combine(own, "Saves");
            _settings = new PlayerSettings(Path.Combine(own, "settings.json"), _host);
        }
        _host.Connection = connect?.Invoke(_host) as IConnection;
        _player = new ScenePlayer(Open(project.StartScene), Open);
    }

    private Scene Open(string name) => SceneFile.Load(GameProject.ScenePath(Path.Combine(folder, "Scenes"), name), _host!);

    /// <summary>One step of the scene. The engine calls this.</summary>
    /// <param name="time">The time of this step.</param>
    public void FixedUpdate(in Time time) => _player!.FixedUpdate(time.Fixed);
    /// <summary>One frame of the scene. The engine calls this.</summary>
    /// <param name="time">The time of this frame.</param>
    public void Update(in Time time)
    {
        _player!.Update(time.Delta);
        _settings?.Update();
        // A game without a pause menu still has a quick way out.
        _context!.EscapeQuits = !_player.Scene.Menus.TakesEscape;
    }

    /// <summary>Draw the scene. The engine calls this.</summary>
    /// <param name="time">The time of this frame.</param>
    /// <param name="renderer">What to draw with.</param>
    public void Render(in Time time, Render.Renderer renderer) => _player!.Draw();
    /// <summary>Keep the player's settings and close the scene. The engine calls this.</summary>
    public void Shutdown()
    {
        _settings?.Flush();
        (_host?.Connection as IDisposable)?.Dispose();
        _host?.Dispose();
    }
}
