# Scripts in Lua

A script can be written in Lua instead of C#. A game can have both, and they work together. A script in Lua is a component like any other: it shows in
the Inspector, is saved with the scene, and works in saved games, in [games online](online.md), in finished games and on servers.

**Project > New script** makes one: choose **Lua** there. It is compiled when you save it. If something is wrong, the line and the reason show beside
the **Save** button and in the **Console**, and the game keeps the last scripts that worked.

[Scripts](scripts.md) is the same for C#. Classes, methods and fields of the engine have the same names in both languages.

## What a script looks like

```lua
local Turret = Script {
    -- What is in this table shows in the Inspector and is saved with the scene.
    Rate = Field(2, { Tip = "Shots in a second.", Min = 0.1, Max = 20 }),
    Color = Vector4(1, 1, 1, 1),
    Sound = Asset("Sound"), -- something from Content
    Target = "Player",      -- the name of an object in the scene
}

function Turret:Start()
    -- Anything else that you put into self is the script's own memory.
    self.wait = 0
    self.target = self.Scene:Find(self.Target)
end

function Turret:Update(seconds)
    self.wait = self.wait - seconds
    if self.wait > 0 or not self.target or self.target.Destroyed then return end
    self.wait = 1 / self.Rate
    self.Audio:Play(self.Sound)
    print(self.Object.Name .. " shoots at " .. self.target.Name)
end

return Turret
```

The file has the name of the component, here `Turret.lua`, and its last line returns the script.

## Fields

- `Speed = 100` is a number, `Name = "Bob"` a text, and `Open = false` a switch.
- `Whole(3)` is a number without a fraction.
- `Vector2(1, 2)`, `Vector3(1, 2, 3)` and `Vector4(1, 1, 1, 1)`: places, sizes and colours.
- `Key.Space`, or any other word of the engine such as `ControlStyle.TopDown`: a choice in a list.
- `Asset("Sound")`: something from Content. `Texture`, `Model` and the other kinds go the same way.
- `Data(Material)`: a file of data, by its class.
- `List("")`: a list of texts. `List(0)`, `List(Asset("Sound"))` and so on: of other things.

To say more about one, put it into `Field`, or give `Whole`, `Asset`, `Data` and `List` a table after the value:

- `Tip`: what the Inspector says when the mouse is over it.
- `Min` and `Max`: a slider between the two.
- `Shared = true`: a server tells it to all players.
- `Lines = true`: a text with several lines. `Color = true`: a Vector3 that is a colour.
- `Was = "Old"`: what it was called before, so that scenes and saved games still know it. `Turret.Was = "Cannon"` says that of the whole script.

## When it runs

Write only the functions that you need. The names have to be exactly these:

- `Start()`: once, before anything else.
- `Update(seconds)`: once for each picture. Multiply by `seconds`, and the game goes equally fast on every computer.
- `FixedUpdate(seconds)`: 60 times a second. Move things that collide here.
- `OnTouch(other)` and `OnLeave(other)`: when it begins and stops touching another object. Both need a collider.
- `OnPress()`, `OnSlide(value)` and `OnEnter(text)`: for the button, slider or text box on the same object.
- `Draw(renderer)`: to draw something of its own.
- `OnLoaded()`: in place of `Start`, when a [saved game](saving.md) is loaded.
- `OnJoin(player)`, `OnQuit(player)`, `OnAsked(player, message)` and `OnTold(message)`: in games online.

## A colon or a dot

A colon calls a method of something: `self.Scene:Find("Player")`, `self.Object:Destroy()`. A dot is for all that is not called, such as
`self.Object.Position`, and for what belongs to a class itself: `Vector3.Distance(a, b)`, `Key.Space`. If you mix them up, the message in the Console
says which one it is.

```lua
local Chaser = Script {
    Target = "Player",
    Speed = 120,
}

function Chaser:FixedUpdate(seconds)
    local target = self.Scene:Find(self.Target)
    if not target then return end
    local way = target.WorldPosition - self.Object.WorldPosition
    if way:Length() < 5 then return end
    self.Object:Move(Vector3.Normalize(way) * self.Speed * seconds) -- stops at walls, and slides along them
end

return Chaser
```

## What it can reach

- `self.Object`: the object it is on. `self.Object:Get(Sprite)`: another component of the object, or nil if it has none.
- `self.Scene:Find("Player")`: an object by its name. `self.Scene:All(Coin)`: a table with every component of a kind, so `#self.Scene:All(Coin)` counts
  them.
- `self.Scene:Spawn("Bullet", place)`: a new use of a [prefab](objects.md). `self.Scene:Load("level 2")`: go to another scene.
- `self.Input`: [keys, mouse and gamepads](controls.md). `self.Audio`: [sound and music](sound.md).
- `print("...")`: a message in the Console.
- Lua's own `math`, `string` and `table`. Files and other programs are out of reach.

A place, a size or a colour is changed as a whole. `self.Object.Position.X = 5` is a mistake; write this instead:

```lua
local Lift = Script { Height = 200, Speed = 50 }

function Lift:Start()
    self.top = self.Object.Position.Y + self.Height
end

function Lift:FixedUpdate(seconds)
    local at = self.Object.Position
    self.Object.Position = Vector3(at.X, math.min(at.Y + self.Speed * seconds, self.top), at.Z)
end

return Lift
```

## What is remembered

Fields, and everything in `self`, are part of a saved game: numbers, texts, places, objects, components, and tables of them. Functions are not, so make
those again in `OnLoaded`.

A `local` outside of the functions is shared by all objects with the script. It starts anew with each scene and is not saved. Use it for what never
changes. `self.Scene.Progress` remembers things from one scene to the next, as [Saved games](saving.md) says.

## Scripts that use each other

A script is found by its name: `other:Get(Door):Open()` calls a function of `Door.lua`, and the fields are there too. It makes no difference whether
the other one is in Lua or in C#.

```lua
local Door = Script { Locked = true }

function Door:Open(by)
    if self.Locked then return false end
    print("Opened by " .. by)
    self.Object:Destroy()
    return true
end

return Door
```

From C#, the fields are fields, and functions go by their name:

```csharp
public partial class Lever : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (Scene.Find("Door")?.Get<Door>() is not { } door) return;
        door.Locked = false;
        door.Call("Open", other.Name);
    }
}
```

A Lua file that returns something else than a script, such as a table of functions, is no component. Others get what it returns with
`require("Name")`.

## Games online

Everything in [Games online](online.md) goes for Lua too. `Coins = Whole(0, { Shared = true })` is a field that the server tells to all players. This
line, below the table, says where a script runs:

```lua
local NameTag = Script {}

NameTag.RunsOn = RunsOn.Players

function NameTag:Update(seconds)
    local player = self.Player
    self.Object:Get(Label).Text = player and player.Name or ""
end

return NameTag
```

`RunsWhilePaused = true` is set in the same way, for a script that goes on in the pause menu.

## Good to know

- C# is faster. A thousand moving objects with a script in Lua are fine. For many more, or for long calculations, use C#.
- A name that is written wrong is only found when that line runs, and not when the script is saved as in C#. The Console then has the line, and often the
  name that was meant.
- An error stops that component, and the rest of the game goes on. So does a loop that never ends, after a few seconds.
- [Tools for the editor](tools.md) are written in C#.
- Visual Studio Code opens Lua files, but doesn't know what the engine has for them.
