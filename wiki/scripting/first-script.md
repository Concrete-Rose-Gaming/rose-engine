# Your first script, step by step

A coin that turns, is collected, counts, and comes back. Each step is the whole script, so you can paste any of them. The tabs above it choose C# or
Lua: stay with one.

Begin with **New project** and the 2D starter, or any scene with an object called **Player** that has a **Player Control** and a collider. Then make an
object for the coin, and give it a **Sprite** and a **Ball Collider** with **Solid** off, so that it can be walked into.

## 1. It says hello

Choose **Project > New script**, call it `GoldCoin`, choose the language, and add it to the coin with **+ Add component**.

# [C#](#tab/csharp)

```csharp
public partial class GoldCoin : Behaviour
{
    public override void Start()
    {
        Log.Info($"I am {Object.Name}");
    }
}
```

# [Lua](#tab/lua)

```lua
local GoldCoin = Script {}

function GoldCoin:Start()
    print("I am " .. self.Object.Name)
end

return GoldCoin
```

***

Press **Play**, and the **Console** shows the name of the object. `Start` runs once, when the object begins to play. `Object` is the object that the script
is on. In Lua, `self` stands before what belongs to the script: `self.Object`.

## 2. It turns

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GoldCoin = Script {
    TurnSpeed = 90,
}

function GoldCoin:Update(seconds)
    self.Object.Rotation = self.Object.Rotation + Vector3(0, 0, self.TurnSpeed * seconds)
end

return GoldCoin
```

***

`Update` runs once for each picture on the screen. `seconds` is how long the last one took, a very small number. Speed times time is how far, so it
turns 90 degrees in a second on every computer.

`TurnSpeed` shows in the Inspector, because it is `public` in C#, and in the table at the top in Lua. Try another number there. Each coin can have its own.

## 3. It is collected

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GoldCoin = Script {
    TurnSpeed = 90,
}

function GoldCoin:Update(seconds)
    self.Object.Rotation = self.Object.Rotation + Vector3(0, 0, self.TurnSpeed * seconds)
end

function GoldCoin:OnTouch(other)
    if not other:Get(PlayerControl) then return end -- not the player
    self.Object:Destroy()
end

return GoldCoin
```

***

`OnTouch` runs when something begins to touch the coin, and `other` is what did. `other.Get<PlayerControl>()`, or `other:Get(PlayerControl)` in Lua, asks
for a component. It gives `null`, or `nil` in Lua, if the object has none. So a rolling crate does not collect coins.

## 4. It counts

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GoldCoin = Script {
    TurnSpeed = 90,
    Worth = 1,
    Sound = Asset("Sound"), -- choose one from Content in the Inspector
}

function GoldCoin:Update(seconds)
    self.Object.Rotation = self.Object.Rotation + Vector3(0, 0, self.TurnSpeed * seconds)
end

function GoldCoin:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    local gold = self.Scene.Progress:Get("gold", 0) -- 0 if there is none yet
    self.Scene.Progress:Set("gold", gold + self.Worth)
    self.Audio:Play(self.Sound)
    self.Object:Destroy()
end

return GoldCoin
```

***

`Scene.Progress` is what the game remembers, also in the next scene and in saved games. To show it, make an object with a **Screen Text** and this script:

# [C#](#tab/csharp)

```csharp
public partial class GoldCounter : Behaviour
{
    public override void Update(float seconds)
    {
        Object.Get<ScreenText>()!.Text = $"Gold: {Scene.Progress.Get("gold", 0)}";
    }
}
```

# [Lua](#tab/lua)

```lua
local GoldCounter = Script {}

function GoldCounter:Update(seconds)
    self.Object:Get(ScreenText).Text = "Gold: " .. self.Scene.Progress:Get("gold", 0)
end

return GoldCounter
```

***

The `!` in C# says: I know that it has one.

## 5. It comes back

Instead of destroying the coin, hide it for a while.

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GoldCoin = Script {
    TurnSpeed = 90,
    Worth = 1,
    Sound = Asset("Sound"),
    ComesBackAfter = 5,
}

function GoldCoin:Start()
    self.away = 0 -- not in the table above, so not in the Inspector
end

function GoldCoin:Update(seconds)
    self.Object.Rotation = self.Object.Rotation + Vector3(0, 0, self.TurnSpeed * seconds)
    self.away = self.away - seconds
    local solid = self.away > 0 and 0 or 1
    self.Object:Get(Sprite).Color = Vector4(1, 1, 1, solid) -- the last number of a colour is how solid it is
end

function GoldCoin:OnTouch(other)
    if self.away > 0 or not other:Get(PlayerControl) then return end
    self.Scene.Progress:Set("gold", self.Scene.Progress:Get("gold", 0) + self.Worth)
    self.Audio:Play(self.Sound)
    self.away = self.ComesBackAfter
end

return GoldCoin
```

***

Why not set `Active` of the object to false? An object that is switched off runs no scripts, so nobody would switch it on again.

## When something is wrong

- A mistake in the script shows beside the **Save** button and in the **Console**, with its line. The game keeps the last version that worked.
- In Lua, a name that is written wrong shows in the **Console** when the game gets to that line.
- `Log.Info($"gold is {gold}")`, or `print("gold is " .. gold)` in Lua, shows what a script thinks. [Finding out what is wrong](../../docs/debugging.md) has more.

Next: [the tasks](index.md), one at a time.
