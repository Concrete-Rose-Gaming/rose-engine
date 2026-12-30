using System.Numerics;
using Rose.Assets;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// Many small pictures that come out of the object, drift and go: fire, smoke, sparks, snow. They leave along its up direction,
/// so turn the object to aim them. A script can let some out at once with <see cref="Emit(int)"/>.
/// </summary>
public sealed partial class Particles : Behaviour
{
    /// <summary>A PNG file in Content. Leave empty for a soft dot.</summary>
    [DataTip("A PNG file in Content. Leave empty for a soft dot.")]
    [DataKind(AssetKind.Texture)] public AssetId Picture;
    /// <summary>Off lets no more out. Those that are out already go on.</summary>
    [DataTip("Off lets no more out. Those that are out already go on.")]
    public bool On = true;
    /// <summary>How many come out in a second.</summary>
    [DataTip("How many come out in a second.")]
    public float Rate = 20;
    /// <summary>How many come out at once when it starts: for a bang, with a Rate of 0.</summary>
    [DataTip("How many come out at once when it starts: for a bang, with a Rate of 0.")]
    public int Burst;
    /// <summary>When it starts, it is as if it had been on for a while: for snow and fog, which are there already.</summary>
    [DataTip("When it starts, it is as if it had been on for a while: for snow and fog, which are there already.")]
    public bool StartFull;
    /// <summary>How long each one lasts, in seconds.</summary>
    [DataTip("How long each one lasts, in seconds.")]
    public float Life = 1.5f;
    /// <summary>How much they differ from each other in how long they last, how fast and how big they are.</summary>
    [DataRange(0, 1)] [DataTip("How much they differ from each other in how long they last, how fast and how big they are.")]
    public float Variety = 0.3f;
    /// <summary>They come out anywhere in a box of this size. 0, 0, 0 is one point.</summary>
    [DataTip("They come out anywhere in a box of this size. 0, 0, 0 is one point.")]
    public Vector3 Area;
    /// <summary>How fast they come out, in units per second. Around 150 suits a 2D scene, around 2 a 3D one.</summary>
    [DataTip("How fast they come out, in units per second. Around 150 suits a 2D scene, around 2 a 3D one.")]
    public float Speed = 2;
    /// <summary>How far from straight up they may go, in degrees. 0 is a jet, 180 is every way.</summary>
    [DataRange(0, 180)] [DataTip("How far from straight up they may go, in degrees. 0 is a jet, 180 is every way.")]
    public float Spread = 20;
    /// <summary>How fast they fall, in units per second per second. Below 0 they rise.</summary>
    [DataTip("How fast they fall, in units per second per second. Below 0 they rise.")]
    public float Gravity;
    /// <summary>How soon the air stops them. 0 is not at all.</summary>
    [DataRange(0, 10)] [DataTip("How soon the air stops them. 0 is not at all.")]
    public float Drag;
    /// <summary>Degrees per second. Each one turns this way or the other.</summary>
    [DataTip("Degrees per second. Each one turns this way or the other.")]
    public float Turning;
    /// <summary>How big they are when they come out.</summary>
    [DataTip("How big they are when they come out.")]
    public float Size = 0.3f;
    /// <summary>How big they are when they go.</summary>
    [DataTip("How big they are when they go.")]
    public float EndSize = 0.3f;
    /// <summary>Their colour when they come out. The last number is how solid they are.</summary>
    [DataTip("Their colour when they come out. The last number is how solid they are.")]
    public Vector4 Color = Vector4.One;
    /// <summary>Their colour when they go.</summary>
    [DataTip("Their colour when they go.")]
    public Vector4 EndColor = new(1, 1, 1, 0);
    /// <summary>They add their light to what is behind them, as fire, sparks and magic do. Smoke and snow cover it.</summary>
    [DataTip("They add their light to what is behind them, as fire, sparks and magic do. Smoke and snow cover it.")]
    public bool Shine;
    /// <summary>They stay where they came out when the object moves on, as smoke does. Off, they move and turn with it.</summary>
    [DataTip("They stay where they came out when the object moves on, as smoke does. Off, they move and turn with it.")]
    public bool StayBehind = true;
    /// <summary>Takes the object out of the scene when the last one is gone and no more come. For a bang that a script spawns.</summary>
    [DataTip("Takes the object out of the scene when the last one is gone and no more come. For a bang that a script spawns.")]
    public bool RemoveWhenDone;
    /// <summary>2D: higher layers are drawn over lower ones.</summary>
    [DataTip("2D: higher layers are drawn over lower ones.")]
    public int Layer = 5;

    /// <summary>More than this are never out at once.</summary>
    private const int Most = 5000;

    private struct One
    {
        public Vector3 Position, Velocity;
        public float Age, Life, Scale, Turn, Turning;
    }

    [DataIgnore] private One[] _all = [];
    [DataIgnore] private int _count;
    [DataIgnore] private SpriteInstance[] _drawn = [];
    [DataIgnore] private Vector3? _last;
    private float _due;
    private bool _began;

    /// <summary>How many are out now.</summary>
    public int Count => _count;

    internal Vector3 PlaceOf(int i) => StayBehind ? _all[i].Position : Vector3.Transform(_all[i].Position, Object.World);

    /// <summary>Let some out now, whether it is <see cref="On"/> or not.</summary>
    /// <param name="count">How many.</param>
    public void Emit(int count) => Emit(count, 0, 1);

