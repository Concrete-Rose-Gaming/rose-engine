# Touching, walls and physics

Two objects notice each other if both have a collider. One that is **Solid** stops what moves. Take the tick off for things to walk into: coins, doorways,
water. [Colliders and physics](../../docs/collision.md) explains it.

## Notice who comes and goes

```csharp
public partial class Doormat : Behaviour
{
    [DataIgnore] public int On;

    public override void OnTouch(SceneObject other)
    {
        On++;
        Log.Info($"{other.Name} came");
    }

    public override void OnLeave(SceneObject other)
    {
        On--;
        Log.Info($"{other.Name} left");
    }
}
```

## Do something as long as they touch

```csharp
public partial class Heals : Behaviour
{
    private readonly HashSet<SceneObject> _in = [];

    public override void OnTouch(SceneObject other) => _in.Add(other);
    public override void OnLeave(SceneObject other) => _in.Remove(other);

    public override void Update(float seconds)
    {
        foreach (var o in _in)
            if (o.Get<PlayerControl>() is not null) Debug.Value("being healed", o.Name);
    }
}
```

## Tell things apart

```csharp
public partial class Sorts : Behaviour
{
    [DataIgnore] public string Last = "";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null) Last = "a player";      // by what it has
        else if (other.Name.StartsWith("Crate")) Last = "a crate";         // by its name
        else if (other.Prefab == "Bullet") Last = "a bullet";              // by its prefab
        else Last = "something else";
    }
}
```

## Fall, and stand on the ground

```csharp
public partial class FallsDown : Behaviour
{
    public float Gravity = 1800;
    private float _speed;

    public override void FixedUpdate(float seconds)
    {
        _speed -= Gravity * seconds;
        var hit = Object.Walk(new Vector3(0, _speed * seconds, 0));
        if (hit.HasFlag(Blocked.Below)) _speed = 0; // it stands
        if (hit.HasFlag(Blocked.Above) && _speed > 0) _speed = 0; // it hit its head
    }
}
```

`Walk` is `Move` for things with feet: it follows slopes, and is taken along by a moving platform.

## Throw something

An object with a **Body** is moved by physics. A script changes its speed.

```csharp
public partial class Thrower : Behaviour
{
    public string Prefab = "Ball"; // with a Body and a Ball Collider
    public Vector3 Speed = new(400, 500, 0);

    public override void Update(float seconds)
    {
        if (!Input.Button("Throw").TakePress()) return;
        var ball = Scene.Spawn(Prefab, Object.WorldPosition + new Vector3(60, 0, 0));
        if (ball.Get<Body>() is { } body) body.Velocity = Speed;
    }
}
```

## Wind

```csharp
public partial class Wind : Behaviour
{
    public Vector3 Force = new(600, 0, 0); // how much faster in a second
    private readonly HashSet<SceneObject> _in = [];

    public override void OnTouch(SceneObject other) => _in.Add(other);
    public override void OnLeave(SceneObject other) => _in.Remove(other);

    public override void FixedUpdate(float seconds)
    {
        foreach (var o in _in)
            if (o.Get<Body>() is { } body) body.Velocity += Force * seconds;
    }
}
```

## An explosion

```csharp
public partial class Explodes : Behaviour
{
    public float Reach = 200;
    public float Strength = 800;

    public void Now()
    {
        foreach (var body in Scene.All<Body>())
        {
            var way = body.Object.WorldPosition - Object.WorldPosition;
            var far = way.Length();
            if (far < 0.001f || far > Reach) continue;
            body.Velocity += Vector3.Normalize(way) * Strength * (1 - far / Reach); // less when further away
        }
        Object.Destroy();
    }

    public override void OnTouch(SceneObject other) => Now();
}
```

## What is in front of it?

```csharp
public partial class Feeler : Behaviour
{
    public float Reach = 300;
    [DataIgnore] public string Sees = "";

    public override void Update(float seconds)
    {
        var seen = Scene.Look(Object.WorldPosition, Vector3.UnitX, Reach, except: Object);
        Sees = seen?.Object.Name ?? "nothing";
        var end = seen?.Point ?? Object.WorldPosition + Vector3.UnitX * Reach;
        Debug.Line(Object.WorldPosition, end); // seen only in the editor
    }
}
```

`seen` also has the `Distance`, and the `Normal`: which way the surface looks there. `Look` sees only what is solid.

## Turn around before the edge

```csharp
public partial class StaysOnTop : Behaviour
{
    public float Speed = 60;

    public override void FixedUpdate(float seconds)
    {
        var ahead = Object.WorldPosition + new Vector3(MathF.Sign(Speed) * 40, 0, 0);
        var ground = Scene.Look(ahead, -Vector3.UnitY, 60, except: Object);
        if (ground is null) Speed = -Speed; // nothing to stand on there
        var hit = Object.Walk(new Vector3(Speed * seconds, -200 * seconds, 0));
        if (hit.HasFlag(Blocked.X)) Speed = -Speed;
    }
}
```
