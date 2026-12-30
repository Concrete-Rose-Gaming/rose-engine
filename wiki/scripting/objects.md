# Objects and components

An object has a name, a place, and components. A script is a component too, so it can reach the others.

## Change another component of the object

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local TurnsRed = Script {}

function TurnsRed:Start()
    self.sprite = self.Object:Get(Sprite) -- look once, and remember
end

function TurnsRed:Update(seconds)
    if not self.sprite then return end
    local red = self.Scene.Seconds % 2 < 1 -- one second yes, one second no
    self.sprite.Color = red and Vector4(1, 0.3, 0.3, 1) or Vector4.One
end

return TurnsRed
```

***

## Find objects

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local FindsThings = Script {}

function FindsThings:Start()
    local player = self.Scene:Find("Player") -- the first with this name, or nil
    local sprites = self.Scene:All(Sprite)   -- every component of a kind, in a table
    local crates = 0
    for _, o in ipairs(self.Scene.Objects) do
        if o.Active and o.Name:sub(1, 5) == "Crate" then crates = crates + 1 end
    end
    print(player and player.Name or "nobody", #sprites .. " sprites", crates .. " crates")
end

return FindsThings
```

***

## The nearest one

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local FindsNearest = Script {}

function FindsNearest:Nearest()
    local nearest, least
    for _, collider in ipairs(self.Scene:All(BoxCollider)) do
        local o = collider.Object
        local far = Vector3.Distance(o.WorldPosition, self.Object.WorldPosition)
        if o ~= self.Object and (not least or far < least) then nearest, least = o, far end
    end
    return nearest
end

function FindsNearest:Update(seconds)
    local o = self:Nearest()
    if o then self.Debug:Line(self.Object.WorldPosition, o.WorldPosition) end -- seen only in the editor
end

return FindsNearest
```

***

## Talk to another script

A script can use the fields and functions of another. In C#, those that are `public`.

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Lantern = Script {
    Lit = false,
}

function Lantern:Light()
    self.Lit = true
    print(self.Object.Name .. " is lit")
end

return Lantern
```

***

# [C#](#tab/csharp)

```csharp
public partial class LightsAll : Behaviour
{
    public override void Start()
    {
        foreach (var lantern in Scene.All<Lantern>()) lantern.Light();
    }
}
```

# [Lua](#tab/lua)

```lua
local LightsAll = Script {}

function LightsAll:Start()
    for _, lantern in ipairs(self.Scene:All(Lantern)) do lantern:Light() end
end

return LightsAll
```

***

## Make something

A [prefab](../../docs/objects.md) is an object kept for making more of it.

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Fountain = Script {
    Prefab = "Drop",
    InASecond = 5,
}

function Fountain:Start()
    self.wait = 0
end

function Fountain:Update(seconds)
    self.wait = self.wait - seconds
    if self.wait > 0 then return end
    self.wait = 1 / self.InASecond
    local drop = self.Scene:Spawn(self.Prefab, self.Object.WorldPosition)
    drop.Scale = drop.Scale * (0.5 + math.random()) -- change it as you like
end

return Fountain
```

***

## Make a whole row, or a grid

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Wall = Script {
    Prefab = "Brick",
    Across = Whole(6),
    Up = Whole(3),
    Size = Vector2(64, 32),
}

function Wall:Start()
    for y = 0, self.Up - 1 do
        for x = 0, self.Across - 1 do
            self.Scene:Spawn(self.Prefab, self.Object.WorldPosition + Vector3(x * self.Size.X, y * self.Size.Y, 0))
        end
    end
end

return Wall
```

***

## Make one without a prefab

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local MakesABox = Script {}

function MakesABox:Start()
    local box = self.Scene:Add("Box")
    box.Position = self.Object.WorldPosition + Vector3(100, 0, 0)
    local sprite = box:Add(Sprite)
    sprite.Size = Vector2(40, 40)
    sprite.Color = Vector4(0.4, 0.7, 1, 1)
    box:Add(BoxCollider).Size = Vector3(40, 40, 1)
end

return MakesABox
```

***

## Remove something, now or later

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local GoesAway = Script {
    After = 3,
}

function GoesAway:Update(seconds)
    self.After = self.After - seconds
    if self.After <= 0 then self.Object:Destroy() end -- with all that hangs on it
end

return GoesAway
```

***

An object that another script remembers may be gone by now. `Destroyed` tells: `if (_target is null || _target.Destroyed) return;`, or in Lua
`if not self.target or self.target.Destroyed then return end`.

## Carry something

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Carries = Script {
    Reach = 80,
}

function Carries:Update(seconds)
    if not self.Input:Button("Use"):TakePress() then return end
    if self.held and not self.held.Destroyed then
        self.held:SetParent(nil) -- it stays where it is
        self.held = nil
        return
    end
    self.held = self:CrateNear()
    if self.held then self.held:SetParent(self.Object) end -- from now on it moves and turns along
end

function Carries:CrateNear()
    for _, o in ipairs(self.Scene.Objects) do
        if o.Name == "Crate" and Vector3.Distance(o.WorldPosition, self.Object.WorldPosition) < self.Reach then return o end
    end
end

return Carries
```

***

## Hide and show

# [C#](#tab/csharp)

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

# [Lua](#tab/lua)

```lua
local Blinks = Script {
    What = "Sign",
}

function Blinks:Start()
    self.what = self.Scene:FindTemplate(self.What) -- finds those that are switched off too
end

function Blinks:Update(seconds)
    if self.what then self.what.Active = self.Scene.Seconds % 1 < 0.5 end
end

return Blinks
```

***

What is not active is not seen, not touched, and runs no scripts. So a script can't switch its own object on again.
