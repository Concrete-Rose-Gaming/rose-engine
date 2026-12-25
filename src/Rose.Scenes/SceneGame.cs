namespace Rose.Scenes;

/// <summary>A whole project as a game: opens its first scene and plays. The player that exported games use runs this.</summary>
/// <param name="folder">Holds project.rose, Scenes and the project's built content in Content.</param>
public sealed class SceneGame(string folder, GameProject project) : IGame
{
    private SceneHost? _host;
    private ScenePlayer? _player;

    public void Init(GameContext context)
    {
        context.Assets.Mount(Path.Combine(folder, "Content"));
        _host = new SceneHost(context.Assets, context.Renderer, context.Input);
        _player = new ScenePlayer(Open(project.StartScene), Open);
    }

    private Scene Open(string name) => SceneFile.Load(GameProject.ScenePath(Path.Combine(folder, "Scenes"), name), _host!);

    public void FixedUpdate(in Time time) => _player!.FixedUpdate(time.Fixed);
    public void Update(in Time time) => _player!.Update(time.Delta);
    public void Render(in Time time, Render.Renderer renderer) => _player!.Draw();
    public void Shutdown() => _host?.Dispose();
}
