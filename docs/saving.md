# Saved games

Set a **Button**'s **Does** to **Save Game** or **Load Game**, and the game can be saved, as in the starters' pause menus. No script is needed: a save is the
whole scene as it is at that moment, with everything the scripts remember, their private fields too. That goes for numbers, text, objects,
components, and lists of them.

```csharp
public partial class Checkpoint : Behaviour
{
    [DataIgnore] private float _shake;     // not worth saving
    [DataIgnore] private Dictionary<string, int> _names = []; // a save cannot hold it, so it is made again

    public override void Start() => Prepare();
    public override void OnLoaded() => Prepare(); // in place of Start, when a game is loaded

    private void Prepare() => _names = Scene.Objects.GroupBy(o => o.Name).ToDictionary(g => g.Key, g => g.Count());

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.SaveGame("checkpoint"); // LoadGame, HasGame, SavedGames and DeleteGame are there too
        _shake = 1;
    }

    public override void Update(float seconds) => _shake = MathF.Max(0, _shake - seconds);
}
```

## From one scene to the next

`Scene.Progress` remembers things while the player goes from scene to scene, and is part of every save:

```csharp
public partial class GoldPiece : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        Scene.Progress.Set("gold", Scene.Progress.Get("gold", 0) + 5);
        Object.Destroy();
    }
}
```

A button that does **New Game** forgets it.

## Where saves are

A finished game keeps them in the player's own folder on that computer. Those you make while playing in the editor are in the project, and
**Project > Delete saved games** clears them. A script that changed since loads what still fits.
