# Enemies

Going back and forth is in the 2D and 3D starters, as the script **Patrol**. These go further.

## One that chases what it sees

It waits until nothing solid is between it and the player, follows, and gives up when it has not seen them for a while. Give it a collider.

```csharp
public partial class Hunter : Behaviour
{
    public string Prey = "Player";
    public float Sight = 500;
    public float Speed = 140;
    [DataTip("Seconds it goes on after it lost sight.")]
    public float Remembers = 1.5f;

    private float _knows;
    private Vector3 _lastSeen;

    public override void FixedUpdate(float seconds)
    {
        _knows -= seconds;
        if (Scene.Find(Prey) is { } prey && Sees(prey)) (_knows, _lastSeen) = (Remembers, prey.WorldPosition);
        if (_knows <= 0) return;
        var way = _lastSeen - Object.WorldPosition;
        var step = Speed * seconds;
        if (way.Length() > step) Object.Move(Vector3.Normalize(way) * step);
    }

    private bool Sees(SceneObject prey) =>
        Scene.Look(Object.WorldPosition, prey.WorldPosition - Object.WorldPosition, Sight, except: Object)?.Object == prey;
}
```

It walks straight at the player, and slides along walls. It does not find its way around a maze.

## One that keeps its distance and shoots

It uses the `Bullet` of [Health and fighting](fighting.md).

```csharp
public partial class Archer : Behaviour
{
    public string Prey = "Player";
    public string Shot = "Bullet";
    public float Sight = 600;
    public float Likes = 300;
    public float Speed = 90;
    public float SecondsBetween = 1.2f;

    private float _wait;

    public override void FixedUpdate(float seconds)
    {
        _wait -= seconds;
        if (Scene.Find(Prey) is not { } prey) return;
        var way = prey.WorldPosition - Object.WorldPosition;
        var distance = way.Length();
        if (distance > Sight || distance < 1) return;
        way /= distance;

        // Closer when far away, back when too near, and still in between.
        if (MathF.Abs(distance - Likes) > 40) Object.Move(way * MathF.Sign(distance - Likes) * Speed * seconds);

        if (_wait > 0) return;
        _wait = SecondsBetween;
        var bullet = Scene.Spawn(Shot, Object.WorldPosition).Get<Bullet>()!;
        (bullet.Way, bullet.From) = (way, Object);
    }
}
```

## Waves

Put this on an empty object. It lets out a wave, waits until all of it is gone, and sends a bigger one. Other scripts can read `Wave`.

```csharp
public partial class Waves : Behaviour
{
    [DataTip("The prefab to send.")]
    public string Enemy = "Enemy";
    public int First = 3;
    public int MoreEachTime = 2;
    public float Pause = 2;
    [DataTip("How far from this object they come out.")]
    public float Around = 300;

    public int Wave { get; private set; }
    private readonly List<SceneObject> _alive = [];
    private float _wait;

    public override void Update(float seconds)
    {
        _alive.RemoveAll(o => o.Destroyed);
        if (_alive.Count > 0) { _wait = Pause; return; }
        _wait -= seconds;
        if (_wait > 0) return;

        var many = First + MoreEachTime * Wave++;
        for (var i = 0; i < many; i++)
        {
            var (y, x) = MathF.SinCos(MathF.Tau * i / many);
            _alive.Add(Scene.Spawn(Enemy, Object.WorldPosition + new Vector3(x, y, 0) * Around));
        }
        Log.Info($"Wave {Wave}: {many}");
    }
}
```
