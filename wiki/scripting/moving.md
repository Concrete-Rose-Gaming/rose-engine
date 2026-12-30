# Moving and turning

In a 2D scene x goes right and y goes up, and a unit is about a pixel. In 3D a unit is about a metre, so divide the speeds here by about 50.

## Go in one direction

# [C#](#tab/csharp)

```csharp
public partial class Drifts : Behaviour
{
    public Vector3 Speed = new(100, 0, 0); // units in a second

    public override void Update(float seconds) => Object.Position += Speed * seconds;
}
```

# [Lua](#tab/lua)

```lua
local Drifts = Script {
    Speed = Vector3(100, 0, 0), -- units in a second
}

function Drifts:Update(seconds)
    self.Object.Position = self.Object.Position + self.Speed * seconds
end

return Drifts
```

***

Changing `Position` goes through walls. For what should stop at them, use `Move`:

## Go until there is a wall

# [C#](#tab/csharp)

```csharp
public partial class Bumps : Behaviour
{
    public float Speed = 100;

    // What collides moves in FixedUpdate, 60 times a second.
    public override void FixedUpdate(float seconds)
    {
        var hit = Object.Move(new Vector2(Speed * seconds, 0));
        if (hit.HasFlag(Blocked.X)) Speed = -Speed; // something to the left or right: turn around
    }
}
```

# [Lua](#tab/lua)

```lua
local Bumps = Script {
    Speed = 100,
}

-- What collides moves in FixedUpdate, 60 times a second.
function Bumps:FixedUpdate(seconds)
    local hit = self.Object:Move(Vector2(self.Speed * seconds, 0))
    if hit:Has(Blocked.X) then self.Speed = -self.Speed end -- something to the left or right: turn around
end

return Bumps
```

***

## Walk with the keys

**Player Control** does this and more. This is how it is done by hand, seen from above:

# [C#](#tab/csharp)

```csharp
public partial class WalksByHand : Behaviour
{
    public float Speed = 200;

    public override void FixedUpdate(float seconds)
    {
        var way = new Vector2(
            Input.Button("Right").Value - Input.Button("Left").Value,
            Input.Button("Up").Value - Input.Button("Down").Value);
        if (way.Length() > 1) way = Vector2.Normalize(way); // not faster at a slant
        Object.Move(way * Speed * seconds);
    }
}
```

# [Lua](#tab/lua)

```lua
local WalksByHand = Script {
    Speed = 200,
}

function WalksByHand:FixedUpdate(seconds)
    local input = self.Input
    local way = Vector2(
        input:Button("Right").Value - input:Button("Left").Value,
        input:Button("Up").Value - input:Button("Down").Value)
    if way:Length() > 1 then way = Vector2.Normalize(way) end -- not faster at a slant
    self.Object:Move(way * self.Speed * seconds)
end

return WalksByHand
```

***

## Go to a place and stop there

# [C#](#tab/csharp)

```csharp
public partial class GoesTo : Behaviour
{
    public Vector3 Place = new(300, 0, 0);
    public float Speed = 150;

    public override void Update(float seconds)
    {
        var way = Place - Object.Position;
        var step = Speed * seconds;
        if (way.Length() <= step) Object.Position = Place; // there
        else Object.Position += Vector3.Normalize(way) * step;
    }
}
```

# [Lua](#tab/lua)

```lua
local GoesTo = Script {
    Place = Vector3(300, 0, 0),
    Speed = 150,
}

function GoesTo:Update(seconds)
    local way = self.Place - self.Object.Position
    local step = self.Speed * seconds
    if way:Length() <= step then
        self.Object.Position = self.Place -- there
    else
        self.Object.Position = self.Object.Position + Vector3.Normalize(way) * step
    end
end

return GoesTo
```

***

## Go to and fro between places

# [C#](#tab/csharp)

```csharp
public partial class Patrols : Behaviour
{
    public List<Vector3> Places = [new(0, 0, 0), new(200, 0, 0), new(200, 100, 0)];
    public float Speed = 100;

    private int _next;

    public override void Update(float seconds)
    {
        if (Places.Count == 0) return;
        var way = Places[_next] - Object.Position;
        var step = Speed * seconds;
        if (way.Length() > step) { Object.Position += Vector3.Normalize(way) * step; return; }
        Object.Position = Places[_next];
        _next = (_next + 1) % Places.Count; // after the last comes the first
    }
}
```

# [Lua](#tab/lua)

```lua
local Patrols = Script {
    Places = List(Vector3(0, 0, 0)), -- a list begins empty: add the places in the Inspector
    Speed = 100,
}

function Patrols:Start()
    self.next = 1
end

function Patrols:Update(seconds)
    if #self.Places == 0 then return end
    local way = self.Places[self.next] - self.Object.Position
    local step = self.Speed * seconds
    if way:Length() > step then
        self.Object.Position = self.Object.Position + Vector3.Normalize(way) * step
        return
    end
    self.Object.Position = self.Places[self.next]
    self.next = self.next % #self.Places + 1 -- after the last comes the first
end

return Patrols
```

