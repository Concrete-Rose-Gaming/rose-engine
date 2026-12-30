using System.Numerics;
using Rose.Assets;
using Rose.Data;
using Rose.Formats;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>A picture or animated sprite. With no picture chosen it is a plain coloured rectangle.</summary>
public sealed partial class Sprite : Behaviour
{
    /// <summary>A PNG or Aseprite file in Content. Leave empty for a plain rectangle.</summary>
    [DataTip("A PNG or Aseprite file in Content. Leave empty for a plain rectangle.")]
    [DataKind(AssetKind.Sprite)] public AssetId Picture;
    /// <summary>Width and height when there is no picture.</summary>
    [DataTip("Width and height when there is no picture.")]
    public Vector2 Size = new(64, 64);
    /// <summary>Multiplies the picture's colours; the last number is how solid it is.</summary>
    [DataTip("Multiplies the picture's colours; the last number is how solid it is.")]
    public Vector4 Color = Vector4.One;
    /// <summary>Higher layers are drawn over lower ones.</summary>
    [DataTip("Higher layers are drawn over lower ones.")]
    public int Layer;
    /// <summary>Swap left and right.</summary>
    public bool FlipX;
    /// <summary>The animation to play: a tag in the Aseprite file. Empty plays every frame.</summary>
    [DataTip("The animation to play: a tag in the Aseprite file. Empty plays every frame.")]
    public string Animation = "";
    /// <summary>The animation while it is moving, if it has one of its own.</summary>
    [DataTip("The animation while it is moving, if it has one of its own.")]
    public string MovingAnimation = "";

    /// <summary>The animation while it goes at least as fast as FastSpeed, such as running.</summary>
    [DataTip("The animation while it goes at least as fast as FastSpeed, such as running.")]
    public string FastAnimation = "";
    /// <summary>In units per second.</summary>
    [DataTip("In units per second.")]
    public float FastSpeed = 200;
    /// <summary>The animation while it jumps or falls. It is played once, and stays at its end until it lands.</summary>
    [DataTip("The animation while it jumps or falls. It is played once, and stays at its end until it lands.")]
    public string AirAnimation = "";

    private readonly Motion _motion = new();
    [DataIgnore] private Once? _once;

    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds) => _motion.Update(Object, seconds);

    /// <summary>Play an animation once, in place of the others: an attack, a wave.</summary>
    /// <param name="stay">It stays at its end until <see cref="Stop"/>: lying down.</param>
    /// <param name="animation">The name of a tag in the sprite's file.</param>
    public void Play(string animation, bool stay = false)
    {
        if (Sheet() is not { } sheet) return;
        if (sheet.FindTag(animation) is { } tag) _once = new Once(animation, Scene.Seconds, SpriteAnimation.Length(sheet.Frames, tag), 0, stay);
        else Log.Warn($"The picture of {Object.Name} has no animation called '{animation}'");
    }

    /// <summary>Go back from what <see cref="Play"/> started, before it is over.</summary>
    public void Stop() => _once = null;

    /// <summary>The animation that <see cref="Play"/> started, or null when it is over.</summary>
    public string? Playing => _once is { } o && Scene.Seconds < o.End ? o.Clip : null;

    private int FrameOf(SpriteSheet sheet)
    {
        if (_once is { } once && !once.Over(Scene.Seconds)) return sheet.FrameAt(Whole(once.Clip), Scene.Seconds - once.Start);
        var name = _motion.Choose(Animation, MovingAnimation, FastAnimation, FastSpeed, AirAnimation);
        return name.Length > 0 && name == AirAnimation ? sheet.FrameAt(Whole(name), _motion.AirSeconds) : sheet.FrameAt(sheet.FindTag(name), Scene.Seconds);

        // One that would go on for ever is played once.
        SpriteTag? Whole(string tag) => sheet.FindTag(tag) is { } t ? t with { Repeat = Math.Max(1, t.Repeat) } : null;
    }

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
            var frame = sheet.Frame(FrameOf(sheet));
            if (frame.IsEmpty) return;
            var pivot = sheet.Pivot * sheet.CanvasSize - frame.Offset;
            renderer.Sprites.Draw(frame.Texture, Object.WorldPosition, frame.Size * scale, frame.Uv, tint, turn,
                new Vector2(pivot.X / frame.Size.X, 1f - pivot.Y / frame.Size.Y), Layer);
        }
        else if (Texture() is { } t) renderer.Sprites.Draw(t.Handle, Object.WorldPosition, new Vector2(t.Texture.Width, t.Texture.Height) * scale, null, tint, turn, null, Layer);
        else renderer.Sprites.Draw(Scene.Host.Assets.White, Object.WorldPosition, Size * scale, null, tint, turn, null, Layer);
    }
}
