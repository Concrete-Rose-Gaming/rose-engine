# Touching, walls and physics

Two objects notice each other if both have a collider. One that is **Solid** stops what moves. Take the tick off for things to walk into: coins, doorways,
water. [Colliders and physics](../../docs/collision.md) explains it.

## Notice who comes and goes

# [C#](#tab/csharp)

```csharp
public partial class Doormat : Behaviour
{
    [DataIgnore] public int On;

    public override void OnTouch(SceneObject other)
    {
        On++;
        Log.Info($"{other.Name} came");
    }

    public override void OnLeave(SceneObject other)
    {
        On--;
        Log.Info($"{other.Name} left");
    }
}
```

# [Lua](#tab/lua)

```lua
local Doormat = Script {}

function Doormat:Start()
    self.On = 0
end

function Doormat:OnTouch(other)
    self.On = self.On + 1
    print(other.Name .. " came")
end

function Doormat:OnLeave(other)
    self.On = self.On - 1
    print(other.Name .. " left")
end

return Doormat
```

***

## Do something as long as they touch

# [C#](#tab/csharp)

```csharp
public partial class Heals : Behaviour
{
    private readonly HashSet<SceneObject> _in = [];

    public override void OnTouch(SceneObject other) => _in.Add(other);
    public override void OnLeave(SceneObject other) => _in.Remove(other);

    public override void Update(float seconds)
    {
        foreach (var o in _in)
            if (o.Get<PlayerControl>() is not null) Debug.Value("being healed", o.Name);
    }
}
```

# [Lua](#tab/lua)

```lua
local Heals = Script {}

function Heals:Start()
    self.inside = {}
end

function Heals:OnTouch(other) self.inside[other] = true end
function Heals:OnLeave(other) self.inside[other] = nil end

function Heals:Update(seconds)
    for o in pairs(self.inside) do
        if o:Get(PlayerControl) then self.Debug:Value("being healed", o.Name) end
    end
end

return Heals
```

***

## Tell things apart

# [C#](#tab/csharp)

```csharp
public partial class Sorts : Behaviour
{
    [DataIgnore] public string Last = "";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null) Last = "a player";      // by what it has
        else if (other.Name.StartsWith("Crate")) Last = "a crate";         // by its name
        else if (other.Prefab == "Bullet") Last = "a bullet";              // by its prefab
        else Last = "something else";
    }
}
```

# [Lua](#tab/lua)

```lua
local Sorts = Script {}

function Sorts:OnTouch(other)
    if other:Get(PlayerControl) then self.Last = "a player"              -- by what it has
    elseif other.Name:sub(1, 5) == "Crate" then self.Last = "a crate"    -- by its name
    elseif other.Prefab == "Bullet" then self.Last = "a bullet"          -- by its prefab
    else self.Last = "something else" end
end

return Sorts
```

***

## Fall, and stand on the ground

# [C#](#tab/csharp)

```csharp
public partial class FallsDown : Behaviour
{
    public float Gravity = 1800;
    private float _speed;

    public override void FixedUpdate(float seconds)
    {
        _speed -= Gravity * seconds;
        var hit = Object.Walk(new Vector3(0, _speed * seconds, 0));
        if (hit.HasFlag(Blocked.Below)) _speed = 0; // it stands
        if (hit.HasFlag(Blocked.Above) && _speed > 0) _speed = 0; // it hit its head
    }
}
```

# [Lua](#tab/lua)

```lua
local FallsDown = Script {
    Gravity = 1800,
}

function FallsDown:Start()
    self.speed = 0
end

function FallsDown:FixedUpdate(seconds)
    self.speed = self.speed - self.Gravity * seconds
    local hit = self.Object:Walk(Vector3(0, self.speed * seconds, 0))
    if hit:Has(Blocked.Below) then self.speed = 0 end -- it stands
    if hit:Has(Blocked.Above) and self.speed > 0 then self.speed = 0 end -- it hit its head
end

return FallsDown
```

***

`Walk` is `Move` for things with feet: it follows slopes, and is taken along by a moving platform.

## Throw something

An object with a **Body** is moved by physics. A script changes its speed.

# [C#](#tab/csharp)

```csharp
public partial class Thrower : Behaviour
{
    public string Prefab = "Ball"; // with a Body and a Ball Collider
    public Vector3 Speed = new(400, 500, 0);

    public override void Update(float seconds)
    {
        if (!Input.Button("Throw").TakePress()) return;
        var ball = Scene.Spawn(Prefab, Object.WorldPosition + new Vector3(60, 0, 0));
        if (ball.Get<Body>() is { } body) body.Velocity = Speed;
    }
}
```

# [Lua](#tab/lua)

```lua
local Thrower = Script {
    Prefab = "Ball", -- with a Body and a Ball Collider
    Speed = Vector3(400, 500, 0),
}

function Thrower:Update(seconds)
    if not self.Input:Button("Throw"):TakePress() then return end
    local ball = self.Scene:Spawn(self.Prefab, self.Object.WorldPosition + Vector3(60, 0, 0))
    local body = ball:Get(Body)
    if body then body.Velocity = self.Speed end
end

return Thrower
```

