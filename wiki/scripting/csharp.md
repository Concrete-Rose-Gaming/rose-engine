# The C# you need

C# is a big language, and scripts need little of it. This page is that part.

## Everything at once

```csharp
public partial class Lesson : Behaviour
{
    // Things to remember. Each has a kind, a name, and what it begins with.
    public int Lives = 3;              // a whole number
    public float Speed = 2.5f;         // a number with a point: write the f
    public bool Awake = true;          // yes or no
    public string Greeting = "Hello";  // text
    public Vector3 Place = new(1, 2, 0); // three numbers: x, y and z
    private readonly List<string> _bag = ["rope", "lamp"]; // many of a kind

    public override void Start()
    {
        // A choice.
        if (Lives > 1 && Awake) Log.Info("ready");
        else if (Lives == 1) Log.Info("careful");
        else Log.Info("over");

        // Again and again.
        for (var i = 0; i < 3; i++) Log.Info($"number {i}"); // 0, 1, 2
        foreach (var thing in _bag) Log.Info(thing);

        // A list grows and shrinks. The first is number 0.
        _bag.Add("map");
        _bag.Remove("rope");
        Log.Info($"{_bag.Count} things, first the {_bag[0]}"); // 2 things, first the lamp

        // Your own methods.
        Say("friend");
        Lives = Half(Lives);
    }

    // Does something, and gives nothing back.
    private void Say(string who) => Log.Info($"{Greeting}, {who}");

    // Gives a whole number back.
    private int Half(int number)
    {
        return number / 2; // 3 / 2 is 1: whole numbers stay whole
    }
}
```

## Things by name

A dictionary finds what belongs to a word.

```csharp
public partial class PriceList : Behaviour
{
    private readonly Dictionary<string, int> _prices = new() { ["sword"] = 30, ["potion"] = 5 };

    public int PriceOf(string thing) => _prices.GetValueOrDefault(thing, 0); // 0 for what is not there

    public override void Start()
    {
        _prices["shield"] = 20;
        foreach (var (thing, price) in _prices) Log.Info($"{thing}: {price}");
    }
}
```

## Something that may not be there

`Scene.Find` and `Object.Get` give `null` when there is nothing. Using that stops the script with an error, so ask first:

```csharp
public partial class Careful : Behaviour
{
    public override void Start()
    {
        // Only if it is there, and then it is called player.
        if (Scene.Find("Player") is { } player) Log.Info($"the player is at {player.Position}");

        // Only if it is there, in one word: the question mark.
        Scene.Find("Lamp")?.Destroy();

        // Surely there: the exclamation mark. The script stops here if it is not.
        Object.Get<Sprite>()!.FlipX = true;
    }
}
```

## Choosing from a few

```csharp
public enum Mood { Calm, Angry, Asleep }

public partial class Moody : Behaviour
{
    public Mood Mood; // the Inspector shows the three to choose from

    public override void Start()
    {
        Object.Get<Sprite>()!.Color = Mood switch
        {
            Mood.Angry => new Vector4(1, 0.3f, 0.3f, 1),
            Mood.Asleep => new Vector4(0.5f, 0.5f, 0.8f, 1),
            _ => Vector4.One, // everything else
        };
    }
}
```

## If you know Lua

| Lua | C# |
| --- | --- |
| `local x = 5` | `var x = 5;` |
| `if a and not b then ... end` | `if (a && !b) { ... }` |
| `a ~= b` | `a != b` |
| `for i = 1, 3 do ... end` | `for (var i = 1; i <= 3; i++) { ... }` |
| `for _, v in ipairs(list) do ... end` | `foreach (var v in list) { ... }` |
| `function add(a, b) return a + b end` | `int Add(int a, int b) => a + b;` |
| `"gold: " .. gold` | `$"gold: {gold}"` |
| `nil` | `null` |
| `#list`, and the first is `list[1]` | `list.Count`, and the first is `list[0]` |
| `t = { sword = 30 }` | `new Dictionary<string, int> { ["sword"] = 30 }` |
| `-- a remark` | `// a remark` |
| `print(x)` | `Log.Info($"{x}");` |

The biggest difference: a name in C# has a kind for good. What began as a number can't become text, and a mistake like that shows when you save, not
when a player gets there.

## Small things that trip people up

- Every line that does something ends in `;`.
- `0.5` alone is another kind of number. Write `0.5f`.
- `=` puts something in, `==` asks whether two are the same.
- Capitals count: `Object.position` is not `Object.Position`.
- The class has the name of its file, and says `partial`.
