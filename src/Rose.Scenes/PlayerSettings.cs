using System.Text;
using System.Text.Json;

namespace Rose.Scenes;

/// <summary>What the player set in the game's menus, kept for the next time: how loud things are, and which key does what.</summary>
internal sealed class PlayerSettings
{
    private const long WriteAfter = 500; // milliseconds: not at every step of a slider
    private readonly string _path;
    private readonly SceneHost _host;
    private long _changed;

    public PlayerSettings(string path, SceneHost host)
    {
        (_path, _host) = (path, host);
        Read();
        host.Controls.Changed += Touch;
        host.VolumeSet += Touch;
    }

    private void Touch() => _changed = Math.Max(1, Environment.TickCount64);

    public void Update()
    {
        if (_changed != 0 && Environment.TickCount64 - _changed >= WriteAfter) Flush();
    }

    /// <summary>Write what has changed now: the game ends.</summary>
    public void Flush()
    {
        if (_changed == 0) return;
        _changed = 0;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteStartObject("volume");
            w.WriteNumber("Everything", _host.Audio.MasterVolume);
            foreach (var bus in Enum.GetValues<SoundBus>()) w.WriteNumber(bus.ToString(), _host.Audio.GetVolume(bus));
            w.WriteEndObject();
            GameProject.WriteControls(w, _host.Controls.Chosen);
            w.WriteEndObject();
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".new", Encoding.UTF8.GetString(ms.ToArray()));
            File.Move(_path + ".new", _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Could not keep the settings: {ex.Message}"); }
    }

    private void Read()
    {
        if (!File.Exists(_path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(_path));
            if (doc.RootElement.TryGetProperty("volume", out var volume))
            {
                if (volume.TryGetProperty("Everything", out var all)) _host.Audio.MasterVolume = Loud(all);
                foreach (var bus in Enum.GetValues<SoundBus>())
                    if (volume.TryGetProperty(bus.ToString(), out var one)) _host.Audio.SetVolume(bus, Loud(one));
            }
            if (doc.RootElement.TryGetProperty("controls", out var controls)) _host.Controls.Choose(GameProject.ReadControls(controls));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            Log.Warn($"The settings in {_path} cannot be read, so the game starts without them: {ex.Message}");
        }
    }

    private static float Loud(JsonElement e) => Math.Clamp(e.GetSingle(), 0, 1);
}
