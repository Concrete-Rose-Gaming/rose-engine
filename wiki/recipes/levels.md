# Levels

## A key and its door

The key goes into what the game remembers, so it still counts in the next scene.

# [C#](#tab/csharp)

```csharp
public partial class KeyItem : Behaviour
{
    public string Opens = "red door";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.Progress.Set("key to " + Opens, true);
        Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local KeyItem = Script {
    Opens = "red door",
}

function KeyItem:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    self.Scene.Progress:Set("key to " .. self.Opens, true)
    self.Object:Destroy()
end

return KeyItem
```

***

# [C#](#tab/csharp)

```csharp
public partial class LockedDoor : Behaviour
{
    public string Is = "red door";
    [DataTip("Where it goes when it opens, from where it stands.")]
    public Vector3 Slides = new(0, 200, 0);
    public float Seconds = 0.5f;

    private Vector3 _shut;
    private float _open;
    private bool _opening;

    public override void Start() => _shut = Object.Position;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null && Scene.Progress.Get("key to " + Is, false)) _opening = true;
    }

    public override void FixedUpdate(float seconds)
    {
        if (!_opening || _open >= 1) return;
        _open = MathF.Min(1, _open + seconds / Seconds);
        Object.Position = _shut + Slides * _open;
    }
}
```

# [Lua](#tab/lua)

```lua
local LockedDoor = Script {
    Is = "red door",
    Slides = Field(Vector3(0, 200, 0), { Tip = "Where it goes when it opens, from where it stands." }),
    Seconds = 0.5,
}

function LockedDoor:Start()
    self.shut = self.Object.Position
    self.open = 0
end

function LockedDoor:OnTouch(other)
    if other:Get(PlayerControl) and self.Scene.Progress:Get("key to " .. self.Is, false) then self.opening = true end
end

function LockedDoor:FixedUpdate(seconds)
    if not self.opening or self.open >= 1 then return end
    self.open = math.min(1, self.open + seconds / self.Seconds)
    self.Object.Position = self.shut + self.Slides * self.open
end

return LockedDoor
```

***

## A plate that opens something

It switches off the object that it names while something stands on it. Give the plate a collider that is not **Solid**.

# [C#](#tab/csharp)

```csharp
public partial class Plate : Behaviour
{
    [DataTip("The object that goes away while the plate is down.")]
    public string Opens = "Gate";

    private readonly HashSet<SceneObject> _on = [];

    public override void OnTouch(SceneObject other) => Set(_on.Add(other));
    public override void OnLeave(SceneObject other) => Set(_on.Remove(other));

    private void Set(bool changed)
    {
        // FindTemplate also finds what is switched off.
        if (changed && Scene.FindTemplate(Opens) is { } gate) gate.Active = _on.Count == 0;
    }
}
```

# [Lua](#tab/lua)

```lua
local Plate = Script {
    Opens = Field("Gate", { Tip = "The object that goes away while the plate is down." }),
}

function Plate:Start()
    self.on = 0
end

function Plate:OnTouch(other) self:Count(1) end
function Plate:OnLeave(other) self:Count(-1) end

function Plate:Count(more)
    self.on = self.on + more
    local gate = self.Scene:FindTemplate(self.Opens) -- also finds what is switched off
    if gate then gate.Active = self.on == 0 end
end

return Plate
```

***

## Checkpoints

`Checkpoint` goes on flags along the way and `ComesBack` on the player. Traps and pits call `ComesBack`.

# [C#](#tab/csharp)

```csharp
public partial class Checkpoint : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<ComesBack>() is { } player) player.To = Object.WorldPosition;
    }
}
```

# [Lua](#tab/lua)

```lua
local Checkpoint = Script {}

function Checkpoint:OnTouch(other)
    local player = other:Get(ComesBack)
    if player then player.To = self.Object.WorldPosition end
end

return Checkpoint
```

***

# [C#](#tab/csharp)

```csharp
public partial class ComesBack : Behaviour
{
    [DataTip("Falling below this counts as lost.")]
    public float Lowest = -800;

    [DataIgnore] public Vector3 To;

    public override void Start() => To = Object.WorldPosition;

    public void Now() => Object.WorldPosition = To;

    public override void FixedUpdate(float seconds)
    {
        if (Object.WorldPosition.Y < Lowest) Now();
    }
}
```

# [Lua](#tab/lua)

