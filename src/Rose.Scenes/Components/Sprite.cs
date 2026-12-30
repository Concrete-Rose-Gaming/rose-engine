using System.Numerics;
using Rose.Assets;
using Rose.Data;
using Rose.Formats;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>A picture or animated sprite. With no picture chosen it is a plain coloured rectangle.</summary>
public sealed partial class Sprite : Behaviour
{
    [DataTip("A PNG or Aseprite file in Content. Leave empty for a plain rectangle.")]
    [DataKind(AssetKind.Sprite)] public AssetId Picture;
    [DataTip("Width and height when there is no picture.")]
    public Vector2 Size = new(64, 64);
    [DataTip("Multiplies the picture's colours; the last number is how solid it is.")]
    public Vector4 Color = Vector4.One;
    [DataTip("Higher layers are drawn over lower ones.")]
    public int Layer;
    public bool FlipX;
    [DataTip("The animation to play: a tag in the Aseprite file. Empty plays every frame.")]
    public string Animation = "";
    [DataTip("The animation while it is moving, if it has one of its own.")]
    public string MovingAnimation = "";

    private readonly Motion _motion = new();

    public override void Update(float seconds) => _motion.Update(Object.WorldPosition, seconds);

    private SpriteSheet? Sheet() =>
        Picture != default && Scene.Host.Assets.Manifest.Find(Picture) is { Kind: AssetKind.Sprite } ? Scene.Host.Assets.LoadSprite(Picture) : null;

    public override (Vector3 Min, Vector3 Max)? Bounds
    {
        get
        {
            var (size, pivot) = (Size, new Vector2(0.5f));
            if (Sheet() is { } sheet) (size, pivot) = (sheet.CanvasSize, new Vector2(FlipX ? 1 - sheet.Pivot.X : sheet.Pivot.X, 1 - sheet.Pivot.Y));
            else if (Texture() is { } t) size = new Vector2(t.Texture.Width, t.Texture.Height);
            return (new Vector3(-pivot * size, 0), new Vector3((Vector2.One - pivot) * size, 0));
        }
    }

    private (Handle<Gpu.Texture> Handle, Gpu.Texture Texture)? Texture()
    {
        var assets = Scene.Host.Assets;
        if (Picture == default || assets.Manifest.Find(Picture) is not { Kind: AssetKind.Texture }) return null;
        var handle = assets.LoadTexture(Picture);
        return (handle, assets.Get(handle));
    }

    public override void Draw(Renderer renderer)
    {
        var tint = new Vector4(new Vector3(Color.X, Color.Y, Color.Z) * Color.W, Color.W);
        var turn = Object.WorldTurn * MathF.PI / 180f;
        var scale = new Vector2(Object.WorldScale.X * (FlipX ? -1 : 1), Object.WorldScale.Y);
        if (Sheet() is { } sheet)
        {
            var frame = sheet.Frame(sheet.FrameAt(sheet.FindTag(_motion.Moving && MovingAnimation.Length > 0 ? MovingAnimation : Animation), Scene.Seconds));
            if (frame.IsEmpty) return;
            var pivot = sheet.Pivot * sheet.CanvasSize - frame.Offset;
            renderer.Sprites.Draw(frame.Texture, Object.WorldPosition, frame.Size * scale, frame.Uv, tint, turn,
                new Vector2(pivot.X / frame.Size.X, 1f - pivot.Y / frame.Size.Y), Layer);
        }
        else if (Texture() is { } t) renderer.Sprites.Draw(t.Handle, Object.WorldPosition, new Vector2(t.Texture.Width, t.Texture.Height) * scale, null, tint, turn, null, Layer);
        else renderer.Sprites.Draw(Scene.Host.Assets.White, Object.WorldPosition, Size * scale, null, tint, turn, null, Layer);
    }
}

/// <summary>Notices whether something is moving, whatever moves it.</summary>
internal sealed class Motion
{
    private Vector3? _last;
    private float _still = 1;

    public bool Moving => _still < 0.1f;

    public void Update(Vector3 position, float seconds)
    {
        // Positions change on fixed ticks, which not every drawn frame has: a short wait keeps it from flickering.
        _still = _last is { } last && Vector3.DistanceSquared(new(last.X, 0, last.Z), new(position.X, 0, position.Z)) > 1e-8f ? 0 : _still + seconds;
        _last = position;
    }
}
