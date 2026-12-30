using System.Numerics;
using Rose.Assets;
using Rose.Formats;
using Rose.Platform;
using SDL3;

namespace Rose;

/// <summary>What a sound counts as, so a player can turn down the music and still hear the game.</summary>
public enum SoundBus
{
    /// <summary>Sounds of things that happen.</summary>
    Effects,
    /// <summary>Music.</summary>
    Music,
    /// <summary>Clicks and beeps of menus.</summary>
    Interface,
}

/// <summary>A sound that was started. It stays safe to use after the sound has ended: it then does nothing.</summary>
/// <param name="Slot">Which of the engine's places for sounds it plays in.</param>
/// <param name="Turn">Which sound in that place, so that a later one is not taken for it.</param>
public readonly record struct Playing(int Slot, int Turn);

/// <summary>Where sounds are heard from, and which way is right.</summary>
/// <param name="Flat">2D: distances ignore z, which there only says what is drawn in front.</param>
/// <param name="Position">Where the ears are.</param>
/// <param name="Right">The direction of the right ear. Its length is 1.</param>
public readonly record struct Listener(Vector3 Position, Vector3 Right, bool Flat);

/// <summary>
/// Sound effects and music. Play a sound by its asset id; it plays on one of the buses, each with a volume of its own under
/// <see cref="MasterVolume"/>. Without speakers everything works the same, unheard. Use it from the main thread.
/// </summary>
public sealed unsafe class Audio : IDisposable
{
    /// <summary>How many sounds can be heard at once. When all are taken, a new one replaces the oldest short effect.</summary>
    public const int MaxSounds = 64;

    private struct Slot
    {
        public nint Track;
        public int Turn;
        public bool Busy, Ending, Loop, Paused, Placed;
        public SoundBus Bus;
        public AssetId Sound;
        public float Volume, Pan, Reach;
        public Vector3 Position;
        public long Order;
    }

    private readonly Func<AssetId, SoundFile> _load;
    private readonly Func<int> _version;
    private readonly Dictionary<AssetId, nint> _sounds = new();
    private readonly Slot[] _slots = new Slot[MaxSounds];
    private readonly float[] _buses = [1, 1, 1];
    private nint _mixer;
    private int _loadedVersion;
    private long _order;
    private float _master = 1;
    private bool _paused, _ownsSubsystem;
    private Listener _listener = new(default, Vector3.UnitX, false);

    /// <summary>What the sound goes out through: the system's name for it, "dummy" with no speakers, or "nothing" when sound could not start.</summary>
    public string Driver { get; private set; } = "nothing";
    /// <summary>False when the sound library itself could not start. Playing does nothing then.</summary>
    public bool Available => _mixer != 0;

    internal Audio(AssetStore assets, bool silent) : this(assets.LoadSound, () => assets.Version)
    {
        // With no speakers (a server, a test machine), SDL's dummy driver takes the sound at the usual pace, so whatever waits for one to end still goes on.
        if ((silent || !Open(null)) && !Open("dummy")) Log.Warn($"There will be no sound: {_problem}");
    }

    private Audio(Func<AssetId, SoundFile> load, Func<int> version) => (_load, _version, _loadedVersion) = (load, version, version());

    /// <summary>Plays nothing and accepts everything: for scenes run without an engine.</summary>
    public static Audio Nothing() => new(_ => throw new KeyNotFoundException(), () => 0);

    /// <summary>Not connected to speakers: what would be heard is asked for with <see cref="Mix"/>. For tests.</summary>
    internal static Audio Offline(Func<AssetId, SoundFile> load, int rate = 48000)
    {
        var audio = new Audio(load, () => 0) { Driver = "test" };
        SDL.GetVersion(); // the mixer finds SDL only once it is loaded
        Sdl.Check(Mixer.Init(), "MIX_Init");
        audio._ownsSubsystem = true;
        var spec = new SDL.AudioSpec { Format = SDL.AudioFormat.AudioF32LE, Channels = 2, Freq = rate };
        audio._mixer = Sdl.Check(Mixer.CreateMixer((nint)(&spec)), "MIX_CreateMixer");
        return audio;
    }

    private string _problem = "";