***

## Follow somebody, softly

# [C#](#tab/csharp)

```csharp
public partial class Follows : Behaviour
{
    public string Who = "Player";
    public Vector3 Beside = new(-50, 30, 0);
    public float Quickness = 4;

    public override void Update(float seconds)
    {
        if (Scene.Find(Who) is not { } target) return;
        // A part of the way in each picture: quick when far, slow when near.
        var part = 1 - MathF.Exp(-Quickness * seconds);
        Object.Position = Vector3.Lerp(Object.Position, target.WorldPosition + Beside, part);
    }
}
```

# [Lua](#tab/lua)

```lua
local Follows = Script {
    Who = "Player",
    Beside = Vector3(-50, 30, 0),
    Quickness = 4,
}

function Follows:Update(seconds)
    local target = self.Scene:Find(self.Who)
    if not target then return end
    -- A part of the way in each picture: quick when far, slow when near.
    local part = 1 - math.exp(-self.Quickness * seconds)
    self.Object.Position = Vector3.Lerp(self.Object.Position, target.WorldPosition + self.Beside, part)
end

return Follows
```

***

## Bob up and down

# [C#](#tab/csharp)

```csharp
public partial class Bobs : Behaviour
{
    public float Height = 10;
    public float TimesInASecond = 0.5f;

    private Vector3 _middle;

    public override void Start() => _middle = Object.Position;

    public override void Update(float seconds)
    {
        var wave = MathF.Sin((float)Scene.Seconds * TimesInASecond * MathF.Tau); // -1 to 1
        Object.Position = _middle + new Vector3(0, wave * Height, 0);
    }
}
```

# [Lua](#tab/lua)

```lua
local Bobs = Script {
    Height = 10,
    TimesInASecond = 0.5,
}

function Bobs:Start()
    self.middle = self.Object.Position
end

function Bobs:Update(seconds)
    local wave = math.sin(self.Scene.Seconds * self.TimesInASecond * 2 * math.pi) -- -1 to 1
    self.Object.Position = self.middle + Vector3(0, wave * self.Height, 0)
end

return Bobs
```

***

## Turn towards something

# [C#](#tab/csharp)

```csharp
public partial class LooksAt : Behaviour
{
    public string Who = "Player";

    // 2D: a picture that looks to the right when it is not turned.
    public override void Update(float seconds)
    {
        if (Scene.Find(Who) is not { } target) return;
        var way = target.WorldPosition - Object.WorldPosition;
        Object.Rotation.Z = MathF.Atan2(way.Y, way.X) * 180 / MathF.PI;
    }
}
```

# [Lua](#tab/lua)

```lua
local LooksAt = Script {
    Who = "Player",
}

-- 2D: a picture that looks to the right when it is not turned.
function LooksAt:Update(seconds)
    local target = self.Scene:Find(self.Who)
    if not target then return end
    local way = target.WorldPosition - self.Object.WorldPosition
    self.Object.Rotation = Vector3(0, 0, math.deg(math.atan2(way.Y, way.X)))
end

return LooksAt
```

***

In 3D, turning around is y. The angle there is that of `way.X` and `way.Z`, in this order: `MathF.Atan2(way.X, way.Z)`, or `math.atan2(way.X, way.Z)` in Lua.

## Go where it looks

# [C#](#tab/csharp)

```csharp
public partial class FliesAhead : Behaviour
{
    public float Speed = 200;

    public override void Update(float seconds)
    {
        var ahead = Vector3.Transform(Vector3.UnitX, Object.WorldOrientation); // to its right side: ahead for a 2D picture
        Object.Position += ahead * Speed * seconds;
    }
}
```

# [Lua](#tab/lua)

```lua
local FliesAhead = Script {
    Speed = 200,
}

function FliesAhead:Update(seconds)
    local ahead = Vector3.Transform(Vector3.UnitX, self.Object.WorldOrientation) -- to its right side: ahead for a 2D picture
    self.Object.Position = self.Object.Position + ahead * self.Speed * seconds
end

return FliesAhead
```

***

## Grow and shrink

# [C#](#tab/csharp)

```csharp
public partial class Breathes : Behaviour
{
    public override void Update(float seconds)
    {
        var size = 1 + 0.1f * MathF.Sin((float)Scene.Seconds * 3);
        Object.Scale = new Vector3(size, size, 1);
    }
}
```

# [Lua](#tab/lua)

```lua
local Breathes = Script {}

function Breathes:Update(seconds)
    local size = 1 + 0.1 * math.sin(self.Scene.Seconds * 3)
    self.Object.Scale = Vector3(size, size, 1)
end

return Breathes
```

***