```lua
local ComesBack = Script {
    Lowest = Field(-800, { Tip = "Falling below this counts as lost." }),
}

function ComesBack:Start()
    self.To = self.Object.WorldPosition
end

function ComesBack:Now()
    self.Object.WorldPosition = self.To
end

function ComesBack:FixedUpdate(seconds)
    if self.Object.WorldPosition.Y < self.Lowest then self:Now() end
end

return ComesBack
```

***

## A teleporter

Two of them, each with the name of the other. After arriving, a player has to step off before it works again.

# [C#](#tab/csharp)

```csharp
public partial class Teleporter : Behaviour
{
    public string To = "Teleporter 2";

    private SceneObject? _arrived;

    public override void OnTouch(SceneObject other)
    {
        if (other == _arrived || other.Get<PlayerControl>() is null) return;
        if (Scene.Find(To) is not { } there || there.Get<Teleporter>() is not { } exit) return;
        exit._arrived = other;
        other.WorldPosition = there.WorldPosition;
    }

    public override void OnLeave(SceneObject other)
    {
        if (other == _arrived) _arrived = null;
    }
}
```

# [Lua](#tab/lua)

```lua
local Teleporter = Script {
    To = "Teleporter 2",
}

function Teleporter:OnTouch(other)
    if other == self.arrived or not other:Get(PlayerControl) then return end
    local there = self.Scene:Find(self.To)
    local exit = there and there:Get(Teleporter)
    if not exit then return end
    exit.arrived = other
    other.WorldPosition = there.WorldPosition
end

function Teleporter:OnLeave(other)
    if other == self.arrived then self.arrived = nil end
end

return Teleporter
```

***

## A platform that falls

It shakes when somebody steps on it, falls, and comes back.

# [C#](#tab/csharp)

```csharp
public partial class FallingPlatform : Behaviour
{
    public float HoldsFor = 0.6f;
    public float ComesBackAfter = 3;

    private Vector3 _start;
    private float _time = -1; // below 0: nobody has stepped on it

    public override void Start() => _start = Object.Position;

    public override void OnTouch(SceneObject other)
    {
        if (_time < 0 && other.Get<PlayerControl>() is not null) _time = 0;
    }

    public override void FixedUpdate(float seconds)
    {
        if (_time < 0) return;
        _time += seconds;
        if (_time < HoldsFor) Object.Position = _start + new Vector3(MathF.Sin(_time * 60) * 2, 0, 0);
        else if (_time < HoldsFor + ComesBackAfter) Object.Position -= new Vector3(0, 700 * (_time - HoldsFor) * seconds, 0);
        else (Object.Position, _time) = (_start, -1);
    }
}
```

# [Lua](#tab/lua)

```lua
local FallingPlatform = Script {
    HoldsFor = 0.6,
    ComesBackAfter = 3,
}

function FallingPlatform:Start()
    self.start = self.Object.Position
    self.time = nil -- nobody has stepped on it
end

function FallingPlatform:OnTouch(other)
    if not self.time and other:Get(PlayerControl) then self.time = 0 end
end

function FallingPlatform:FixedUpdate(seconds)
    if not self.time then return end
    self.time = self.time + seconds
    local falling = self.time - self.HoldsFor
    if falling < 0 then
        self.Object.Position = self.start + Vector3(math.sin(self.time * 60) * 2, 0, 0)
    elseif falling < self.ComesBackAfter then
        self.Object.Position = self.Object.Position - Vector3(0, 700 * falling * seconds, 0)
    else
        self.Object.Position, self.time = self.start, nil
    end
end

return FallingPlatform
```

***

## On to the next scene

# [C#](#tab/csharp)

```csharp
public partial class NextScene : Behaviour
{
    public string Leads = "level 2";
    [DataTip("How many of these have to be collected first. 0 lets everybody through.")]
    public int Needs;
    public string Counts = "coins";

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null || Scene.Progress.Get(Counts, 0) < Needs) return;
        Scene.Load(Leads);
    }
}
```

# [Lua](#tab/lua)

```lua
local NextScene = Script {
    Leads = "level 2",
    Needs = Whole(0, { Tip = "How many of these have to be collected first. 0 lets everybody through." }),
    Counts = "coins",
}

function NextScene:OnTouch(other)
    if not other:Get(PlayerControl) or self.Scene.Progress:Get(self.Counts, 0) < self.Needs then return end
    self.Scene:Load(self.Leads)
end

return NextScene
```

***
