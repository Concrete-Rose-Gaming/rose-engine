# Your first script, step by step

A coin that turns, is collected, counts, and comes back. Each step is the whole script, so you can paste any of them.

Begin with **New project** and the 2D starter, or any scene with an object called **Player** that has a **Player Control** and a collider. Then make an
object for the coin, and give it a **Sprite** and a **Ball Collider** with **Solid** off, so that it can be walked into.

## 1. It says hello

Choose **Project > New script**, call it `GoldCoin`, and add it to the coin with **+ Add component**.

```csharp
public partial class GoldCoin : Behaviour
{
    public override void Start()
    {
        Log.Info($"I am {Object.Name}");
    }
}
```

Press **Play**, and the **Console** shows the name of the object. `Start` runs once, when the object begins to play. `Object` is the object that the script
is on.

## 2. It turns

```csharp
public partial class GoldCoin : Behaviour
{
    public float TurnSpeed = 90;

    public override void Update(float seconds)
    {
        Object.Rotation.Z += TurnSpeed * seconds;
    }
}
```

`Update` runs once for each picture on the screen. `seconds` is how long the last one took, a very small number. Speed times time is how far, so it
turns 90 degrees in a second on every computer.

`TurnSpeed` is `public`, so it shows in the Inspector. Try another number there. Each coin can have its own.

## 3. It is collected

```csharp
public partial class GoldCoin : Behaviour
{
    public float TurnSpeed = 90;

    public override void Update(float seconds)
    {
        Object.Rotation.Z += TurnSpeed * seconds;
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return; // not the player
        Object.Destroy();
    }
}
```

`OnTouch` runs when something begins to touch the coin, and `other` is what did. `other.Get<PlayerControl>()` asks for a component, and gives `null` if
the object has none. So a rolling crate does not collect coins.

## 4. It counts

```csharp
public partial class GoldCoin : Behaviour
{
    public float TurnSpeed = 90;
    public int Worth = 1;
    public AssetId Sound; // choose one from Content in the Inspector

    public override void Update(float seconds)
    {
        Object.Rotation.Z += TurnSpeed * seconds;
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        var gold = Scene.Progress.Get("gold", 0); // 0 if there is none yet
        Scene.Progress.Set("gold", gold + Worth);
        Audio.Play(Sound);
        Object.Destroy();
    }
}
```

`Scene.Progress` is what the game remembers, also in the next scene and in saved games. To show it, make an object with a **Screen Text** and this script:

```csharp
public partial class GoldCounter : Behaviour
{
    public override void Update(float seconds)
    {
        Object.Get<ScreenText>()!.Text = $"Gold: {Scene.Progress.Get("gold", 0)}";
    }
}
```

The `!` says: I know that it has one.

## 5. It comes back

Instead of destroying the coin, hide it for a while.

```csharp
public partial class GoldCoin : Behaviour
{
    public float TurnSpeed = 90;
    public int Worth = 1;
    public AssetId Sound;
    public float ComesBackAfter = 5;

    private float _away; // private: not in the Inspector

    public override void Update(float seconds)
    {
        Object.Rotation.Z += TurnSpeed * seconds;
        _away -= seconds;
        Object.Get<Sprite>()!.Color.W = _away > 0 ? 0 : 1; // the last number of a colour is how solid it is
    }

    public override void OnTouch(SceneObject other)
    {
        if (_away > 0 || other.Get<PlayerControl>() is null) return;
        Scene.Progress.Set("gold", Scene.Progress.Get("gold", 0) + Worth);
        Audio.Play(Sound);
        _away = ComesBackAfter;
    }
}
```

Why not `Object.Active = false`? An object that is switched off runs no scripts, so nobody would switch it on again.

## When something is wrong

- A mistake in the script shows beside the **Save** button and in the **Console**, with its line. The game keeps the last version that worked.
- `Log.Info($"gold is {gold}")` shows what a script thinks. [Finding out what is wrong](../../docs/debugging.md) has more.

Next: [the tasks](index.md), one at a time.
