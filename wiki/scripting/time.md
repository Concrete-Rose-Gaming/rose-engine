# Time and chance

Time is counted in seconds. `Update` is told how long it was since the last picture, and `Scene.Seconds` is how long the scene has been playing.

## Do something after a while

```csharp
public partial class Fuse : Behaviour
{
    public float Seconds = 2;

    public override void Update(float seconds)
    {
        if (Seconds <= 0) return; // it is over
        Seconds -= seconds;
        if (Seconds <= 0) Log.Info("bang"); // just now
    }
}
```

## Do something again and again

```csharp
public partial class Ticks : Behaviour
{
    public float Every = 0.5f;
    [DataIgnore] public int Count;

    private float _wait;

    public override void Update(float seconds)
    {
        _wait += seconds;
        while (_wait >= Every) // while, not if: a slow picture may be worth two
        {
            _wait -= Every;
            Count++;
        }
    }
}
```

## Not too often

```csharp
public partial class Whistle : Behaviour
{
    public AssetId Sound;
    public float Rest = 1;

    private double _next;

    public override void Update(float seconds)
    {
        if (!Input.Button("Whistle").TakePress() || Scene.Seconds < _next) return;
        _next = Scene.Seconds + Rest;
        Audio.Play(Sound);
    }
}
```

## Steps, one after the other

```csharp
public partial class Traffic : Behaviour
{
    [DataIgnore] public string Shows = "";
    private readonly (string Light, float Seconds)[] _steps = [("green", 5), ("yellow", 1), ("red", 4)];
    private int _step;
    private float _left;

    public override void Start() => Go(0);

    public override void Update(float seconds)
    {
        _left -= seconds;
        if (_left <= 0) Go((_step + 1) % _steps.Length);
    }

    private void Go(int step)
    {
        _step = step;
        (Shows, _left) = _steps[step];
    }
}
```

## From here to there in a given time

```csharp
public partial class SlidesOpen : Behaviour
{
    public Vector3 By = new(0, 120, 0);
    public float Seconds = 0.8f;

    private Vector3 _from;
    private float _time;

    public override void Start() => _from = Object.Position;

    public override void Update(float seconds)
    {
        if (_time >= Seconds) return;
        _time += seconds;
        var part = Math.Clamp(_time / Seconds, 0, 1); // 0 at the start, 1 at the end
        part = part * part * (3 - 2 * part);          // begins and ends gently
        Object.Position = _from + By * part;
    }
}
```

## Slow motion for one object

There is no switch for the speed of the whole game. A script can go slower by itself:

```csharp
public partial class Slowed : Behaviour
{
    public float Pace = 0.3f; // 1 is the usual
    public float Speed = 100;

    public override void Update(float seconds)
    {
        seconds *= Pace;
        Object.Position.X += Speed * seconds;
    }
}
```

## Chance

```csharp
public partial class Dice : Behaviour
{
    public override void Start()
    {
        var eyes = Random.Shared.Next(1, 7);           // 1 to 6: the last number is never reached
        var part = Random.Shared.NextSingle();         // 0 to 1
        var between = 50 + part * 100;                 // 50 to 150
        var lucky = Random.Shared.NextSingle() < 0.2f; // one time in five
        string[] names = ["Ann", "Bo", "Cy"];
        var name = names[Random.Shared.Next(names.Length)];
        Random.Shared.Shuffle(names);                  // mixes them
        Log.Info($"{eyes}, {between:0}, {lucky}, {name}, {string.Join(" ", names)}");
    }
}
```

## Some more often than others

```csharp
public partial class Loot : Behaviour
{
    private readonly (string Prefab, int Weight)[] _table = [("Gold", 70), ("Potion", 25), ("Sword", 5)];

    public string Draw()
    {
        var number = Random.Shared.Next(_table.Sum(t => t.Weight)); // 0 to 99
        foreach (var (prefab, weight) in _table)
        {
            if (number < weight) return prefab;
            number -= weight;
        }
        return _table[0].Prefab;
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.Spawn(Draw(), Object.WorldPosition);
        Object.Destroy();
    }
}
```
