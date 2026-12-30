# Score, menus, sound and scenes

## Remember something

`Scene.Progress` holds numbers, words, and yes or no. It goes along to the next scene and into saved games.

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Remembers = Script {}

function Remembers:Start()
    local progress = self.Scene.Progress
    progress:Set("score", progress:Get("score", 0) + 10) -- 0 if there is none yet
    progress:Set("name", "Rose")
    progress:Set("met the king", true)

    if progress:Get("met the king", false) then print(progress:Get("name", "?") .. " has " .. progress:Get("score", 0)) end
    if progress:Has("name") then progress:Forget("name") end
end

return Remembers
```

***

## The best score

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local BestScore = Script {}

-- On an object with a Screen Text.
function BestScore:Update(seconds)
    local progress = self.Scene.Progress
    local score = progress:Get("score", 0)
    if score > progress:Get("best", 0) then progress:Set("best", score) end
    self.Object:Get(ScreenText).Text = score .. " (best " .. progress:Get("best", 0) .. ")"
end

return BestScore
```

***

It is there again when the player goes on from a saved game. **New Game** begins with nothing.

## Text on the screen, and in the scene

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local SaysHowFar = Script {}

function SaysHowFar:Update(seconds)
    local text = string.format("%.0f units", self.Object.WorldPosition.X) -- .0 is without what comes after the point
    local onScreen = self.Object:Get(ScreenText)
    if onScreen then onScreen.Text = text end -- stays in its corner
    local inScene = self.Object:Get(Label)
    if inScene then inScene.Text = text end   -- moves with the object
end

return SaysHowFar
```

***

## Ask before leaving

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local AsksFirst = Script {
    Menu = "Sure?", -- an object with a Menu, and buttons that hang on it
}

function AsksFirst:Update(seconds)
    if self.Input:Button("Leave"):TakePress() and not self.Scene.OpenedMenu then self.Scene:OpenMenu(self.Menu) end
end

return AsksFirst
```

***

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local SaysYes = Script {}

-- On a button in that menu.
function SaysYes:OnPress()
    self.Scene:CloseMenu()
    self.Scene:Load("title")
end

return SaysYes
```

***

## Stop the game, and go on

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local StopsTime = Script {}

StopsTime.RunsWhilePaused = true -- or it could never go on again

function StopsTime:Update(seconds)
    if self.Input:Button("Pause"):TakePress() then self.Scene.Paused = not self.Scene.Paused end
end

return StopsTime
```

***

A **Menu** with **Escape** and **Pauses** does it without a script.

## Sounds and music

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Jukebox = Script {
    Click = Asset("Sound"),
    Rain = Asset("Sound"),
    Song = Asset("Sound"),
}

-- Lua gives values in their order: sound, bus, volume, pitch, pan, loop, fade in. Write nil for what stays as usual.
function Jukebox:Start()
    self.Audio:PlayMusic(self.Song, 0.6, 2) -- at this volume, and the music before it fades out in 2 seconds
    self.rain = self.Audio:Play(self.Rain, nil, nil, nil, nil, true, 1)
end

function Jukebox:Update(seconds)
    if self.Input:Button("Click"):TakePress() then self.Audio:Play(self.Click, nil, nil, 0.9 + math.random() * 0.2) end
    if self.Input:Button("Inside"):TakePress() then self.Audio:SetVolume(self.rain, 0.2) end
    if self.Input:Button("Stop"):TakePress() then self.Audio:Stop(self.rain, 1) end
end

return Jukebox
```

***

## Another scene

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Exit = Script {
    To = "level 2",
}

function Exit:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    self.Scene.Progress:Set("came from", self.Scene.Name)
    self.Scene:Load(self.To) -- self.Scene:Load(self.Scene.Name) begins this one again
end

return Exit
```

***

## Save, and go on later

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local QuickSave = Script {}

function QuickSave:Update(seconds)
    if self.Input:Button("Save"):TakePress() and self.Scene:SaveGame("quick") then print("saved") end
    if self.Input:Button("Load"):TakePress() and self.Scene:HasGame("quick") then self.Scene:LoadGame("quick") end
end

return QuickSave
```

***

What is saved is everything: each object, and what the scripts remember. [Saved games](../../docs/saving.md) has the details.

## A list of saved games

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local ListsGames = Script {}

function ListsGames:Start()
    local lines = {}
    for i, game in ipairs(self.Scene.SavedGames) do
        if i <= 5 then lines[i] = game.Name .. ", " .. game.Scene .. ", " .. game.When:ToString("d MMM HH:mm") end
    end
    self.Object:Get(ScreenText).Text = table.concat(lines, "\n")
end

return ListsGames
```

***

## Rules that many scripts need

They can live in one script, which the others find:

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GameRules = Script {
    Lives = Whole(3),
}

function GameRules:LoseLife()
    self.Lives = self.Lives - 1
    if self.Lives == 0 then self.Scene:OpenMenu("Game over") end
end

return GameRules
```

***

# [C#](#tab/csharp)

```csharp
public partial class Pit : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null) Scene.All<GameRules>().FirstOrDefault()?.LoseLife();
    }
}
```

# [Lua](#tab/lua)

```lua
local Pit = Script {}

function Pit:OnTouch(other)
    local rules = self.Scene:All(GameRules)[1]
    if rules and other:Get(PlayerControl) then rules:LoseLife() end
end

return Pit
```

***
