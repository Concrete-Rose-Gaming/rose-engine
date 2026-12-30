# Levels

## A key and its door

The key goes into what the game remembers, so it still counts in the next scene.

```csharp
public partial class KeyItem : Behaviour
{
    public string Opens = "red door";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.Progress.Set("key to " + Opens, true);
        Object.Destroy();
    }
}
```

```csharp
public partial class LockedDoor : Behaviour
{
    public string Is = "red door";
    [DataTip("Where it goes when it opens, from where it stands.")]
    public Vector3 Slides = new(0, 200, 0);
    public float Seconds = 0.5f;

    private Vector3 _shut;
    private float _open;
    private bool _opening;

    public override void Start() => _shut = Object.Position;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null && Scene.Progress.Get("key to " + Is, false)) _opening = true;
    }

    public override void FixedUpdate(float seconds)
    {
        if (!_opening || _open >= 1) return;
        _open = MathF.Min(1, _open + seconds / Seconds);
        Object.Position = _shut + Slides * _open;
    }
}
```

## A plate that opens something

It switches off the object that it names while something stands on it. Give the plate a collider that is not **Solid**.

```csharp
public partial class Plate : Behaviour
{
    [DataTip("The object that goes away while the plate is down.")]
    public string Opens = "Gate";

    private readonly HashSet<SceneObject> _on = [];

    public override void OnTouch(SceneObject other) => Set(_on.Add(other));
    public override void OnLeave(SceneObject other) => Set(_on.Remove(other));

    private void Set(bool changed)
    {
        // FindTemplate also finds what is switched off.
        if (changed && Scene.FindTemplate(Opens) is { } gate) gate.Active = _on.Count == 0;
    }
}
```

## Checkpoints

`Checkpoint` goes on flags along the way and `ComesBack` on the player. Traps and pits call `ComesBack`.

```csharp
public partial class Checkpoint : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<ComesBack>() is { } player) player.To = Object.WorldPosition;
    }
}
```

```csharp
public partial class ComesBack : Behaviour
{
    [DataTip("Falling below this counts as lost.")]
    public float Lowest = -800;

    [DataIgnore] public Vector3 To;

    public override void Start() => To = Object.WorldPosition;

    public void Now() => Object.WorldPosition = To;

    public override void FixedUpdate(float seconds)
    {
        if (Object.WorldPosition.Y < Lowest) Now();
    }
}
```

## A teleporter

Two of them, each with the name of the other. After arriving, a player has to step off before it works again.

```csharp
public partial class Teleporter : Behaviour
{
    public string To = "Teleporter 2";

    private SceneObject? _arrived;

    public override void OnTouch(SceneObject other)
    {
        if (other == _arrived || other.Get<PlayerControl>() is null) return;
        if (Scene.Find(To) is not { } there || there.Get<Teleporter>() is not { } exit) return;
        exit._arrived = other;
        other.WorldPosition = there.WorldPosition;
    }

    public override void OnLeave(SceneObject other)
    {
        if (other == _arrived) _arrived = null;
    }
}
```

## A platform that falls

It shakes when somebody steps on it, falls, and comes back.

```csharp
public partial class FallingPlatform : Behaviour
{
    public float HoldsFor = 0.6f;
    public float ComesBackAfter = 3;

    private Vector3 _start;
    private float _time = -1; // below 0: nobody has stepped on it

    public override void Start() => _start = Object.Position;

    public override void OnTouch(SceneObject other)
    {
        if (_time < 0 && other.Get<PlayerControl>() is not null) _time = 0;
    }

    public override void FixedUpdate(float seconds)
    {
        if (_time < 0) return;
        _time += seconds;
        if (_time < HoldsFor) Object.Position = _start + new Vector3(MathF.Sin(_time * 60) * 2, 0, 0);
        else if (_time < HoldsFor + ComesBackAfter) Object.Position -= new Vector3(0, 700 * (_time - HoldsFor) * seconds, 0);
        else (Object.Position, _time) = (_start, -1);
    }
}
```

## On to the next scene

```csharp
public partial class NextScene : Behaviour
{
    public string Leads = "level 2";
    [DataTip("How many of these have to be collected first. 0 lets everybody through.")]
    public int Needs;
    public string Counts = "coins";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null || Scene.Progress.Get(Counts, 0) < Needs) return;
        Scene.Load(Leads);
    }
}
```
