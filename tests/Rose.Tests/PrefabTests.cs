using System.Numerics;
using Rose.Data;
using Rose.Editor;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class PrefabTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-prefabs-").FullName;
    private readonly SceneHost _host;
    private readonly Scene _scene;
    private readonly List<string> _warnings = new();

    public PrefabTests()
    {
        using (var stream = File.Create(Path.Combine(_folder, Formats.Manifest.FileName))) new Formats.Manifest().Write(stream);
        _host = new SceneHost(new DataStore(_folder), new Input());
        _host.Prefabs.Folder = _folder;
        _scene = new Scene(_host) { Name = "test" };
        // A ship with a gun, and the gun has a tip.
        var workshop = new Scene(_host) { Name = "workshop" };
        var ship = workshop.Add("Ship");
        (ship.Position, ship.Scale) = (new(500, 500, 0), new(2, 2, 1));
        ship.Add(new TouchLog { Touches = 1 });
        var gun = Hung(workshop, "gun", new(5, 0, 0), ship);
        gun.Add(new TouchLog { Touches = 2 });
        Hung(workshop, "tip", new(1, 0, 0), gun);
        Save("Ship", ship);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Save(string name, SceneObject root)
    {
        File.WriteAllText(Path.Combine(_folder, name + Prefabs.Extension), SceneFile.WritePrefab(root));
        _host.Prefabs.Forget();
    }

    private static SceneObject Hung(Scene scene, string name, Vector3 at, SceneObject on)
    {
        var o = scene.Add(name);
        o.SetParent(on, stay: false);
        o.Position = at;
        return o;
    }

    private Scene Again(Scene scene) => SceneFile.Read(SceneFile.Write(scene), _host, "test", _warnings.Add);

    [Fact]
    public void AScriptPutsOneInByName()
    {
        var ship = _scene.Spawn("Ship", new Vector2(10, 20));
        Assert.Equal(new(10, 20, 0), ship.Position);
        Assert.Equal(new(2, 2, 1), ship.Scale);
        Assert.Equal(1, ship.Get<TouchLog>()!.Touches);
        Assert.Equal(["gun", "tip"], ship.Descendants.Select(o => o.Name));
        Assert.Equal(new(20, 20, 0), _scene.Find("gun")!.WorldPosition);
        Assert.NotSame(ship.Get<TouchLog>(), _scene.Spawn("Ship", Vector2.Zero).Get<TouchLog>());
        Assert.Throws<FileNotFoundException>(() => _scene.Spawn("Nothing", Vector2.Zero));
        Assert.Throws<InvalidDataException>(() => _scene.Spawn("../Ship", Vector2.Zero));
        ship.Destroy();
        _scene.Sweep();
        Assert.Equal(3, _scene.Objects.Count);
    }

    [Fact]
    public void ASceneKeepsOnlyItsNameAndPlaceSoAChangeReachesEveryUse()
    {
        var ship = _scene.Spawn("Ship", new Vector2(10, 20));
        ship.Name = "Mine";
        Hung(_scene, "flag", new(0, 9, 0), ship).Add(new TouchLog());
        var text = SceneFile.Write(_scene);
        Assert.DoesNotContain("gun", text);
        Assert.Equal(text, SceneFile.Write(Again(_scene))); // reading and writing changes nothing

        var workshop = SceneFile.Load(Path.Combine(_folder, "Ship.prefab"), _host);
        Prefabs.Root(workshop).Get<TouchLog>()!.Touches = 7;
        Hung(workshop, "wing", default, Prefabs.Root(workshop));
        Save("Ship", Prefabs.Root(workshop));
        var back = Again(_scene);
        Assert.Equal(7, back.Find("Mine")!.Get<TouchLog>()!.Touches);
        Assert.Equal(["flag", "gun", "tip", "wing"], back.Find("Mine")!.Descendants.Select(o => o.Name).Order());
        Assert.Empty(_warnings);
    }

    [Fact]
    public void OnePrefabCanBeInsideAnotherButNotInItself()
    {
        var workshop = new Scene(_host);
        var fleet = workshop.Add("Fleet");
        workshop.Spawn("Ship", new Vector2(3, 0)).SetParent(fleet);
        Save("Fleet", fleet);
        Assert.DoesNotContain("gun", File.ReadAllText(Path.Combine(_folder, "Fleet.prefab")));
        var use = _scene.Spawn("Fleet", Vector2.Zero);
        Assert.Equal(["Ship", "gun", "tip"], use.Descendants.Select(o => o.Name));
        // Ordinary again: the ship in it is still a use of its own prefab.
        _scene.Unlink(use);
        Assert.Null(use.Prefab);
        Assert.Equal("Ship", _scene.Find("Ship")!.Prefab);
        Assert.Equal(["Ship", "gun", "tip"], use.Descendants.Select(o => o.Name));
        Assert.Equal(3, Again(_scene).Find("Fleet")!.Descendants.Count());

        var ship = Prefabs.Root(SceneFile.Load(Path.Combine(_folder, "Ship.prefab"), _host));
        ship.Scene.Spawn("Fleet", Vector2.Zero).SetParent(ship);
        Save("Ship", ship);
        var read = new Scene(_host);
        read.Spawn("Ship", Vector2.Zero); // comes to an end
    }

    [Fact]
    public void AMissingPrefabKeepsItsPlace()
    {
        _scene.Spawn("Ship", new Vector2(10, 20));
        var text = SceneFile.Write(_scene);
        File.Delete(Path.Combine(_folder, "Ship.prefab"));
        _host.Prefabs.Forget();
        var back = Again(_scene);
        Assert.Contains("no prefab called 'Ship'", Assert.Single(_warnings));
        Assert.Equal(text, SceneFile.Write(back));
    }

    [Fact]
    public void UndoWorksAcrossPrefabs()
    {
        var history = new History(() => _scene, _warnings.Add);
        var plain = _scene.Add("plain");
        SceneObject? ship = null;
        history.Do("Add", [], () => [ship = _scene.Spawn("Ship", new Vector2(1, 2))]);
        history.Undo();
        Assert.Equal([plain], _scene.Objects);
        history.Redo();
        Assert.Equal(4, _scene.Objects.Count);
        ship = _scene.Find("Ship")!;
        history.Do("Unlink", [ship], () => _scene.Unlink(ship));
        Assert.All(_scene.Objects, o => Assert.True(o.Id > 0));
        Assert.Equal(4, _scene.Objects.Count);
        history.Undo();
        Assert.Equal(4, _scene.Objects.Count);
        Assert.Equal("Ship", _scene.Find("Ship")!.Prefab);
        history.Redo();
        Assert.Equal(["gun", "tip"], _scene.Find("Ship")!.Descendants.Select(o => o.Name));
        Assert.Empty(_warnings);
    }
}
