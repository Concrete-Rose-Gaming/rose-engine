using System.Numerics;
using Rose.Formats;
using Rose.Gpu;
using Rose.Render;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>
/// Small pictures of things that are not pictures themselves: models, materials, fonts, prefabs and scenes. They are asked
/// for while the panels are drawn and made at the start of the next frame, one at a time, so many of them never stall the editor.
/// </summary>
internal sealed class Previews(SceneHost host) : IDisposable
{
    private const int Small = 160, Large = 512;

    private sealed class Picture
    {
        public Texture? Texture;
        public Action<Renderer>? Draw;
        public bool Failed;
    }

    private readonly Dictionary<string, Picture> _pictures = new(StringComparer.Ordinal);
    private readonly List<string> _asked = new();
    private readonly List<Texture> _old = new();
    private Texture? _large;
    private Action<Renderer>? _drawLarge;
    private readonly Scene _stage = new(host) { Name = "preview", Is3D = true, Realistic = true, Background = new(0.17f, 0.15f, 0.22f), Sun = new(48, 150) };

    /// <summary>The small picture kept under <paramref name="key"/>. Null while there is none: it is being made, or it cannot be.</summary>
    public Texture? Of(string key, Action<Renderer> draw)
    {
        if (!_pictures.TryGetValue(key, out var p))
        {
            _pictures[key] = p = new Picture { Draw = draw };
            _asked.Add(key);
        }
        return p.Failed ? null : p.Texture;
    }

    /// <summary>What is in a picture has changed. It shows as it was until the new one is there.</summary>
    public void Changed(string key)
    {
        if (_pictures.TryGetValue(key, out var p) && !_asked.Contains(key)) _asked.Add(key);
    }

    /// <summary>Content was built again, or another project is open.</summary>
    public void Forget()
    {
        // The panels may have put them on the screen this very frame, so they go at the start of the next one.
        foreach (var p in _pictures.Values)
            if (p.Texture is not null) _old.Add(p.Texture);
        _pictures.Clear();
        _asked.Clear();
        _drawLarge = null;
    }

    /// <summary>A big picture that is drawn anew each frame, for as long as it is asked for. There is one.</summary>
    public Texture? Live(Action<Renderer> draw)
    {
        _drawLarge = draw;
        return _large;
    }

    /// <summary>Make what was asked for. Nothing may be submitted for the frame yet.</summary>
    public void Make(Renderer renderer)
    {
        foreach (var t in _old) t.Dispose();
        _old.Clear();
        if (_asked.Count > 0)
        {
            var key = _asked[0];
            _asked.RemoveAt(0);
            var p = _pictures[key];
            p.Texture ??= Texture.CreateTarget(renderer.Device, Small, Small, key);
            var loaded = host.LoadedModels;
            p.Failed = !Draw(renderer, p.Texture, p.Draw!);
            // A folder of big models is not kept in graphics memory for the sake of small pictures.
            host.KeepOnly(loaded);
        }
        if (_drawLarge is { } draw)
        {
            _drawLarge = null;
            _large ??= Texture.CreateTarget(renderer.Device, Large, Large, "preview");
            Draw(renderer, _large, draw);
        }
    }

    private static bool Draw(Renderer renderer, Texture target, Action<Renderer> draw)
    {
        try
        {
            renderer.DrawInto(target, () => draw(renderer));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or Data.DataException)
        {
            // Building or opening the thing itself says what is wrong with it.
            return false;
        }
    }

    // ---- what is in them ----

    /// <summary>A model from the front and a little above, or from another side when it was turned.</summary>
    public Action<Renderer> Model(AssetId id, string clip = "", double seconds = 0, Vector2 turn = default) => renderer =>
        Show(renderer, new Model3D { Model = id, Animation = clip }, seconds, turn);

    /// <summary>A material on a ball.</summary>
    public Action<Renderer> Material(Material material, Vector2 turn = default) => renderer =>
        Show(renderer, new Shape3D { Shape = ShapeKind.Ball, Material = material }, 0, turn);

