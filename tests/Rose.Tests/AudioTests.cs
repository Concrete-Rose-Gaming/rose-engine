using System.Numerics;
using Rose.Data;
using Rose.Forge;
using Rose.Formats;
using Rose.Scenes;

namespace Rose.Tests;

/// <summary>Sound, from the file to what would come out of the speakers. The mixer runs without a device: the test asks for the samples.</summary>
public sealed class AudioTests : IDisposable
{
    private const int Rate = 48000;
    private static readonly AssetId Long = Id(1), Short = Id(2), Quiet = Id(3), Broken = Id(4), Missing = Id(9);

    private readonly Dictionary<AssetId, SoundFile> _files = new()
    {
        [Long] = Tone(440, 4), [Short] = Tone(440, 0.1f), [Quiet] = Tone(880, 4, 0.1f),
        [Broken] = new SoundFile { Codec = SoundCodec.Wav, Stream = false, Data = [1, 2, 3, 4] },
    };
    private readonly Audio _audio;
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-audio-").FullName;

    public AudioTests() => _audio = Audio.Offline(id => _files.TryGetValue(id, out var f) ? f : throw new KeyNotFoundException("not there"), Rate);

    public void Dispose()
    {
        _audio.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static AssetId Id(int n) => new(new Guid(n, 0, 0, new byte[8]));

    private static byte[] Wav(float hertz, float seconds, float loud = 0.5f)
    {
        var count = (int)(seconds * Rate);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(count * 2);
        for (var i = 0; i < count; i++) w.Write((short)(MathF.Sin(i * hertz * MathF.Tau / Rate) * loud * 32767));
        return ms.ToArray();
    }

    private static SoundFile Tone(float hertz, float seconds, float loud = 0.5f) => new() { Codec = SoundCodec.Wav, Stream = false, Data = Wav(hertz, seconds, loud) };

    /// <summary>The loudest sample in each ear over the next stretch.</summary>
    private (float Left, float Right) Hear(float seconds = 0.05f) => Hear(_audio, seconds);

    private static (float Left, float Right) Hear(Audio audio, float seconds)
    {
        var samples = new float[(int)(seconds * Rate) * 2];
        audio.Mix(samples);
        audio.Update();
        var (left, right) = (0f, 0f);
        for (var i = 0; i < samples.Length; i += 2) (left, right) = (MathF.Max(left, MathF.Abs(samples[i])), MathF.Max(right, MathF.Abs(samples[i + 1])));
        return (left, right);
    }

    [Fact]
    public void ASoundIsHeardUntilItEnds()
    {
        Assert.Equal((0, 0), Hear());
        var playing = _audio.Play(Short);
        Assert.True(_audio.IsPlaying(playing));
        Assert.Equal(0.5f, Hear().Left, 0.01f);
        Assert.Equal(0.05, _audio.Seconds(playing), 0.001);
        Hear(0.1f);
        Assert.False(_audio.IsPlaying(playing));
        Assert.Equal((0, 0), Hear());
        // What was started before never touches the sound that has its place now.
        var next = _audio.Play(Long);
        _audio.Stop(playing);
        Assert.NotEqual(playing, next);
        Assert.True(_audio.IsPlaying(next));
    }

    [Fact]
    public void VolumesMultiplyAndChangeWhatIsPlaying()
    {
        var playing = _audio.Play(Long, SoundBus.Effects, volume: 0.5f);
        Assert.Equal(0.25f, Hear().Left, 0.01f);
        _audio.SetVolume(SoundBus.Effects, 0.5f);
        Assert.Equal(0.125f, Hear().Left, 0.01f);
        _audio.SetVolume(SoundBus.Music, 0);
        _audio.MasterVolume = 0.5f;
        Assert.Equal(0.0625f, Hear().Left, 0.01f);
        _audio.SetVolume(playing, 1);
        Assert.Equal(0.125f, Hear().Left, 0.01f);
        _audio.MasterVolume = float.NaN;
        Assert.Equal((0, 0), Hear());
        _audio.MasterVolume = 7;
        Assert.Equal(1, _audio.MasterVolume);
    }

    [Fact]
    public void LoopsFadesAndPausesWork()
    {
        var loop = _audio.Play(Short, loop: true);
        Hear(1);
        Assert.True(_audio.IsPlaying(loop));
        _audio.Pause(loop);
        Assert.Equal((0, 0), Hear());
        Assert.True(_audio.IsPlaying(loop));
        _audio.Paused = true;
        _audio.Resume(loop);
        Assert.Equal((0, 0), Hear()); // the whole game is still held
        var held = _audio.Play(Long);
        Assert.Equal((0, 0), Hear());
        Assert.Equal(0, _audio.Seconds(held));
        _audio.Paused = false;
        Assert.True(Hear().Left > 0.4f);
        _audio.Stop(held);
        _audio.Stop(loop, fadeOut: 0.2f);
        Assert.False(_audio.IsPlaying(loop));
        Assert.True(Hear(0.05f).Left > 0.3f);
        Hear(0.1f);
        Assert.InRange(Hear(0.04f).Left, 0.01f, 0.2f);
        Hear(0.1f);
        Assert.Equal((0, 0), Hear());
        _audio.Play(Long, fadeIn: 1);
        Assert.InRange(Hear(0.05f).Left, 0, 0.05f);
        Hear(1);
        Assert.Equal(0.5f, Hear().Left, 0.01f);
    }

    [Fact]
    public void PanAndPitchWork()
    {
        var left = _audio.Play(Long, pan: -1);
        var (l, r) = Hear();
        Assert.Equal(0.5f, l, 0.01f);
        Assert.Equal(0, r, 0.001f);
        _audio.Stop(left);
        // Twice as fast, so gone in half the time.
        var fast = _audio.Play(Short, pitch: 2);
        Hear(0.06f);
        Assert.False(_audio.IsPlaying(fast));
    }

    [Fact]
    public void PlacedSoundsAreHeardFromWhereTheyAre()
    {
        _audio.Listener = new Listener(new(100, 0, -50), Vector3.UnitX, Flat: true);
        var playing = _audio.PlayAt(Long, new(100, 0, 900), 1000); // z is only drawing order in 2D
        Assert.Equal(0.5f, Hear().Left, 0.01f);
        _audio.SetPosition(playing, new(600, 0, 0));
        var (l, r) = Hear();
        Assert.True(r > l * 3 && l > 0 && r < 0.3f, $"{l} {r}");
        _audio.Listener = new Listener(new(1100, 0, 0), Vector3.UnitX, Flat: true);
        (l, r) = Hear();
        Assert.True(l > r * 3, $"{l} {r}");
        _audio.SetPosition(playing, new(5000, 0, 0));
        Assert.Equal((0, 0), Hear());
        Assert.True(_audio.IsPlaying(playing)); // out of earshot, not over
        Assert.Equal((0, 0), Audio.Hear(default, new(float.NaN, 0, 0), 10));
        Assert.Equal((0, 0), Audio.Hear(default, default, float.NaN));
    }

    [Fact]
    public void MusicGoesOnWhenAskedForAgainAndFadesOverWhenChanged()
    {
        var first = _audio.PlayMusic(Long);
        Hear(0.5f);
        Assert.Equal(first, _audio.PlayMusic(Long, 0.5f));
        Assert.Equal(0.5, _audio.Seconds(first), 0.001);
        var second = _audio.PlayMusic(Quiet, fade: 0.5f);
        Assert.NotEqual(first, second);
        Assert.True(Hear(0.1f).Left > 0.1f); // the old one is still leaving
        Hear(0.6f);
        Assert.Equal(0.1f, Hear().Left, 0.01f);
        _audio.SetVolume(SoundBus.Music, 0);
        Assert.Equal((0, 0), Hear());
    }

    [Fact]
    public void WhatCannotBePlayedIsSilentAndNoError()
    {
        Assert.Equal(default, _audio.Play(default));
        Assert.Equal(default, _audio.Play(Missing));
        Assert.Equal(default, _audio.Play(Broken));
        _audio.Stop(default);
        Assert.False(_audio.IsPlaying(default));
        var nothing = Audio.Nothing();
        Assert.False(nothing.Available);
        Assert.Equal(default, nothing.PlayMusic(Long));
        nothing.Paused = true;
        nothing.StopAll();
        nothing.MasterVolume = 0.3f;
        nothing.Dispose();
    }

    [Fact]
    public void ANewSoundTakesThePlaceOfTheOldestEffectButNotOfMusicOrLoops()
    {
        var music = _audio.PlayMusic(Quiet);
        var loop = _audio.Play(Quiet, loop: true);
        var effects = Enumerable.Range(0, Audio.MaxSounds - 2).Select(_ => _audio.Play(Long, volume: 0.01f)).ToList();
        Assert.All(effects, e => Assert.True(_audio.IsPlaying(e)));
        var last = _audio.Play(Long);
        Assert.True(_audio.IsPlaying(last) && _audio.IsPlaying(music) && _audio.IsPlaying(loop) && _audio.IsPlaying(effects[1]));
        Assert.False(_audio.IsPlaying(effects[0]));
        _audio.StopAll();
        for (var i = 0; i < Audio.MaxSounds; i++) _audio.Play(Quiet, loop: true);
        Assert.Equal(default, _audio.Play(Long));
    }

    // ---- files ----

    private static string File(string name) => Path.Combine(AppContext.BaseDirectory, "Sounds", name);

    [Theory]
    [InlineData("tone.ogg", SoundCodec.Ogg)]
    [InlineData("tone.mp3", SoundCodec.Mp3)]
    [InlineData("tone.flac", SoundCodec.Flac)]
    public void EveryFormatForgeTakesIsHeard(string name, SoundCodec codec)
    {
        foreach (var stream in new[] { "true", "false" })
        {
            var path = Path.Combine(_folder, name);
            System.IO.File.WriteAllText(path + ".meta", $"guid = {Guid.NewGuid():N}\nstream = {stream}\n");
            var output = new SoundImporter().Import(new ImportInput(path, System.IO.File.ReadAllBytes(File(name)), MetaFile.LoadOrCreate(path, out _)));
            var file = SoundFile.Read(output.Data);
            Assert.Equal((codec, stream == "true"), (file.Codec, file.Stream));
            var id = new AssetId(Guid.NewGuid());
            _files[id] = file;
            var playing = _audio.Play(id);
            Hear(0.1f);
            Assert.InRange(Hear(0.2f).Left, 0.1f, 0.15f); // the tone was made an eighth of full volume
            Hear(0.4f);
            Assert.False(_audio.IsPlaying(playing));
        }
    }

    [Fact]
    public void ForgeTurnsAwayWhatTheGameCouldNotPlay()
    {
        Assert.Equal(SoundCodec.Wav, SoundImporter.Check(Wav(440, 0.1f)));
        var packed = Wav(440, 0.1f);
        packed[20] = 0x55; // MP3 inside a WAV
        Assert.Contains("16-bit PCM", Assert.Throws<InvalidDataException>(() => SoundImporter.Check(packed)).Message, StringComparison.Ordinal);
        Assert.Contains("Opus", Assert.Throws<InvalidDataException>(() => SoundImporter.Check(System.IO.File.ReadAllBytes(File("tone.opus.ogg")))).Message, StringComparison.Ordinal);
        var whole = Wav(440, 0.01f);
        for (var length = 0; length < 44; length++) Assert.Throws<InvalidDataException>(() => SoundImporter.Check(whole.AsSpan(0, length)));
        Assert.Throws<InvalidDataException>(() => SoundImporter.Check("just some text, renamed"u8));
        foreach (var name in new[] { "tone.ogg", "tone.mp3", "tone.flac" })
            for (var length = 0; length < 40; length++)
                try { SoundImporter.Check(System.IO.File.ReadAllBytes(File(name)).AsSpan(0, length)); }
                catch (InvalidDataException) { }
    }

    [Fact]
    public void ACompiledSoundReadsBackAndDamageIsNoticed()
    {
        using var ms = new MemoryStream();
        new SoundFile { Codec = SoundCodec.Ogg, Stream = true, Data = [5, 6, 7] }.Write(ms);
        var bytes = ms.ToArray();
        var back = SoundFile.Read(bytes);
        Assert.Equal((SoundCodec.Ogg, true), (back.Codec, back.Stream));
        Assert.Equal<byte>([5, 6, 7], back.Data);
        for (var length = 0; length < bytes.Length; length++) Assert.Throws<InvalidDataException>(() => SoundFile.Read(bytes.AsSpan(0, length)));
        Assert.Throws<InvalidDataException>(() => SoundFile.Read([.. bytes, 0]));
        bytes[8] = 9;
        Assert.Throws<InvalidDataException>(() => SoundFile.Read(bytes));
    }

    // ---- scenes ----

    private Scene NewScene(string name = "test")
    {
        using (var stream = System.IO.File.Create(Path.Combine(_folder, Manifest.FileName))) new Manifest().Write(stream);
        return new Scene(new SceneHost(new DataStore(_folder), new Input(), _audio)) { Name = name };
    }

    private static SoundSource Sounding(Scene scene, SoundSource source, Vector3 at = default)
    {
        var o = scene.Add("sound");
        o.Position = at;
        o.Add(source);
        return source;
    }

    private static void Step(ScenePlayer player) { player.Update(1 / 60f); player.FixedUpdate(1 / 60f); }

    [Fact]
    public void ASoundSourcePlaysMovesAndStopsWithItsObject()
    {
        var scene = NewScene();
        var hum = Sounding(scene, new SoundSource { Sound = Long, Loop = true, InWorld = true, Reach = 100 });
        Sounding(scene, new SoundSource { Sound = Long, PlayOnStart = false });
        var player = new ScenePlayer(scene, _ => throw new FileNotFoundException());
        Step(player);
        Assert.Equal(0.5f, Hear().Left, 0.01f);
        hum.Object.Position.X = 60;
        Step(player);
        var (l, r) = Hear();
        Assert.True(r > l && r < 0.4f, $"{l} {r}");
        hum.Object.Destroy();
        Step(player);
        Step(player);
        Hear(0.3f);
        Assert.Equal((0, 0), Hear());
    }

    [Fact]
    public void AShortSoundIsHeardOutAfterItsObjectIsGone()
    {
        var scene = NewScene();
        var coin = Sounding(scene, new SoundSource { Sound = Long });
        var player = new ScenePlayer(scene, _ => throw new FileNotFoundException());
        Step(player);
        coin.Object.Destroy();
        Step(player);
        Step(player);
        Assert.Equal(0.5f, Hear().Left, 0.01f);
        player.Stop();
        Assert.Equal((0, 0), Hear());
    }

    [Fact]
    public void MusicGoesOnIntoASceneThatAsksForItAndFadesOutInOneThatDoesNot()
    {
        Scene Level(string name, bool music)
        {
            var scene = NewScene(name);
            if (music) Sounding(scene, new SoundSource { Sound = Long, Bus = SoundBus.Music, Loop = true });
            Sounding(scene, new SoundSource { Sound = Quiet, Loop = true, Volume = 0 });
            return scene;
        }
        var player = new ScenePlayer(Level("one", true), name => Level(name, name != "silent"));
        Step(player);
        Hear(1);
        var music = _audio.Music;
        player.Scene.Load("two");
        Step(player);
        Step(player);
        Assert.Equal("two", player.Scene.Name);
        Assert.True(_audio.IsPlaying(music));
        Assert.Equal(1, _audio.Seconds(music), 0.01);
        player.Scene.Load("silent");
        Step(player);
        Step(player);
        Assert.False(_audio.IsPlaying(music));
        Assert.True(Hear(0.1f).Left > 0.3f);
        Hear(1);
        Assert.Equal((0, 0), Hear());
    }
}
