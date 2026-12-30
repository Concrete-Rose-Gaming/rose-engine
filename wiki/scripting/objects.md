# Objects and components

An object has a name, a place, and components. A script is a component too, so it can reach the others.

## Change another component of the object

```csharp
public partial class TurnsRed : Behaviour
{
    private Sprite? _sprite;

    public override void Start() => _sprite = Object.Get<Sprite>(); // look once, and remember

    public override void Update(float seconds)
    {
        if (_sprite is null) return;
        var red = Scene.Seconds % 2 < 1; // one second yes, one second no
        _sprite.Color = red ? new Vector4(1, 0.3f, 0.3f, 1) : Vector4.One;
    }
}
```

## Find objects

```csharp
public partial class FindsThings : Behaviour
{
    public override void Start()
    {
        var player = Scene.Find("Player");           // the first with this name, or null
        var sprites = Scene.All<Sprite>().Count();   // every component of a kind
        var crates = Scene.Objects.Where(o => o.Active && o.Name.StartsWith("Crate")).ToList();
        Log.Info($"{player?.Name}, {sprites} sprites, {crates.Count} crates");
    }
}
```

## The nearest one

```csharp
public partial class FindsNearest : Behaviour
{
    public SceneObject? Nearest() => Scene.All<BoxCollider>()
        .Select(c => c.Object)
        .Where(o => o != Object)
        .MinBy(o => Vector3.Distance(o.WorldPosition, Object.WorldPosition));

    public override void Update(float seconds)
    {
        if (Nearest() is { } o) Debug.Line(Object.WorldPosition, o.WorldPosition); // seen only in the editor
    }
}
```

## Talk to another script

A script can use what is `public` in another.

```csharp
public partial class Lantern : Behaviour
{
    public bool Lit;

    public void Light()
    {
        Lit = true;
        Log.Info($"{Object.Name} is lit");
    }
}
```

```csharp
public partial class LightsAll : Behaviour
{
    public override void Start()
    {
        foreach (var lantern in Scene.All<Lantern>()) lantern.Light();
    }
}
```

## Make something

A [prefab](../../docs/objects.md) is an object kept for making more of it.

```csharp
public partial class Fountain : Behaviour
{
    public string Prefab = "Drop";
    public float InASecond = 5;

    private float _wait;

    public override void Update(float seconds)
    {
        _wait -= seconds;
        if (_wait > 0) return;
        _wait = 1 / InASecond;
        var drop = Scene.Spawn(Prefab, Object.WorldPosition);
        drop.Scale *= 0.5f + Random.Shared.NextSingle(); // change it as you like
    }
}
```

## Make a whole row, or a grid

```csharp
public partial class Wall : Behaviour
{
    public string Prefab = "Brick";
    public int Across = 6;
    public int Up = 3;
    public Vector2 Size = new(64, 32);

    public override void Start()
    {
        for (var y = 0; y < Up; y++)
            for (var x = 0; x < Across; x++)
                Scene.Spawn(Prefab, Object.WorldPosition + new Vector3(x * Size.X, y * Size.Y, 0));
    }
}
```

## Make one without a prefab

```csharp
public partial class MakesABox : Behaviour
{
    public override void Start()
    {
        var box = Scene.Add("Box");
        box.Position = Object.WorldPosition + new Vector3(100, 0, 0);
        box.Add(new Sprite { Size = new(40, 40), Color = new(0.4f, 0.7f, 1, 1) });
        box.Add(new BoxCollider { Size = new(40, 40, 1) });
    }
}
```

## Remove something, now or later

```csharp
public partial class GoesAway : Behaviour
{
    public float After = 3;

    public override void Update(float seconds)
    {
        After -= seconds;
        if (After <= 0) Object.Destroy(); // with all that hangs on it
    }
}
```

An object that another script remembers may be gone by now. `Destroyed` tells: `if (_target is null || _target.Destroyed) return;`

## Carry something

```csharp
public partial class Carries : Behaviour
{
    public float Reach = 80;
    private SceneObject? _held;

    public override void Update(float seconds)
    {
        if (!Input.Button("Use").TakePress()) return;
        if (_held is { Destroyed: false })
        {
            _held.SetParent(null); // it stays where it is
            _held = null;
            return;
        }
        _held = Scene.Objects.FirstOrDefault(o => o.Name == "Crate" && Vector3.Distance(o.WorldPosition, Object.WorldPosition) < Reach);
        _held?.SetParent(Object); // from now on it moves and turns along
    }
}
```

## Hide and show

```csharp
public partial class Blinks : Behaviour
{
    public string What = "Sign";
    private SceneObject? _what;

    public override void Start() => _what = Scene.FindTemplate(What); // finds those that are switched off too

    public override void Update(float seconds)
    {
        if (_what is not null) _what.Active = Scene.Seconds % 1 < 0.5;
    }
}
```

What is not active is not seen, not touched, and runs no scripts. So a script can't switch its own object on again.