    private void Show(Renderer renderer, Behaviour thing, double seconds, Vector2 turn)
    {
        foreach (var o in _stage.Objects.ToArray()) _stage.RemoveNow(o);
        var shown = _stage.Add("shown");
        shown.Add(thing);
        _stage.Seconds = seconds;
        LookAt(renderer, _stage, new Vector2(-155, 18) + turn);
        // A ball is well inside the corners of its box.
        if (thing is Shape3D) renderer.Camera.FieldOfViewY *= 0.75f;
        DrawScene(renderer, _stage);
    }

    /// <summary>A scene as its camera sees it when it starts; a prefab filling the picture.</summary>
    public Action<Renderer> Scene(string path, bool isPrefab) => renderer =>
    {
        var scene = SceneFile.Load(path, host, _ => { });
        if (!isPrefab && scene.All<GameCamera>().FirstOrDefault() is { } camera) camera.Apply(renderer.Camera, renderer.ViewSize);
        else LookAt(renderer, scene, new Vector2(-155, 18));
        scene.Menus.Hidden = !isPrefab;
        DrawScene(renderer, scene);
    };

    public static Action<Renderer> Font(AssetId id, string text, float size) => renderer =>
    {
        renderer.ClearColor = new Vector4(0.17f, 0.15f, 0.22f, 1);
        var (width, height) = renderer.ViewSize;
        renderer.Text.Draw(renderer.Ui, text, new Vector2(width, height) / 2, new TextStyle(size * height) { Font = id, Align = TextAlign.Center });
    };

    private static void DrawScene(Renderer renderer, Scene scene)
    {
        // The whole shadow map for one small thing makes for sharp shadows.
        if (scene.Name == "preview") renderer.Lighting.ShadowDistance = renderer.Camera.Far;
        var failed = 0;
        scene.Draw(editing: true, (_, _) => failed++);
    }

    /// <summary>Place the camera so that all of a scene is in view. The angles are around and up, in degrees.</summary>
    private static void LookAt(Renderer renderer, Scene scene, Vector2 angles)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var o in scene.Objects)
        {
            if (!o.ActiveInScene || o.Behaviours.Where(b => b is not Collider).Select(b => b.Bounds).FirstOrDefault(b => b is not null) is not { } box) continue;
            for (var i = 0; i < 8; i++)
            {
                var corner = Vector3.Transform(new((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z), o.World);
                (min, max) = (Vector3.Min(min, corner), Vector3.Max(max, corner));
            }
        }
        if (min.X > max.X) throw new InvalidDataException("there is nothing in it to see");
        var middle = (min + max) / 2;
        if (!scene.Is3D)
        {
            GameCamera.Place(renderer.Camera, renderer.ViewSize, false, middle, Quaternion.Identity, Math.Max(max.X - min.X, max.Y - min.Y) * 1.1f, 0);
            return;
        }
        const float fieldOfView = 30;
        var half = (max - min) / 2;
        var radius = Math.Max(half.Length(), 0.001f);
        var turn = Quaternion.CreateFromYawPitchRoll(angles.X * MathF.PI / 180, angles.Y * MathF.PI / 180, 0);
        // As close as every corner allows.
        var (away, tan) = (0f, MathF.Tan(fieldOfView / 2 * MathF.PI / 180));
        for (var i = 0; i < 8; i++)
        {
            var corner = Vector3.Transform(new((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z), Quaternion.Conjugate(turn));
            away = MathF.Max(away, MathF.Max(MathF.Abs(corner.X), MathF.Abs(corner.Y)) / tan - corner.Z);
        }
        away = MathF.Max(away * 1.05f, radius * 0.01f);
        GameCamera.Place(renderer.Camera, renderer.ViewSize, true, middle - Vector3.Transform(Vector3.UnitZ, turn) * away, turn, 0, fieldOfView);
        (renderer.Camera.Near, renderer.Camera.Far) = (MathF.Max((away - radius) * 0.9f, radius * 0.01f), away + radius * 1.1f);
    }

    public void Dispose()
    {
        Forget();
        foreach (var t in _old) t.Dispose();
        _old.Clear();
        _large?.Dispose();
        _large = null;
    }
}
