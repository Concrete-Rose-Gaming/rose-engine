using System.Numerics;
using Rose.Gpu;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// The pictures of cameras other than the one that fills the window: those that fill a part of it, and those that a
/// <see cref="CameraPicture"/> shows. Each is drawn before the frame itself.
/// </summary>
internal sealed class CameraViews(SceneHost host)
{
    /// <summary>What a camera's picture is for. One camera may have several, of different sizes.</summary>
    private enum Kind { Picture, Part, Look }

    private sealed class View
    {
        public required Handle<Texture> Texture;
        public required (int Width, int Height) Size;
        public required SurfaceSet Surfaces;
        /// <summary>There is something in it: before that nobody may look.</summary>
        public bool Drawn;
    }

    private readonly Dictionary<(GameCamera Camera, Kind Kind), View> _views = new();
    private readonly List<(GameCamera Camera, Kind Kind)> _old = new();
    private GameCamera? _drawing;

    /// <summary>Draw every picture that this frame needs. Nothing may be submitted for the frame yet.</summary>
    /// <param name="parts">Those that fill a part of the window too: while playing.</param>
    /// <param name="look">One more to look through, as when it is selected in the editor.</param>
    public void Make(Scene scene, bool parts, bool editing, Action<Behaviour, Exception> failed, GameCamera? look = null, (int Width, int Height) lookSize = default)
    {
        var wanted = scene.All<CameraPicture>().Select(p => p.Source).OfType<GameCamera>().Distinct().Select(c => (Camera: c, Kind.Picture, Size: c.Pixels)).ToList();
        if (parts) wanted.AddRange(Parts(scene).Select(p => (p.Camera, Kind.Part, (p.Place.Width, p.Place.Height))));
        if (look is not null) wanted.Add((look, Kind.Look, lookSize));
        _old.Clear();
        foreach (var (key, view) in _views)
            if (!wanted.Contains((key.Camera, key.Kind, view.Size))) _old.Add(key);
        foreach (var key in _old)
        {
            host.Renderer.RemoveTarget(_views[key].Texture);
            _views.Remove(key);
        }
        foreach (var (camera, kind, size) in wanted)
        {
            if (!_views.TryGetValue((camera, kind), out var view))
            {
                var texture = host.Renderer.CreateTarget(size.Width, size.Height, $"{camera.Object.Name}'s picture");
                _views[(camera, kind)] = view = new View { Texture = texture, Size = size, Surfaces = new SurfaceSet(new Surface { Picture = texture }) };
            }
            try
            {
                _drawing = kind == Kind.Picture ? camera : null;
                host.Renderer.DrawInto(view.Texture, () =>
                {
                    camera.Apply(host.Renderer);
                    scene.Draw(editing, failed, what: Shown.World);
                });
                view.Drawn = true;
            }
            finally { (_drawing, scene.Unseen) = (null, null); }
        }
    }

    /// <summary>The cameras that fill a part of the window, and where, in pixels from the bottom left.</summary>
    private IEnumerable<(GameCamera Camera, (int X, int Y, int Width, int Height) Place)> Parts(Scene scene)
    {
        var (width, height) = host.Renderer.ViewSize;
        return scene.All<GameCamera>().Where(c => c.ShowsOn == CameraShowsOn.Window && !c.FillsWindow)
            .Select(c => (c, Place(c.Part, width, height))).Where(p => p.Item2 is { Width: > 0, Height: > 0 });
    }

    /// <summary>Neighbours share their edge whatever the size of the window, so there is never a gap between two halves.</summary>
    internal static (int X, int Y, int Width, int Height) Place(Vector4 part, int width, int height)
    {
        var (left, right) = (Edge(part.X, width), Edge(part.X + part.Z, width));
        var (bottom, top) = (Edge(part.Y, height), Edge(part.Y + part.W, height));
        return (left, bottom, right - left, top - bottom);

        static int Edge(float at, int all) => (int)MathF.Round(Math.Clamp(at, 0, 1) * all);
    }

    /// <summary>Lay the pictures of cameras that fill a part of the window over the world and under what is on the screen.</summary>
    public void DrawParts(Scene scene)
    {
        var depth = 999f;
        foreach (var (camera, place) in Parts(scene))
            if (_views.TryGetValue((camera, Kind.Part), out var view) && view.Drawn)
                host.Renderer.Ui.Draw(view.Texture, new Vector3(place.X + place.Width * 0.5f, place.Y + place.Height * 0.5f, depth--), new Vector2(place.Width, place.Height), layer: Menus.LowestLayer - 1);
    }

    /// <summary>What the camera asked for as <c>look</c> sees.</summary>
    public Texture? Look(GameCamera camera) => _views.TryGetValue((camera, Kind.Look), out var view) && view.Drawn ? host.Assets.Get(view.Texture) : null;

    /// <summary>A camera's picture as a thing in the scene. Its own is dark in it, as nothing can be drawn into what it shows.</summary>
    public void Draw(Renderer renderer, CameraPicture picture, Vector2 size)
    {
        var (camera, o) = (picture.Source, picture.Object);
        var view = camera is not null && camera != _drawing && _views.TryGetValue((camera, Kind.Picture), out var v) && v.Drawn ? v : null;
        if (picture.Scene.Is3D)
        {
            // The ground's shape stood up: its far side is the top.
            host.Surfaces.DrawFlat(Matrix4x4.CreateRotationX(MathF.PI / -2) * Matrix4x4.CreateScale(size.X, size.Y, 1) * o.World, view?.Surfaces ?? _dark);
            return;
        }
        renderer.Sprites.Draw(view?.Texture ?? host.Assets.White, o.WorldPosition, size * new Vector2(o.WorldScale.X, o.WorldScale.Y), color: view is null ? new Vector4(Dark, 1) : null,
            rotation: o.WorldTurn * MathF.PI / 180f, layer: picture.Layer);
    }

    private static readonly Vector3 Dark = new(0.03f, 0.03f, 0.04f);
    private readonly SurfaceSet _dark = new(new Surface { Color = Dark });
}