    private bool Open(string? driver)
    {
        try
        {
            if (driver is not null) SDL.SetHint(SDL.Hints.AudioDriver, driver);
            if (!SDL.InitSubSystem(SDL.InitFlags.Audio)) { _problem = SDL.GetError(); return false; }
            if (Mixer.Init())
            {
                _mixer = Mixer.CreateMixerDevice(SDL.AudioDeviceDefaultPlayback, 0);
                if (_mixer != 0)
                {
                    _ownsSubsystem = true;
                    Driver = SDL.GetCurrentAudioDriver() ?? "nothing";
                    return true;
                }
                _problem = SDL.GetError();
                Mixer.Quit();
            }
            else _problem = SDL.GetError();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { _problem = ex.Message; }
        SDL.QuitSubSystem(SDL.InitFlags.Audio);
        return false;
    }

    // ---- volumes ----

    /// <summary>How loud everything is, from 0 to 1.</summary>
    public float MasterVolume
    {
        get => _master;
        set
        {
            _master = Within(value, 0, 1);
            if (Available) Mixer.SetMixerGain(_mixer, _master);
        }
    }

    /// <summary>How loud everything on a bus is, from 0 to 1.</summary>
    /// <param name="bus">Sound effects or music.</param>
    public float GetVolume(SoundBus bus) => _buses[(int)bus];

    /// <summary>How loud everything on a bus is, from 0 to 1. Sounds already playing follow.</summary>
    /// <param name="bus">Sound effects or music.</param>
    /// <param name="volume">0 is silent, 1 is full.</param>
    public void SetVolume(SoundBus bus, float volume)
    {
        _buses[(int)bus] = Within(volume, 0, 1);
        for (var i = 0; i < _slots.Length; i++)
            if (_slots[i].Busy && _slots[i].Bus == bus) ApplyGain(ref _slots[i]);
    }

    /// <summary>Hold every sound where it is, as a paused game should.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            foreach (ref var s in _slots.AsSpan())
                if (s.Busy) ApplyPause(ref s);
        }
    }

    /// <summary>Where placed sounds are heard from. Scenes set this to their camera.</summary>
    public Listener Listener
    {
        get => _listener;
        set
        {
            if (_listener == value) return;
            _listener = value;
            foreach (ref var s in _slots.AsSpan())
                if (s.Busy && s.Placed) ApplyPlace(ref s);
        }
    }

    // ---- playing ----

    /// <summary>
    /// Play a sound. An id that is empty plays nothing, so an optional sound needs no check.
    /// </summary>
    /// <param name="volume">1 is as it was recorded.</param>
    /// <param name="pitch">2 is an octave higher and twice as fast. Changing it a little each time keeps a repeated sound from tiring.</param>
    /// <param name="pan">-1 is left, 1 is right.</param>
    /// <param name="fadeIn">Seconds to reach its volume.</param>
    /// <param name="sound">The id of a sound in Content.</param>
    /// <param name="bus">Which volume of the player's settings it goes by.</param>
    /// <param name="loop">Start again after the end, until it is stopped.</param>
    /// <returns>The sound that plays, to stop or change it by.</returns>
    public Playing Play(AssetId sound, SoundBus bus = SoundBus.Effects, float volume = 1, float pitch = 1, float pan = 0, bool loop = false, float fadeIn = 0) =>
        Start(sound, new Slot { Bus = bus, Volume = volume, Pan = Within(pan, -1, 1), Loop = loop }, pitch, fadeIn);

    /// <summary>Play a sound somewhere in the world: quieter further from the <see cref="Listener"/>, gone at <paramref name="reach"/>, and from its side.</summary>
    /// <param name="sound">The id of a sound in Content.</param>
    /// <param name="position">Where it is.</param>
    /// <param name="reach">How far away it can still be heard, in units.</param>
    /// <param name="bus">Which volume of the player's settings it goes by.</param>
    /// <param name="volume">1 is as it was recorded.</param>
    /// <param name="pitch">2 is an octave higher and twice as fast.</param>
    /// <param name="loop">Start again after the end, until it is stopped.</param>
    /// <param name="fadeIn">Seconds to reach its volume.</param>
    /// <returns>The sound that plays, to stop, move or change it by.</returns>
    public Playing PlayAt(AssetId sound, Vector3 position, float reach, SoundBus bus = SoundBus.Effects, float volume = 1, float pitch = 1, bool loop = false, float fadeIn = 0) =>
        Start(sound, new Slot { Bus = bus, Volume = volume, Loop = loop, Placed = true, Position = position, Reach = reach }, pitch, fadeIn);

    private Playing Start(AssetId sound, Slot wanted, float pitch, float fadeIn)
    {
        if (sound == default || !Available || Load(sound) is not (var audio and not 0)) return default;
        Update();
        var index = Free(wanted.Loop);
        if (index < 0) return default;
        ref var s = ref _slots[index];
        if (s.Track == 0)
        {
            s.Track = Mixer.CreateTrack(_mixer);
            if (s.Track == 0) { Complain(sound, SDL.GetError()); return default; }
        }
        (wanted.Track, wanted.Turn, wanted.Busy, wanted.Sound, wanted.Order) = (s.Track, s.Turn + 1, true, sound, ++_order);
        wanted.Volume = Within(wanted.Volume, 0, 8);
        s = wanted;
        Mixer.SetTrackAudio(s.Track, audio);
        Mixer.SetTrackFrequencyRatio(s.Track, Within(pitch, 0.05f, 20));
        ApplyGain(ref s);
        ApplyPlace(ref s);
        uint options = 0;
        if (s.Loop || fadeIn > 0)
        {
            options = SDL.CreateProperties();
            if (s.Loop) SDL.SetNumberProperty(options, Mixer.Props.PlayLoopsNumber, -1);
            if (fadeIn > 0) SDL.SetNumberProperty(options, Mixer.Props.PlayFadeInMillisecondsNumber, (long)(Within(fadeIn, 0, 600) * 1000));
        }
        var ok = Mixer.PlayTrack(s.Track, options);
        if (options != 0) SDL.DestroyProperties(options);
        if (!ok)
        {
            Complain(sound, SDL.GetError());
            Release(ref s);
            return default;
        }
        if (_paused) ApplyPause(ref s);
        return new Playing(index, s.Turn);
    }

    /// <summary>A slot nobody uses, or the one whose loss is noticed least.</summary>
    private int Free(bool needed)
    {
        var oldest = -1;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Busy) return i;
            if (_slots[i].Loop || _slots[i].Bus == SoundBus.Music) continue;
            if (oldest < 0 || _slots[i].Order < _slots[oldest].Order) oldest = i;
        }
        if (oldest >= 0)
        {
            Mixer.StopTrack(_slots[oldest].Track, 0);
            Release(ref _slots[oldest]);
        }
        else if (needed) Log.Warn($"More than {MaxSounds} looping sounds at once: a new one is left out");
        return oldest;
    }

    private bool TryGet(Playing p, out int index)
    {
        index = p.Slot;
        return p.Turn > 0 && (uint)index < (uint)_slots.Length && _slots[index].Busy && _slots[index].Turn == p.Turn;
    }

    /// <summary>Whether it is still going (or held by a pause), and not on its way out.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    public bool IsPlaying(Playing p) => TryGet(p, out var i) && !_slots[i].Ending && (_slots[i].Paused || _paused || Mixer.TrackPlaying(_slots[i].Track));

    /// <param name="fadeOut">Seconds to fade away over.</param>
    /// <summary>Stop a sound. Nothing happens when it is over already.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    public void Stop(Playing p, float fadeOut = 0)
    {
        if (TryGet(p, out var i)) End(ref _slots[i], fadeOut);
    }

    private void End(ref Slot s, float fadeOut)
    {
        var frames = fadeOut > 0 && !_paused && !s.Paused ? Mixer.TrackMSToFrames(s.Track, (long)(Within(fadeOut, 0, 600) * 1000)) : 0;
        if (frames > 0)
        {
            if (s.Ending) return;
            Mixer.StopTrack(s.Track, frames);
            s.Ending = true;
            return;
        }
        Mixer.StopTrack(s.Track, 0);
        Release(ref s);
    }

    /// <summary>Hold a sound where it is, until <see cref="Resume"/>.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    public void Pause(Playing p) => SetPaused(p, true);
    /// <summary>Let a sound go on after <see cref="Pause"/>.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    public void Resume(Playing p) => SetPaused(p, false);

    private void SetPaused(Playing p, bool paused)
    {
        if (!TryGet(p, out var i)) return;
        _slots[i].Paused = paused;
        ApplyPause(ref _slots[i]);
    }

    /// <summary>Change how loud a sound is while it plays.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    /// <param name="volume">1 is as it was recorded. At most 8.</param>
    public void SetVolume(Playing p, float volume)
    {
        if (!TryGet(p, out var i)) return;
        _slots[i].Volume = Within(volume, 0, 8);
        ApplyGain(ref _slots[i]);
    }

    /// <summary>Change how high and fast a sound is while it plays.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    /// <param name="pitch">1 is as it was recorded, 2 an octave higher and twice as fast. From 0.05 to 20.</param>
    public void SetPitch(Playing p, float pitch)
    {
        if (TryGet(p, out var i)) Mixer.SetTrackFrequencyRatio(_slots[i].Track, Within(pitch, 0.05f, 20));
    }

    /// <summary>Move a sound started with <see cref="PlayAt"/>.</summary>
    /// <param name="p">What <see cref="PlayAt"/> gave.</param>
    /// <param name="position">Where it is now.</param>
    public void SetPosition(Playing p, Vector3 position)
    {
        if (!TryGet(p, out var i) || !_slots[i].Placed || _slots[i].Position == position) return;
        _slots[i].Position = position;
        ApplyPlace(ref _slots[i]);
    }

    /// <summary>How far into the sound it is, in seconds, to the sample: the clock to keep in time with music by.</summary>
    /// <param name="p">What <see cref="Play"/> gave.</param>
    public double Seconds(Playing p)
    {
        if (!TryGet(p, out var i)) return 0;
        var frames = Mixer.GetTrackPlaybackPosition(_slots[i].Track);
        // Asked for a long time at once, because the answer comes in whole milliseconds.
        var perHour = Mixer.TrackMSToFrames(_slots[i].Track, 3_600_000);
        return frames <= 0 || perHour <= 0 ? 0 : frames * 3600.0 / perHour;
    }

    // ---- music ----

    private Playing _music;

    /// <summary>Goes up each time music is asked for, so a scene can tell whether the next one brought its own.</summary>
    public int MusicAsked { get; private set; }

    /// <summary>The music playing, for <see cref="Seconds"/> and <see cref="SetVolume(Playing, float)"/>.</summary>
    public Playing Music => _music;

    /// <summary>
    /// Play music, over and over, fading from what played before. Asking for the music that is already playing lets it go on
    /// from where it is, so every scene can ask for its music and a restart does not cut it off.
    /// </summary>
    /// <param name="sound">The id of a sound in Content.</param>
    /// <param name="volume">1 is as it was recorded.</param>
    /// <param name="fade">Seconds to go over from the music before.</param>
    /// <param name="loop">Start again after the end.</param>
    public Playing PlayMusic(AssetId sound, float volume = 1, float fade = 1, bool loop = true)
    {
        if (sound == default) return default;
        MusicAsked++;
        if (IsPlaying(_music) && _slots[_music.Slot].Sound == sound)
        {
            SetVolume(_music, volume);
            return _music;
        }
        var before = IsPlaying(_music);
        Stop(_music, fade);
        // Music after silence starts at its beginning, not faded.
        return _music = Play(sound, SoundBus.Music, volume, loop: loop, fadeIn: before ? fade : 0);
    }

    /// <summary>Stop the music.</summary>
    /// <param name="fade">Seconds to fade away over.</param>
    public void StopMusic(float fade = 1) => Stop(_music, fade);

    // ---- all of them ----

    /// <summary>Stop everything now.</summary>
    public void StopAll()
    {
        foreach (ref var s in _slots.AsSpan())
            if (s.Busy) End(ref s, 0);
    }

    /// <summary>Stop what would never end by itself, but not the music: a scene ended, and its last effects may ring out.</summary>
    public void StopLoops()
    {
        foreach (ref var s in _slots.AsSpan())
            if (s.Busy && s.Loop && s.Bus != SoundBus.Music) End(ref s, 0.1f);
    }

    /// <summary>Let go of sounds that have ended. The engine calls this every frame.</summary>
    internal void Update()
    {
        if (!Available) return;
        foreach (ref var s in _slots.AsSpan())
            if (s.Busy && !Mixer.TrackPlaying(s.Track) && !Mixer.TrackPaused(s.Track)) Release(ref s);
    }

    private static void Release(ref Slot s)
    {
        s.Busy = false;
        Mixer.SetTrackAudio(s.Track, 0);
    }

    private void ApplyPause(ref Slot s)
    {
        if (s.Paused || _paused) Mixer.PauseTrack(s.Track);
        else Mixer.ResumeTrack(s.Track);
    }

    private void ApplyGain(ref Slot s) => Mixer.SetTrackGain(s.Track, s.Volume * _buses[(int)s.Bus]);

    private void ApplyPlace(ref Slot s)
    {
        if (!s.Placed && s.Pan == 0)
        {
            Mixer.SetTrackStereo(s.Track, 0);
            return;
        }
        var (left, right) = s.Placed ? Hear(_listener, s.Position, s.Reach) : Balance(s.Pan);
        var gains = new Mixer.StereoGains { Left = left, Right = right };
        Mixer.SetTrackStereo(s.Track, (nint)(&gains));
    }

    /// <summary>How loud a placed sound is in each ear: whole within a tenth of its reach, nothing beyond it.</summary>
    internal static (float Left, float Right) Hear(Listener listener, Vector3 position, float reach)
    {
        var away = position - listener.Position;
        if (listener.Flat) away.Z = 0;
        var distance = away.Length();
        // Written so that a NaN anywhere is silence.
        if (!(reach > 0) || !(distance < reach)) return (0, 0);
        var near = reach * 0.1f;
        var gone = MathF.Max(0, distance - near) / (reach - near);
        var gain = (1 - gone) * (1 - gone);
        // The far ear still hears it. Close by it moves over smoothly instead of jumping from ear to ear.
        var (left, right) = Balance(Vector3.Dot(away, listener.Right) / MathF.Max(distance, near) * 0.8f);
        return (left * gain, right * gain);
    }

    private static (float Left, float Right) Balance(float pan) => (MathF.Min(1, 1 - pan), MathF.Min(1, 1 + pan));

    /// <summary>NaN counts as the lowest.</summary>
    private static float Within(float value, float low, float high) => value > low ? MathF.Min(value, high) : low;

    // ---- loading ----

    /// <summary>Load a sound before it is needed, so its first use does not wait for the disk.</summary>
    /// <param name="sound">The id of a sound in Content.</param>
    public void Preload(AssetId sound)
    {
        if (sound != default && Available) Load(sound);
    }

    /// <summary>How long a sound is in seconds; 0 when it cannot be played or has no end.</summary>
    /// <param name="sound">The id of a sound in Content.</param>
    public double Length(AssetId sound)
    {
        if (!Available || Load(sound) is not (not 0 and var audio)) return 0;
        var frames = Mixer.GetAudioDuration(audio);
        return frames <= 0 ? 0 : Mixer.AudioFramesToMS(audio, frames) / 1000.0;
    }

    /// <summary>The loaded sound, or 0 when it cannot be played: that is said once, and is no reason to stop a game.</summary>
    private nint Load(AssetId id)
    {
        if (_loadedVersion != _version()) Forget();
        if (_sounds.TryGetValue(id, out var known)) return known;
        try
        {
            var file = _load(id);
            fixed (byte* data = file.Data)
            {
                // The mixer keeps its own copy, so the bytes need to stay put only for this call.
                var io = Sdl.Check(SDL.IOFromConstMem((nint)data, (nuint)file.Data.Length), "SDL_IOFromConstMem");
                return _sounds[id] = Sdl.Check(Mixer.LoadAudioIO(_mixer, io, !file.Stream, true), "MIX_LoadAudio_IO");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException or SdlException)
        {
            Complain(id, ex.Message);
            return _sounds[id] = 0;
        }
    }

    private static void Complain(AssetId id, string why) => Log.Warn($"Sound {id} cannot be played: {why}");

    /// <summary>Content was built again. What is playing goes on: the mixer holds on to a sound until its track is done.</summary>
    private void Forget()
    {
        foreach (var audio in _sounds.Values) Mixer.DestroyAudio(audio);
        _sounds.Clear();
        _loadedVersion = _version();
    }

    /// <summary>The next stretch of sound, left and right by turns, from an <see cref="Offline"/> one.</summary>
    internal void Mix(Span<float> into)
    {
        fixed (float* p = into)
            if (Mixer.Generate(_mixer, (nint)p, into.Length * sizeof(float)) < 0) throw new SdlException("MIX_Generate");
    }

    /// <summary>Stop everything and let go of the speakers. The engine does this at the end.</summary>
    public void Dispose()
    {
        if (Available)
        {
            StopAll();
            foreach (ref var s in _slots.AsSpan())
                if (s.Track != 0) { Mixer.DestroyTrack(s.Track); s = default; }
            Forget();
            Mixer.DestroyMixer(_mixer);
            _mixer = 0;
        }
        if (!_ownsSubsystem) return;
        _ownsSubsystem = false;
        Mixer.Quit();
        if (Driver != "test") SDL.QuitSubSystem(SDL.InitFlags.Audio);
    }
}
