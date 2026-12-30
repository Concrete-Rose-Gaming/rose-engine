# Health and fighting

## Health

For anything that can be hurt: the player, an enemy, a crate. After a hit nothing hurts it for a moment, or spikes would take everything at once.

```csharp
public partial class Health : Behaviour
{
    public int Most = 3;
    [DataTip("Seconds after a hit in which nothing hurts it.")]
    public float SafeTime = 0.8f;
    [DataTip("The scene starts again when this one dies. For the player.")]
    public bool RestartsScene;

    public int Now { get; private set; }
    private float _safe;

    public override void Start() => Now = Most;

    public override void Update(float seconds) => _safe -= seconds;

    public void Hurt(int by)
    {
        if (_safe > 0 || Now <= 0) return;
        _safe = SafeTime;
        Now -= by;
        if (Now > 0) return;
        if (RestartsScene) Scene.Load(Scene.Name);
        else Object.Destroy();
    }

    public void Heal(int by) => Now = Math.Min(Most, Now + by);
}
```

## Something that hurts

Spikes, fire, an enemy's body. It goes on hurting for as long as they touch.

```csharp
public partial class Hurts : Behaviour
{
    public int Damage = 1;

    private readonly List<SceneObject> _touching = [];

    public override void OnTouch(SceneObject other) => _touching.Add(other);
    public override void OnLeave(SceneObject other) => _touching.Remove(other);

    public override void Update(float seconds)
    {
        foreach (var other in _touching) other.Get<Health>()?.Hurt(Damage);
    }
}
```

## A potion

```csharp
public partial class Potion : Behaviour
{
    public int Heals = 1;
    public AssetId Sound;

    public override void OnTouch(SceneObject other)
    {
        // Left lying for later by somebody who is well.
        if (other.Get<Health>() is not { } health || other.Get<PlayerControl>() is null || health.Now >= health.Most) return;
        health.Heal(Heals);
        Audio.Play(Sound);
        Object.Destroy();
    }
}
```

## Shooting

This goes on the player, in 2D. `Shoot` is a control of your own: add it in **Project > Settings**, with a key or a mouse button. It shoots the way the
player looks. In a game whose player comes in at a **Player Start**, it aims at the pointer instead, online too.

```csharp
public partial class Shoots : Behaviour
{
    [DataTip("A prefab with a Bullet script.")]
    public string Shot = "Bullet";
    [DataTip("Shots in a second, while the button is held.")]
    public float Rate = 5;

    private float _wait;

    public override void Update(float seconds)
    {
        _wait -= seconds;
        if (_wait > 0 || !Input.Button("Shoot").IsDown) return;
        _wait = 1 / Rate;

        var here = Object.WorldPosition;
        var way = Object.Get<Sprite>() is { FlipX: true } ? -Vector3.UnitX : Vector3.UnitX;
        if (Player is { } me) way = new Vector3(me.PointsAt, here.Z) - here;
        if (way.Length() < 1) return;
        var bullet = Scene.Spawn(Shot, here).Get<Bullet>()!;
        (bullet.Way, bullet.From) = (Vector3.Normalize(way), Object);
    }
}
```

And this goes on the bullet: a small sprite with a **Ball Collider** that is not **Solid**, made into a prefab called `Bullet`.

```csharp
public partial class Bullet : Behaviour
{
    public float Speed = 900;
    public int Damage = 1;
    [DataTip("Seconds until it goes away by itself.")]
    public float Life = 2;

    [DataIgnore] public Vector3 Way = Vector3.UnitX;
    [DataIgnore] public SceneObject? From;

    public override void FixedUpdate(float seconds)
    {
        Life -= seconds;
        // Look ahead, or a fast one would jump over a thin wall.
        var step = Speed * seconds;
        if (Scene.Look(Object.WorldPosition, Way, step, except: From) is { } hit)
        {
            hit.Object.Get<Health>()?.Hurt(Damage);
            Object.Destroy();
            return;
        }
        Object.WorldPosition += Way * step;
        if (Life <= 0) Object.Destroy();
    }
}
```

## A dash

A burst of speed in the direction of the keys, for something with **Player Control**. Add `Dash` in **Project > Settings**.

```csharp
public partial class Dash : Behaviour
{
    public float Speed = 1200;
    public float Lasts = 0.15f;
    public float Rest = 0.6f;

    private float _left, _rest;
    private Vector3 _way;

    public override void FixedUpdate(float seconds)
    {
        _rest -= seconds;
        if (_rest <= 0 && Input.Button("Dash").TakePress())
        {
            var way = new Vector3(Input.Button("Right").Value - Input.Button("Left").Value, 0, 0);
            if (way != Vector3.Zero) (_way, _left, _rest) = (Vector3.Normalize(way), Lasts, Rest);
        }
        if (_left <= 0) return;
        _left -= seconds;
        Object.Move(_way * Speed * seconds); // stops at walls
    }
}
```
