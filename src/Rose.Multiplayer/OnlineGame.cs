using Rose.Net;
using Rose.Scenes;
using Rose.Serialization;
using Rose.Server;
using Rose.Sim;

namespace Rose.Multiplayer;

/// <summary>A project made in Rose Editor, as its server and its players' programs see it.</summary>
public sealed class OnlineGame
{
    /// <summary>The server's ticks in a second. Each is two steps of <see cref="Behaviour.FixedUpdate"/>.</summary>
    public const int TickRate = 30;
    internal const int StepsPerTick = 2;
    internal const float StepSeconds = 1f / (TickRate * StepsPerTick);

    private readonly string _folder;
    private readonly GameProject _project;
    private readonly Lazy<uint> _content;

    /// <summary>What tells one build of a project's scripts from another: the editor names it by what the scripts say.</summary>
    internal static uint MarkOf(System.Reflection.Assembly? scripts) => scripts?.GetName().Name is { } name ? StableHash.Fnv1a32(name) : 0;

    /// <param name="folder">Holds Scenes and Prefabs.</param>
    /// <param name="scripts">What tells one build of the scripts from another. Server and players need the same.</param>
    public OnlineGame(string folder, GameProject project, uint scripts)
    {
        (_folder, _project) = (folder, project);
        FirstScene = project.OnlineScene.Length > 0 ? project.OnlineScene : project.StartScene;
        _content = new(() => Hash(folder, project, scripts)); // the editor makes one before the folder is up to date
        // Only builds of the same game meet: tokens are for this number.
        ProtocolId = 0x524F5345_00000000UL | StableHash.Fnv1a32(project.Name);
    }

    public ulong ProtocolId { get; }
    public string Name => _project.Name;
    internal IReadOnlyList<Control> Controls => _project.Controls;
    internal SightOptions? Sight => _project.Sight > 0 ? new SightOptions { Near = _project.Sight * 0.6f, Far = _project.Sight } : null;
    /// <summary>What a server begins in.</summary>
    internal string FirstScene { get; init; }
    /// <summary>Where a player comes to who leaves the server.</summary>
    internal string StartScene => _project.StartScene;

    /// <summary>Everything a server and a player have to agree on. One with other scenes, prefabs or scripts is refused at the door.</summary>
    internal ReplicationSchema Schema()
    {
        var schema = new ReplicationSchema().Register<SceneState>().Register<PlayerState>().Register<ThingState>().Register<PlaceState>();
        Pieces.Register(schema);
        return schema.RequireContent(_content.Value);
    }

    internal static RpcSchema Messages() => LobbyMessages.Register(new RpcSchema().Register<Asked>().Register<Told>());

    /// <summary>How many rooms a server has, for a game that has any, if nobody says otherwise.</summary>
    internal const int MostRooms = 100;
    internal int RoomSize => _project.RoomSize;

    /// <summary>A server with rooms. In each a scene of its own runs.</summary>
    /// <param name="data">The project's built content.</param>
    public IZoneHost CreateLobby(NetServerOptions options, LobbyOptions lobby, Data.DataStore data) => new LobbyServer<SceneInput>(() => new SceneZone(this, data), Schema(), Messages(), options, lobby);

    /// <summary>A server where everybody plays together.</summary>
    /// <param name="data">The project's built content.</param>
    public IZoneHost CreateServer(NetServerOptions options, Data.DataStore data) => NewServer(options, data);

    internal ZoneServer<SceneInput> NewServer(NetServerOptions options, Data.DataStore data) => NewServer(options, new SceneZone(this, data));
    internal ZoneServer<SceneInput> NewServer(NetServerOptions options, SceneZone zone) => new(zone, Schema(), Messages(), options);

    internal Scene Open(SceneHost host, string name) => SceneFile.Load(GameProject.ScenePath(Path.Combine(_folder, "Scenes"), name), host);

    internal SceneHost HostWithoutWindow(Data.DataStore data)
    {
        var host = new SceneHost(data, new Input());
        host.Prefabs.Folder = Path.Combine(_folder, "Prefabs");
        host.Controls.Define(_project.Controls);
        return host;
    }

    /// <summary>The name of the prefab with this hash, or null.</summary>
    internal string? PrefabOf(uint hash)
    {
        var folder = Path.Combine(_folder, "Prefabs");
        return !Directory.Exists(folder) ? null : Directory.EnumerateFiles(folder, "*" + Prefabs.Extension).Select(Path.GetFileNameWithoutExtension).FirstOrDefault(n => StableHash.Fnv1a32(n) == hash);
    }

    private static uint Hash(string folder, GameProject project, uint scripts)
    {
        var hash = StableHash.Combine(scripts, 1);
        foreach (var c in project.Controls) hash = StableHash.Fnv1a32(c.Name, hash);
        foreach (var part in new[] { "Scenes", "Prefabs" })
        {
            var from = Path.Combine(folder, part);
            if (!Directory.Exists(from)) continue;
            foreach (var file in Directory.EnumerateFiles(from).Order(StringComparer.Ordinal))
                hash = StableHash.Fnv1a32(File.ReadAllText(file).ReplaceLineEndings("\n"), StableHash.Fnv1a32(Path.GetFileName(file), hash));
        }
        return hash;
    }
}
