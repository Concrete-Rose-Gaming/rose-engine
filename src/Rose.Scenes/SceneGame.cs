namespace Rose.Scenes;

/// <summary>A whole project as a game: opens its first scene and plays. The player that exported games use runs this.</summary>
/// <param name="folder">Holds project.rose, Scenes and the project's built content in Content.</param>
public sealed class SceneGame(string folder, GameProject project) : IGame
{
    private GameContext? _context;
    private SceneHost? _host;
    private ScenePlayer? _player;
    private PlayerSettings? _settings;

    public void Init(GameContext context)
    {
        context.Assets.Mount(Path.Combine(folder, "Content"));
        _context = context;
        _host = new SceneHost(context) { Quit = context.Quit };
        _host.Prefabs.Folder = Path.Combine(folder, "Prefabs");
        _host.Controls.Define(project.Controls);
        if (Saves.PlayerFolder(project.Name) is { } own)
        {
            _host.Saves.Folder = Path.Combine(own, "Saves");
            _settings = new PlayerSettings(Path.Combine(own, "settings.json"), _host);
        }
        _player = new ScenePlayer(Open(project.StartScene), Open);
    }

    private Scene Open(string name) => SceneFile.Load(GameProject.ScenePath(Path.Combine(folder, "Scenes"), name), _host!);

    public void FixedUpdate(in Time time) => _player!.FixedUpdate(time.Fixed);
    public void Update(in Time time)
    {
        _player!.Update(time.Delta);
        _settings?.Update();
        // A game without a pause menu still has a quick way out.
        _context!.EscapeQuits = !_player.Scene.Menus.TakesEscape;
    }

    public void Render(in Time time, Render.Renderer renderer) => _player!.Draw();
    public void Shutdown()
    {
        _settings?.Flush();
        _host?.Dispose();
    }
}
