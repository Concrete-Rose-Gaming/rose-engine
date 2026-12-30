using System.Numerics;
using Rose.Animation;
using Rose.Data;
using Rose.Formats;
using Rose.Scenes;

namespace Rose.Tests;

public sealed class ClipMixerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-mixer-").FullName;
    private readonly SceneHost _host;

    public ClipMixerTests() => _host = new SceneHost(DataStore.FromDirectory(_folder), new Input());

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A body with an arm. "still" has both at 0; "walk" slides the body from 0 to 10 in a second, "run" in half of one;
    /// "wave" holds the arm at 5 and the body at 100 for a second; "fall" moves the body down to -1 in a second.</summary>
    private static ModelFile File() => new()
    {
        Nodes = [new ModelNode("root", -1, Vector3.Zero, Quaternion.Identity, Vector3.One), new ModelNode("body", 0, Vector3.Zero, Quaternion.Identity, Vector3.One), new ModelNode("arm", 1, Vector3.Zero, Quaternion.Identity, Vector3.One), new ModelNode("leg", 0, Vector3.Zero, Quaternion.Identity, Vector3.One)],
        Bones = [], Materials = [], Textures = [], Primitives = [],
        Clips =
        [
            new ModelClip("walk", 1, [Slide(1, 1, new(10, 0, 0))]),
            new ModelClip("run", 0.5f, [Slide(1, 0.5f, new(10, 0, 0))]),
            new ModelClip("wave", 1, [Hold(1, 100), Hold(2, 5)]),
            new ModelClip("fall", 1, [Slide(1, 1, new(0, -1, 0))]),
        ],
    };

    private static ModelChannel Slide(int node, float seconds, Vector3 to) => new(node, ModelChannelPath.Translation, ModelInterpolation.Linear, [0, seconds], [0, 0, 0, to.X, to.Y, to.Z]);
    private static ModelChannel Hold(int node, float x) => new(node, ModelChannelPath.Translation, ModelInterpolation.Linear, [0, 1], [x, 0, 0, x, 0, 0]);

    [Fact]
    public void GoingOverHasNoJumps()
    {
        var mixer = new ClipMixer(File());
        var last = 0f;
        for (var i = 1; i < 200; i++)
        {
            // Into another every now and then, also before the last one is all there.
            var name = (i / 7 % 3) switch { 0 => "walk", 1 => "", _ => "fall" };
            var x = mixer.Pose(i * 0.01, name, 0.2f, loop: name != "fall").GetTranslation(1).X;
            if (i % 100 is not (0 or 1)) Assert.True(MathF.Abs(x - last) < 1.6f, $"{last} to {x} at {i}");
            last = x;
        }
        Assert.Equal(0, mixer.Pose(5, "", 0.2f).GetTranslation(1).X, 3); // the one before is gone, as nothing asked for a new one between
    }

    [Fact]
    public void WithoutATimeToFadeItChangesAtOnce()
    {
        var mixer = new ClipMixer(File());
        mixer.Pose(1.5, "walk", 0);
        Assert.Equal(5, mixer.Pose(1.5, "walk", 0).GetTranslation(1).X, 3);
        Assert.Equal(0, mixer.Pose(1.6, "", 0).GetTranslation(1).X, 3);
        // As before a game runs, whatever the time is to be.
        mixer = new ClipMixer(File());
        mixer.Pose(0, "", 1);
        Assert.Equal(100, mixer.Pose(0, "wave", 1).GetTranslation(1).X, 3);
    }

    [Fact]
    public void FromWalkingIntoRunningTheStepGoesOn()
    {
        var mixer = new ClipMixer(File());
        mixer.Pose(10.5, "walk", 0.1f, steps: true); // half way through a step
        mixer.Pose(10.5, "run", 0.1f, steps: true);
        // A tenth of a second is a fifth of the quicker step: 0.7 of it.
        Assert.Equal(7, mixer.Pose(10.6, "run", 0.1f, steps: true).GetTranslation(1).X, 2);
        mixer.Pose(10.6, "fall", 0.1f, loop: false);
        Assert.Equal(-1, mixer.Pose(19, "fall", 0.1f, loop: false).GetTranslation(1).Y, 3); // stays at its end
    }

    [Fact]
    public void AClipIsPlayedOnceOverTheOthers()
    {
        var file = File();
        var mixer = new ClipMixer(file);
        mixer.Pose(10, "", 0.2f);
        mixer.Play(file.FindClip("wave")!, 10, 0.2f, stay: false, mixer.Under("arm"));
        Assert.Equal("wave", mixer.Playing(10.1));
        Assert.Equal(2.5f, mixer.Pose(10.1, "", 0.2f).GetTranslation(2).X, 3);
        var pose = mixer.Pose(10.5, "", 0.2f);
        Assert.Equal((0, 5), (pose.GetTranslation(1).X, pose.GetTranslation(2).X)); // the arm alone
        Assert.Equal(2.5f, mixer.Pose(10.9, "", 0.2f).GetTranslation(2).X, 3);
        Assert.Null(mixer.Playing(10.9));
        Assert.Equal(0, mixer.Pose(11, "", 0.2f).GetTranslation(2).X);

        mixer.Play(file.FindClip("wave")!, 20, 0.2f, stay: true, null);
        Assert.Equal(100, mixer.Pose(99, "", 0.2f).GetTranslation(1).X);
        mixer.Stop(99);
        Assert.Equal(50, mixer.Pose(99.1, "", 0.2f).GetTranslation(1).X, 3);
        Assert.Equal(0, mixer.Pose(99.3, "", 0.2f).GetTranslation(1).X);
        Assert.Null(mixer.Under("tail"));
        Assert.Equal([false, true, true, false], mixer.Under("body")!);
    }

    [Fact]
    public void TheClipGoesWithTheMovement()
    {
        var o = new Scene(_host) { Is3D = true }.Add("a");
        var motion = new Motion();
        string Choose() => motion.Choose("still", "walk", "run", 4, "air");
        void Go(float speed, float seconds = 0.5f)
        {
            // The place changes on every second frame, as when more is drawn than the game ticks.
            for (var i = 0; i < seconds * 120; i++)
            {
                if (i % 2 == 0) o.Position.X += speed / 60;
                motion.Update(o, 1 / 120f);
            }
        }
        Go(0);
        Assert.Equal("still", Choose());
        Go(2);
        Assert.Equal("walk", Choose());
        Assert.InRange(motion.Speed, 1.9f, 2.1f);
        Go(5);
        Assert.Equal("run", Choose());
        Go(3.8f);
        Assert.Equal("run", Choose()); // not back and forth at about that speed
        Go(3);
        Assert.Equal("walk", Choose());
        o.InTheAir = true;
        Go(3, 0.05f);
        Assert.Equal("walk", Choose()); // only a step down
        Go(3, 0.1f);
        Assert.Equal("air", Choose());
        Assert.Equal("walk", motion.Choose("still", "walk", "", 4, ""));
        o.InTheAir = false;
        Go(0);
        Assert.Equal("still", Choose());
        (o.InTheAir, o.Rising) = (true, true);
        Go(0, 1 / 120f);
        Assert.Equal("air", Choose()); // a jump at once
    }

    [Fact]
    public void ASceneClipCanGoOnFromWhereThingsAre()
    {
        var o = new Scene(_host).Add("door");
        var clips = o.Add<Animations>();
        clips.Clips.Add(new AnimationClip { Name = "open", Length = 1, Tracks = [new() { What = "Position", Keys = [new() { At = 0, Value = new(0, 100, 0, 0) }] }] });
        clips.Clips.Add(new AnimationClip { Name = "shut", Length = 1, Tracks = [new() { What = "Position", Keys = [new() { At = 0 }] }] });
        clips.Play("open");
        Assert.Equal(100, o.Moved.Y);
        clips.Play("shut", 0.5f);
        Assert.Equal(100, o.Moved.Y);
        clips.Update(0.25f);
        Assert.Equal(50, o.Moved.Y, 3);
        clips.Update(0.25f);
        Assert.Equal(0, o.Moved.Y);
        clips.Play("open", 5);
        clips.Update(2); // over before it was all there: it still ends as it should
        Assert.Equal(100, o.Moved.Y);
    }
}