***

## Wind

# [C#](#tab/csharp)

```csharp
public partial class Wind : Behaviour
{
    public Vector3 Force = new(600, 0, 0); // how much faster in a second
    private readonly HashSet<SceneObject> _in = [];

    public override void OnTouch(SceneObject other) => _in.Add(other);
    public override void OnLeave(SceneObject other) => _in.Remove(other);

    public override void FixedUpdate(float seconds)
    {
        foreach (var o in _in)
            if (o.Get<Body>() is { } body) body.Velocity += Force * seconds;
    }
}
```

# [Lua](#tab/lua)

```lua
local Wind = Script {
    Force = Vector3(600, 0, 0), -- how much faster in a second
}

function Wind:Start()
    self.inside = {}
end

function Wind:OnTouch(other) self.inside[other] = true end
function Wind:OnLeave(other) self.inside[other] = nil end

function Wind:FixedUpdate(seconds)
    for o in pairs(self.inside) do
        local body = o:Get(Body)
        if body then body.Velocity = body.Velocity + self.Force * seconds end
    end
end

return Wind
```

***

## An explosion

# [C#](#tab/csharp)

```csharp
public partial class Explodes : Behaviour
{
    public float Reach = 200;
    public float Strength = 800;

    public void Now()
    {
        foreach (var body in Scene.All<Body>())
        {
            var way = body.Object.WorldPosition - Object.WorldPosition;
            var far = way.Length();
            if (far < 0.001f || far > Reach) continue;
            body.Velocity += Vector3.Normalize(way) * Strength * (1 - far / Reach); // less when further away
        }
        Object.Destroy();
    }

    public override void OnTouch(SceneObject other) => Now();
}
```

# [Lua](#tab/lua)

```lua
local Explodes = Script {
    Reach = 200,
    Strength = 800,
}

function Explodes:Now()
    for _, body in ipairs(self.Scene:All(Body)) do
        local way = body.Object.WorldPosition - self.Object.WorldPosition
        local far = way:Length()
        if far > 0.001 and far <= self.Reach then
            body.Velocity = body.Velocity + Vector3.Normalize(way) * self.Strength * (1 - far / self.Reach) -- less when further away
        end
    end
    self.Object:Destroy()
end

function Explodes:OnTouch(other)
    self:Now()
end

return Explodes
```

***

## What is in front of it?

# [C#](#tab/csharp)

```csharp
public partial class Feeler : Behaviour
{
    public float Reach = 300;
    [DataIgnore] public string Sees = "";

    public override void Update(float seconds)
    {
        var seen = Scene.Look(Object.WorldPosition, Vector3.UnitX, Reach, except: Object);
        Sees = seen?.Object.Name ?? "nothing";
        var end = seen?.Point ?? Object.WorldPosition + Vector3.UnitX * Reach;
        Debug.Line(Object.WorldPosition, end); // seen only in the editor
    }
}
```

# [Lua](#tab/lua)

```lua
local Feeler = Script {
    Reach = 300,
}

function Feeler:Update(seconds)
    local here = self.Object.WorldPosition
    local seen = self.Scene:Look(here, Vector3.UnitX, self.Reach, self.Object) -- the last one is what it looks past
    self.Sees = seen and seen.Object.Name or "nothing"
    self.Debug:Line(here, seen and seen.Point or here + Vector3.UnitX * self.Reach) -- seen only in the editor
end

return Feeler
```

***

`seen` also has the `Distance`, and the `Normal`: which way the surface looks there. `Look` sees only what is solid.

## Turn around before the edge

# [C#](#tab/csharp)

```csharp
public partial class StaysOnTop : Behaviour
{
    public float Speed = 60;

    public override void FixedUpdate(float seconds)
    {
        var ahead = Object.WorldPosition + new Vector3(MathF.Sign(Speed) * 40, 0, 0);
        var ground = Scene.Look(ahead, -Vector3.UnitY, 60, except: Object);
        if (ground is null) Speed = -Speed; // nothing to stand on there
        var hit = Object.Walk(new Vector3(Speed * seconds, -200 * seconds, 0));
        if (hit.HasFlag(Blocked.X)) Speed = -Speed;
    }
}
```

# [Lua](#tab/lua)

```lua
local StaysOnTop = Script {
    Speed = 60,
}

function StaysOnTop:FixedUpdate(seconds)
    local side = self.Speed > 0 and 40 or -40
    local ground = self.Scene:Look(self.Object.WorldPosition + Vector3(side, 0, 0), -Vector3.UnitY, 60, self.Object)
    if not ground then self.Speed = -self.Speed end -- nothing to stand on there
    local hit = self.Object:Walk(Vector3(self.Speed * seconds, -200 * seconds, 0))
    if hit:Has(Blocked.X) then self.Speed = -self.Speed end
end

return StaysOnTop
```

***
