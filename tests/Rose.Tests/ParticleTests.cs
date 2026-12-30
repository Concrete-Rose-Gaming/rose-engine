using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class ParticleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-particles-").FullName;
    private readonly SceneHost _host;

    public ParticleTests() => _host = new SceneHost(DataStore.FromDirectory(_folder), new Input());

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Particles Make(bool in3D = true) => new Scene(_host) { Is3D = in3D }.Add("p").Add<Particles>();

    private static void Run(Particles p, float seconds)
    {
        for (var i = 0; i < seconds * 60 - 0.5f; i++) p.Run(1 / 60f);
    }

    [Fact]
    public void AsManyAreOutAsComeOutInALife()
    {
        var p = Make();
        (p.Rate, p.Life, p.Variety) = (30, 2, 0);
        Run(p, 1);
        Assert.InRange(p.Count, 29, 30);
        Run(p, 5);
        Assert.InRange(p.Count, 59, 61);
        p.On = false;
        Run(p, 1);
        Assert.InRange(p.Count, 29, 31);
        Run(p, 1.1f);
        Assert.Equal(0, p.Count);
        p.Emit(1_000_000);
        Assert.Equal(5000, p.Count);
    }

    [Fact]
    public void TheyLeaveAlongTheUpDirectionOfTheObject()
    {
        var p = Make();
        (p.Rate, p.Burst, p.Speed, p.Spread, p.Variety, p.Life) = (0, 20, 3, 0, 0, 10);
        (p.Object.Rotation, p.Object.Scale, p.Object.Position) = (new(0, 0, -90), new(2), new(1, 1, 1)); // up is to the right
        Run(p, 1);
        Assert.Equal(20, p.Count);
        for (var i = 0; i < p.Count; i++) Assert.True(Vector3.Distance(new(7, 1, 1), p.PlaceOf(i)) < 0.2f, $"{p.PlaceOf(i)}");
    }

    [Fact]
    public void InA2DSceneTheyStayInThePlane()
    {
        var p = Make(in3D: false);
        (p.Spread, p.Area, p.Rate, p.Speed) = (180, new(10, 10, 10), 200, 100);
        Run(p, 1);
        Assert.True(p.Count > 100);
        for (var i = 0; i < p.Count; i++) Assert.Equal(0, p.PlaceOf(i).Z);
    }

    /// <summary>Something that goes 60 units in a second leaves a trail without gaps, however few frames there are.</summary>
    [Fact]
    public void AFastThingLeavesAnEvenTrail()
    {
        var p = Make();
        (p.Rate, p.Speed, p.Variety, p.Life) = (100, 0, 0, 5);
        p.Run(0.1f);
        for (var i = 1; i <= 5; i++)
        {
            p.Object.Position.X = i * 6;
            p.Run(0.1f);
        }
        var places = Enumerable.Range(0, p.Count).Select(i => p.PlaceOf(i).X).Order().ToList();
        var gaps = places.Zip(places.Skip(1), (a, b) => b - a).ToList();
        Assert.InRange(gaps.Max(), 0.5f, 0.7f);

        // Those that go with it are where it is.
        p = Make();
        (p.Rate, p.Speed, p.StayBehind) = (100, 0, false);
        p.Run(0.1f);
        p.Object.Position.X = 6;
        Assert.All(Enumerable.Range(0, p.Count), i => Assert.Equal(6, p.PlaceOf(i).X, 3));
    }

    [Fact]
    public void ItCanStartFull()
    {
        var p = Make();
        (p.Rate, p.Life, p.Variety, p.StartFull) = (50, 4, 0, true);
        p.Run(1 / 60f);
        Assert.InRange(p.Count, 190, 205);
        p.Restart();
        Assert.Equal(0, p.Count);
    }

    [Fact]
    public void ABangTakesItselfAway()
    {
        var scene = new Scene(_host) { Is3D = true };
        var (bang, fire) = (scene.Add("bang").Add<Particles>(), scene.Add("fire").Add<Particles>());
        (bang.Rate, bang.Burst, bang.Life, bang.Variety, bang.RemoveWhenDone) = (0, 10, 0.5f, 0, true);
        fire.RemoveWhenDone = true;
        var player = new ScenePlayer(scene, _ => throw new IOException());
        for (var i = 0; i < 20; i++) player.Update(1 / 60f);
        Assert.Equal(10, bang.Count);
        for (var i = 0; i < 20; i++) player.Update(1 / 60f);
        Assert.Equal(["fire"], scene.Objects.Select(o => o.Name));
    }
}
