# Moving and turning

In a 2D scene x goes right and y goes up, and a unit is about a pixel. In 3D a unit is about a metre, so divide the speeds here by about 50.

## Go in one direction

```csharp
public partial class Drifts : Behaviour
{
    public Vector3 Speed = new(100, 0, 0); // units in a second

    public override void Update(float seconds) => Object.Position += Speed * seconds;
}
```

Changing `Position` goes through walls. For what should stop at them, use `Move`:

## Go until there is a wall

```csharp
public partial class Bumps : Behaviour
{
    public float Speed = 100;

    // What collides moves in FixedUpdate, 60 times a second.
    public override void FixedUpdate(float seconds)
    {
        var hit = Object.Move(new Vector2(Speed * seconds, 0));
        if (hit.HasFlag(Blocked.X)) Speed = -Speed; // something to the left or right: turn around
    }
}
```

## Walk with the keys

**Player Control** does this and more. This is how it is done by hand, seen from above:

```csharp
public partial class WalksByHand : Behaviour
{
    public float Speed = 200;

    public override void FixedUpdate(float seconds)
    {
        var way = new Vector2(
            Input.Button("Right").Value - Input.Button("Left").Value,
            Input.Button("Up").Value - Input.Button("Down").Value);
        if (way.Length() > 1) way = Vector2.Normalize(way); // not faster at a slant
        Object.Move(way * Speed * seconds);
    }
}
```

## Go to a place and stop there

```csharp
public partial class GoesTo : Behaviour
{
    public Vector3 Place = new(300, 0, 0);
    public float Speed = 150;

    public override void Update(float seconds)
    {
        var way = Place - Object.Position;
        var step = Speed * seconds;
        if (way.Length() <= step) Object.Position = Place; // there
        else Object.Position += Vector3.Normalize(way) * step;
    }
}
```

## Go to and fro between places

```csharp
public partial class Patrols : Behaviour
{
    public List<Vector3> Places = [new(0, 0, 0), new(200, 0, 0), new(200, 100, 0)];
    public float Speed = 100;

    private int _next;

    public override void Update(float seconds)
    {
        if (Places.Count == 0) return;
        var way = Places[_next] - Object.Position;
        var step = Speed * seconds;
        if (way.Length() > step) { Object.Position += Vector3.Normalize(way) * step; return; }
        Object.Position = Places[_next];
        _next = (_next + 1) % Places.Count; // after the last comes the first
    }
}
```

## Follow somebody, softly

```csharp
public partial class Follows : Behaviour
{
    public string Who = "Player";
    public Vector3 Beside = new(-50, 30, 0);
    public float Quickness = 4;

    public override void Update(float seconds)
    {
        if (Scene.Find(Who) is not { } target) return;
        // A part of the way in each picture: quick when far, slow when near.
        var part = 1 - MathF.Exp(-Quickness * seconds);
        Object.Position = Vector3.Lerp(Object.Position, target.WorldPosition + Beside, part);
    }
}
```

## Bob up and down

```csharp
public partial class Bobs : Behaviour
{
    public float Height = 10;
    public float TimesInASecond = 0.5f;

    private Vector3 _middle;

    public override void Start() => _middle = Object.Position;

    public override void Update(float seconds)
    {
        var wave = MathF.Sin((float)Scene.Seconds * TimesInASecond * MathF.Tau); // -1 to 1
        Object.Position = _middle + new Vector3(0, wave * Height, 0);
    }
}
```

## Turn towards something

```csharp
public partial class LooksAt : Behaviour
{
    public string Who = "Player";

    // 2D: a picture that looks to the right when it is not turned.
    public override void Update(float seconds)
    {
        if (Scene.Find(Who) is not { } target) return;
        var way = target.WorldPosition - Object.WorldPosition;
        Object.Rotation.Z = MathF.Atan2(way.Y, way.X) * 180 / MathF.PI;
    }
}
```

In 3D, turning around is y: `Object.Rotation.Y = MathF.Atan2(way.X, way.Z) * 180 / MathF.PI`.

## Go where it looks

```csharp
public partial class FliesAhead : Behaviour
{
    public float Speed = 200;

    public override void Update(float seconds)
    {
        var ahead = Vector3.Transform(Vector3.UnitX, Object.WorldOrientation); // to its right side: ahead for a 2D picture
        Object.Position += ahead * Speed * seconds;
    }
}
```

## Grow and shrink

```csharp
public partial class Breathes : Behaviour
{
    public override void Update(float seconds)
    {
        var size = 1 + 0.1f * MathF.Sin((float)Scene.Seconds * 3);
        Object.Scale = new Vector3(size, size, 1);
    }
}
```
