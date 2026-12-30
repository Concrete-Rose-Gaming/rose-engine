# Making it feel good

## A camera that shakes

On the object with the **Game Camera**. Any script shakes it with `Scene.All<Shake>().FirstOrDefault()?.Add(0.5f)`. It tilts the camera, so it gets along
with **Follow**. Leave it off a 3D camera that the player turns.

```csharp
public partial class Shake : Behaviour
{
    [DataTip("Degrees at its strongest.")]
    public float Most = 4;
    [DataTip("How soon it is over: 2 is half a second.")]
    public float Calms = 2;

    private float _now;
    private float _straight;

    public override void Start() => _straight = Object.Rotation.Z;

    public void Add(float strength) => _now = MathF.Min(1, _now + strength);

    public override void Update(float seconds)
    {
        _now = MathF.Max(0, _now - Calms * seconds);
        var t = (float)Scene.Seconds;
        // Squared, so small knocks stay small. Two waves that never meet look like chance.
        Object.Rotation.Z = _straight + Most * _now * _now * (MathF.Sin(t * 71) + MathF.Sin(t * 113)) / 2;
    }
}
```

## A white flash when hit

On something with a **Sprite** and the `Health` of [Health and fighting](fighting.md). A colour above 1 is brighter than the picture.

```csharp
public partial class FlashWhenHurt : Behaviour
{
    public Vector4 Flash = new(4, 4, 4, 1);

    private int _before;
    private float _left;
    private Vector4 _usual;

    public override void Start()
    {
        _usual = Object.Get<Sprite>()!.Color;
        _before = int.MinValue;
    }

    public override void Update(float seconds)
    {
        var now = Object.Get<Health>()!.Now;
        if (now < _before) _left = 0.1f;
        _before = now;
        _left -= seconds;
        Object.Get<Sprite>()!.Color = _left > 0 ? Flash : _usual;
    }
}
```

## Squash and stretch

It lands flat and jumps long. On something with **Player Control**, 2D or 3D.

```csharp
public partial class Squash : Behaviour
{
    public float Amount = 0.25f;

    private bool _wasInAir;
    private float _now;
    private Vector3 _size;

    public override void Start() => _size = Object.Scale;

    public override void Update(float seconds)
    {
        if (_wasInAir != Object.InTheAir) _now = Object.InTheAir ? Amount : -Amount;
        _wasInAir = Object.InTheAir;
        _now *= MathF.Exp(-10 * seconds);
        Object.Scale = _size * new Vector3(1 - _now, 1 + _now, 1 - _now);
    }
}
```

The collider grows with the object, so keep the amount small.

## Fading in from black

On a **Panel** whose **Size** is 0, 0, which fills the screen, with a high **Layer**. `Out` fades to black and then goes to another scene.

```csharp
public partial class Fade : Behaviour
{
    public float Seconds = 0.5f;

    private float _dark = 1;
    private string? _next;

    public void Out(string scene) => _next = scene;

    public override void Update(float seconds)
    {
        _dark = Math.Clamp(_dark + (_next is null ? -seconds : seconds) / Seconds, 0, 1);
        Object.Get<Panel>()!.Color = new Vector4(0, 0, 0, _dark);
        if (_next is not null && _dark >= 1) Scene.Load(_next);
    }
}
```

## Sounds that do not tire

The same sound at the same pitch every time is what makes footsteps and coins annoying.

```csharp
public partial class Coin : Behaviour
{
    public AssetId Sound;

    // Coins that follow quickly on each other climb a scale.
    private static double _last;
    private static int _step;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        _step = Scene.Seconds - _last is >= 0 and < 1 ? Math.Min(_step + 1, 12) : 0;
        _last = Scene.Seconds;
        Audio.Play(Sound, pitch: MathF.Pow(2, _step / 12f));
        Object.Destroy();
    }
}
```