    private void Emit(int count, float seconds, float first)
    {
        count = Math.Min(count, Most - _count);
        if (count <= 0) return;
        if (_count + count > _all.Length) Array.Resize(ref _all, Math.Min(Most, Math.Max(_all.Length * 2, _count + count)));
        var world = StayBehind ? Object.World : Matrix4x4.Identity;
        var now = Object.WorldPosition;
        var random = Random.Shared;
        // Sizes and speeds are in the object's units, so a bigger object has a bigger fire.
        var scale = StayBehind ? Grown(Object.WorldScale) : 1;
        for (var i = 0; i < count; i++)
        {
            var from = new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, Scene.Is3D ? random.NextSingle() - 0.5f : 0) * Area;
            var one = new One
            {
                Position = Vector3.Transform(from, world),
                Velocity = Vector3.TransformNormal(Direction(random) * Speed * Vary(random), world),
                Life = MathF.Max(0.01f, Life * Vary(random)),
                Scale = scale * Vary(random),
                Turn = Turning == 0 ? 0 : random.NextSingle() * MathF.Tau,
                Turning = Turning * MathF.PI / 180f * (random.NextSingle() * 2 - 1),
            };
            if (seconds > 0)
            {
                // Spread over the time since the last frame, and over the way the object has gone in it: a fast thing leaves an even trail.
                var ago = seconds * (1 - (i + first) / count);
                if (StayBehind && _last is { } last) one.Position += (last - now) * (ago / seconds);
                Step(ref one, ago);
            }
            _all[_count++] = one;
        }
    }

    private float Vary(Random random) => 1 + (random.NextSingle() * 2 - 1) * Math.Clamp(Variety, 0, 1) * 0.9f;
    private static float Grown(Vector3 scale) => (MathF.Abs(scale.X) + MathF.Abs(scale.Y) + MathF.Abs(scale.Z)) / 3;

    private Vector3 Direction(Random random)
    {
        var spread = Math.Clamp(Spread, 0, 180) * MathF.PI / 180f;
        if (!Scene.Is3D)
        {
            var (across, up) = MathF.SinCos((random.NextSingle() * 2 - 1) * spread);
            return new(across, up, 0);
        }
        var y = 1 - random.NextSingle() * (1 - MathF.Cos(spread));
        var (sin, cos) = MathF.SinCos(random.NextSingle() * MathF.Tau);
        var side = MathF.Sqrt(MathF.Max(0, 1 - y * y));
        return new(cos * side, y, sin * side);
    }

    private void Step(ref One one, float seconds)
    {
        one.Age += seconds;
        one.Velocity.Y -= Gravity * seconds;
        if (Drag > 0) one.Velocity *= MathF.Exp(-Drag * seconds);
        one.Position += one.Velocity * seconds;
        one.Turn += one.Turning * seconds;
    }

    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds)
    {
        Run(seconds);
        if (RemoveWhenDone && _count == 0 && _began && (!On || Rate <= 0)) Object.Destroy();
    }

    /// <summary>Time goes on: also in the editor, to see them while they are made.</summary>
    internal void Run(float seconds)
    {
        for (var i = 0; i < _count; i++)
        {
            Step(ref _all[i], seconds);
            // The last one takes the place of one that is over.
            if (_all[i].Age >= _all[i].Life) _all[i--] = _all[--_count];
        }
        if (!_began)
        {
            _began = true;
            if (On) Emit(Burst);
            if (On && StartFull && Rate > 0)
                for (var (i, steps) = (0, 100); i < steps; i++) Run(Math.Clamp(Life, 0, 60) * 1.5f / steps);
        }
        if (On && Rate > 0 && seconds > 0)
        {
            _due = MathF.Min(_due + Rate * seconds, Most);
            var count = (int)_due;
            _due -= count;
            Emit(count, seconds, 0.5f);
        }
        _last = Object.WorldPosition;
    }

    /// <summary>As if it had never begun.</summary>
    internal void Restart() => (_count, _due, _began, _last) = (0, 0, false, null);

    public override void Draw(Renderer renderer)
    {
        if (_count == 0) return;
        if (_drawn.Length < _count) _drawn = new SpriteInstance[_all.Length];
        var grown = StayBehind ? 1 : Grown(Object.WorldScale);
        var middle = Vector3.Zero;
        for (var i = 0; i < _count; i++)
        {
            ref readonly var one = ref _all[i];
            var gone = one.Age / one.Life;
            var color = Vector4.Lerp(Color, EndColor, gone);
            color.W *= MathF.Min(1, gone * 12); // none comes out of nothing
            var place = PlaceOf(i);
            middle += place;
            _drawn[i] = new SpriteInstance
            {
                Position = place, Rotation = one.Turn, Size = new Vector2(MathF.Max(0, float.Lerp(Size, EndSize, gone)) * one.Scale * grown), Origin = new(0.5f), Uv = SpriteBatch.FullUv,
                Color = new(new Vector3(color.X, color.Y, color.Z) * color.W, Shine ? 0 : color.W),
            };
        }
        var assets = Scene.Host.Assets;
        var texture = Picture != default && assets.Manifest.Find(Picture) is { Kind: AssetKind.Texture } ? assets.LoadTexture(Picture) : assets.Dot;
        var all = _drawn.AsSpan(0, _count);
        if (Scene.Is3D) renderer.Billboards.Draw(texture, all, middle / _count, sort: !Shine);
        else
            foreach (ref readonly var p in all) renderer.Sprites.Draw(texture, p.Position with { Z = Object.WorldPosition.Z }, p.Size, null, p.Color, p.Rotation, null, Layer);
    }
}
