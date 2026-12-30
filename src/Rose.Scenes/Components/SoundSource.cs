using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>
/// Makes a sound: by itself when the game starts, or when a script calls <see cref="Play"/>. On the Music bus it is the
/// game's music, which goes on into the next scene when that scene asks for the same.
/// </summary>
public sealed partial class SoundSource : Behaviour
{
    /// <summary>A WAV, OGG, MP3 or FLAC file in Content.</summary>
    [DataTip("A WAV, OGG, MP3 or FLAC file in Content.")]
    [DataKind(AssetKind.Sound)] public AssetId Sound;
    /// <summary>What it counts as. Each has a volume of its own that a script can set with Audio.SetVolume. Music fades over from the music before it.</summary>
    [DataTip("What it counts as. Each has a volume of its own that a script can set with Audio.SetVolume. Music fades over from the music before it.")]
    public SoundBus Bus;
    /// <summary>1 is as loud as it was recorded.</summary>
    [DataRange(0, 2)] [DataTip("1 is as loud as it was recorded.")]
    public float Volume = 1;
    /// <summary>2 is an octave higher and twice as fast.</summary>
    [DataRange(0.25f, 4)] [DataTip("2 is an octave higher and twice as fast.")]
    public float Pitch = 1;
    /// <summary>Changes the pitch by up to this much each time, so a repeated sound does not tire. 0.1 is plenty.</summary>
    [DataRange(0, 1)] [DataTip("Changes the pitch by up to this much each time, so a repeated sound does not tire. 0.1 is plenty.")]
    public float PitchVariation;
    /// <summary>Starts over when it ends.</summary>
    [DataTip("Starts over when it ends.")]
    public bool Loop;
    /// <summary>Play it when the scene starts. Otherwise a script plays it.</summary>
    [DataTip("Play it when the scene starts. Otherwise a script plays it.")]
    public bool PlayOnStart = true;
    /// <summary>Comes from where the object is: quieter further from the camera, and from its side.</summary>
    [DataTip("Comes from where the object is: quieter further from the camera, and from its side.")]
    public bool InWorld;
    /// <summary>In the world: how far away it can still be heard. 0 is 1200 in a 2D scene and 30 in a 3D one.</summary>
    [DataTip("In the world: how far away it can still be heard. 0 is 1200 in a 2D scene and 30 in a 3D one.")]
    public float Reach;

    private Playing _last;

    public override RunsOn RunsOn => RunsOn.Players;

    public override void Start()
    {
        if (PlayOnStart) Play();
        else Audio.Preload(Sound);
    }

    /// <summary>What goes on for ever goes on; a short sound that was heard at the start is not heard again.</summary>
    public override void OnLoaded()
    {
        if (Loop || Bus == SoundBus.Music) Start();
        else Audio.Preload(Sound);
    }

    /// <summary>Play it now. Playing it again before it has ended lets both be heard, except for loops and music.</summary>
    public Playing Play()
    {
        if (Bus == SoundBus.Music) return _last = Audio.PlayMusic(Sound, Volume, loop: Loop);
        if (Loop && Audio.IsPlaying(_last)) return _last;
        var pitch = Pitch * (1 + (Random.Shared.NextSingle() * 2 - 1) * PitchVariation);
        _last = InWorld
            ? Audio.PlayAt(Sound, Object.WorldPosition, ReachIn(Scene), Bus, Volume, pitch, Loop)
            : Audio.Play(Sound, Bus, Volume, pitch, loop: Loop);
        Scene.Sounding(this, _last);
        return _last;
    }

    /// <summary>Stop the last one played.</summary>
    /// <param name="fadeOut">Seconds to fade away over.</param>
    public void Stop(float fadeOut = 0.05f) => Audio.Stop(_last, fadeOut);

    internal float ReachIn(Scene scene) => Reach > 0 ? Reach : scene.Is3D ? 30 : 1200;
}
