# Score, menus, sound and scenes

## Remember something

`Scene.Progress` holds numbers, words, and yes or no. It goes along to the next scene and into saved games.

```csharp
public partial class Remembers : Behaviour
{
    public override void Start()
    {
        var progress = Scene.Progress;
        progress.Set("score", progress.Get("score", 0) + 10); // 0 if there is none yet
        progress.Set("name", "Rose");
        progress.Set("met the king", true);

        if (progress.Get("met the king", false)) Log.Info($"{progress.Get("name", "?")} has {progress.Get("score", 0)}");
        if (progress.Has("name")) progress.Forget("name");
    }
}
```

## The best score

```csharp
public partial class BestScore : Behaviour
{
    // On an object with a Screen Text.
    public override void Update(float seconds)
    {
        var score = Scene.Progress.Get("score", 0);
        if (score > Scene.Progress.Get("best", 0)) Scene.Progress.Set("best", score);
        Object.Get<ScreenText>()!.Text = $"{score} (best {Scene.Progress.Get("best", 0)})";
    }
}
```

It is there again when the player goes on from a saved game. **New Game** begins with nothing.

## Text on the screen, and in the scene

```csharp
public partial class SaysHowFar : Behaviour
{
    public override void Update(float seconds)
    {
        var text = $"{Object.WorldPosition.X:0} units";      // 0 is without what comes after the point
        if (Object.Get<ScreenText>() is { } onScreen) onScreen.Text = text; // stays in its corner
        if (Object.Get<Label>() is { } inScene) inScene.Text = text;       // moves with the object
    }
}
```

## Ask before leaving

```csharp
public partial class AsksFirst : Behaviour
{
    public string Menu = "Sure?"; // an object with a Menu, and buttons that hang on it

    public override void Update(float seconds)
    {
        if (Input.Button("Leave").TakePress() && Scene.OpenedMenu is null) Scene.OpenMenu(Menu);
    }
}
```

```csharp
public partial class SaysYes : Behaviour
{
    // On a button in that menu.
    public override void OnPress()
    {
        Scene.CloseMenu();
        Scene.Load("title");
    }
}
```

## Stop the game, and go on

```csharp
public partial class StopsTime : Behaviour
{
    public override bool RunsWhilePaused => true; // or it could never go on again

    public override void Update(float seconds)
    {
        if (Input.Button("Pause").TakePress()) Scene.Paused = !Scene.Paused;
    }
}
```

A **Menu** with **Escape** and **Pauses** does it without a script.

## Sounds and music

```csharp
public partial class Jukebox : Behaviour
{
    public AssetId Click;
    public AssetId Rain;
    public AssetId Song;
    private Playing _rain;

    public override void Start()
    {
        Audio.PlayMusic(Song, volume: 0.6f, fade: 2);  // the music before it fades out
        _rain = Audio.Play(Rain, loop: true, fadeIn: 1);
    }

    public override void Update(float seconds)
    {
        if (Input.Button("Click").TakePress()) Audio.Play(Click, pitch: 0.9f + Random.Shared.NextSingle() * 0.2f);
        if (Input.Button("Inside").TakePress()) Audio.SetVolume(_rain, 0.2f);
        if (Input.Button("Stop").TakePress()) Audio.Stop(_rain, fadeOut: 1);
    }
}
```

## Another scene

```csharp
public partial class Exit : Behaviour
{
    public string To = "level 2";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.Progress.Set("came from", Scene.Name);
        Scene.Load(To); // Scene.Load(Scene.Name) begins this one again
    }
}
```

## Save, and go on later

```csharp
public partial class QuickSave : Behaviour
{
    public override void Update(float seconds)
    {
        if (Input.Button("Save").TakePress() && Scene.SaveGame("quick")) Log.Info("saved");
        if (Input.Button("Load").TakePress() && Scene.HasGame("quick")) Scene.LoadGame("quick");
    }
}
```

What is saved is everything: each object, and what the scripts remember. [Saved games](../../docs/saving.md) has the details.

## A list of saved games

```csharp
public partial class ListsGames : Behaviour
{
    public override void Start()
    {
        var lines = Scene.SavedGames.Take(5).Select(g => $"{g.Name}, {g.Scene}, {g.When:d MMM HH:mm}");
        Object.Get<ScreenText>()!.Text = string.Join("\n", lines);
    }
}
```

## Rules that many scripts need

They can live in one script, which the others find:

```csharp
public partial class GameRules : Behaviour
{
    public int Lives = 3;

    public void LoseLife()
    {
        Lives--;
        if (Lives == 0) Scene.OpenMenu("Game over");
    }
}
```

```csharp
public partial class Pit : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null) Scene.All<GameRules>().FirstOrDefault()?.LoseLife();
    }
}
```
