# Keys, mouse and gamepad

Scripts ask for a control by its name, such as Jump. **Project > Settings** says which keys and gamepad buttons do it, and the player can change them.

## Pressed, held, let go

# [C#](#tab/csharp)

```csharp
public partial class ThreeWays : Behaviour
{
    private bool _was;

    public override void Update(float seconds)
    {
        var jump = Input.Button("Jump");

        if (jump.TakePress()) Log.Info("pressed");      // once for each press
        if (jump.IsDown) Object.Rotation.Z += 90 * seconds; // as long as it is held
        if (_was && !jump.IsDown) Log.Info("let go");   // it was down a moment ago
        _was = jump.IsDown;
    }
}
```

# [Lua](#tab/lua)

```lua
local ThreeWays = Script {}

function ThreeWays:Update(seconds)
    local jump = self.Input:Button("Jump")

    if jump:TakePress() then print("pressed") end             -- once for each press
    if jump.IsDown then                                       -- as long as it is held
        self.Object.Rotation = self.Object.Rotation + Vector3(0, 0, 90 * seconds)
    end
    if self.was and not jump.IsDown then print("let go") end  -- it was down a moment ago
    self.was = jump.IsDown
end

return ThreeWays
```

***

`TakePress` takes it: the next one who asks for that press hears no. So let one script ask for each control.

## A key itself

# [C#](#tab/csharp)

```csharp
public partial class Cheats : Behaviour
{
    private bool _was;

    public override void Update(float seconds)
    {
        var down = Input.IsDown(Key.G) && Input.IsDown(Key.LeftShift);
        if (down && !_was) Scene.Progress.Set("gold", 999); // once, not in every picture while it is held
        _was = down;
    }
}
```

# [Lua](#tab/lua)

```lua
local Cheats = Script {}

function Cheats:Update(seconds)
    local down = self.Input:IsDown(Key.G) and self.Input:IsDown(Key.LeftShift)
    if down and not self.was then self.Scene.Progress:Set("gold", 999) end -- once, not in every picture while it is held
    self.was = down
end

return Cheats
```

***

The player can't change these, and a gamepad has none. Use them for yourself while you make the game.

## Hold to make it stronger

# [C#](#tab/csharp)

```csharp
public partial class ChargedShot : Behaviour
{
    public float FullAfter = 1.5f;
    [DataIgnore] public float LastShot; // for others to read, not for the Inspector

    private float _held;

    public override void Update(float seconds)
    {
        if (Input.Button("Shoot").IsDown) { _held += seconds; return; }
        if (_held <= 0) return;
        LastShot = MathF.Min(1, _held / FullAfter); // 0 to 1
        _held = 0;
        Log.Info($"a shot of {LastShot:P0}");
    }
}
```

# [Lua](#tab/lua)

```lua
local ChargedShot = Script {
    FullAfter = 1.5,
}

function ChargedShot:Start()
    self.held = 0
    self.LastShot = 0 -- other scripts can read it, and it is not in the Inspector
end

function ChargedShot:Update(seconds)
    if self.Input:Button("Shoot").IsDown then
        self.held = self.held + seconds
        return
    end
    if self.held <= 0 then return end
    self.LastShot = math.min(1, self.held / self.FullAfter) -- 0 to 1
    self.held = 0
    print(string.format("a shot of %.0f%%", self.LastShot * 100))
end

return ChargedShot
```

***

## Where the mouse points

`Input.Pointer` counts in pixels of the window. The camera knows which place in the scene that is.

# [C#](#tab/csharp)

```csharp
public partial class Crosshair : Behaviour
{
    private Vector2 _mouse;

    // 2D: puts this object under the mouse.
    public override void Update(float seconds) => Object.Position2D = _mouse;

    public override void Draw(Renderer renderer) =>
        _mouse = renderer.Camera.ScreenToWorld(Input.Pointer, renderer.ViewSize.Width, renderer.ViewSize.Height);
}
```

# [Lua](#tab/lua)

```lua
local Crosshair = Script {}

-- 2D: puts this object under the mouse.
function Crosshair:Update(seconds)
    if self.mouse then self.Object.Position2D = self.mouse end
end

function Crosshair:Draw(renderer)
    local size = renderer.ViewSize -- Item1 is its width, and Item2 its height
    self.mouse = renderer.Camera:ScreenToWorld(self.Input.Pointer, size.Item1, size.Item2)
end

return Crosshair
```

***

## Shoot at the mouse

# [C#](#tab/csharp)

```csharp
public partial class ShootsAtMouse : Behaviour
{
    public string Bullet = "Bullet"; // a prefab
    private Vector2 _mouse;

    public override void Update(float seconds)
    {
        if (Scene.PointerOnMenu || !Input.Button("Shoot").TakePress()) return;
        var way = _mouse - new Vector2(Object.WorldPosition.X, Object.WorldPosition.Y);
        var shot = Scene.Spawn(Bullet, Object.WorldPosition);
        shot.Rotation.Z = MathF.Atan2(way.Y, way.X) * 180 / MathF.PI;
    }

    public override void Draw(Renderer renderer) =>
        _mouse = renderer.Camera.ScreenToWorld(Input.Pointer, renderer.ViewSize.Width, renderer.ViewSize.Height);
}
```

# [Lua](#tab/lua)

```lua
local ShootsAtMouse = Script {
    Bullet = "Bullet", -- a prefab
}

function ShootsAtMouse:Update(seconds)
    if not self.mouse or self.Scene.PointerOnMenu or not self.Input:Button("Shoot"):TakePress() then return end
    local here = self.Object.WorldPosition
    local shot = self.Scene:Spawn(self.Bullet, here)
    shot.Rotation = Vector3(0, 0, math.deg(math.atan2(self.mouse.Y - here.Y, self.mouse.X - here.X)))
end

function ShootsAtMouse:Draw(renderer)
    local size = renderer.ViewSize -- Item1 is its width, and Item2 its height
    self.mouse = renderer.Camera:ScreenToWorld(self.Input.Pointer, size.Item1, size.Item2)
end

return ShootsAtMouse
```

***

Give the control **Shoot** the left mouse button in **Project > Settings**. The bullet can have `FliesAhead` from [Moving and turning](moving.md).
`PointerOnMenu` keeps a click on a button from being a shot. In a game [online](../../docs/online.md), the server has no mouse: there, ask `Player.PointsAt`.

## The wheel, and a stick

# [C#](#tab/csharp)

```csharp
public partial class Zooms : Behaviour
{
    // On the camera.
    public override void Update(float seconds)
    {
        var camera = Object.Get<GameCamera>()!;
        var by = Input.TakeWheel() + Input.Stick(PadStick.Right).Y * 5 * seconds;
        camera.ViewHeight = Math.Clamp(camera.ViewHeight * (1 - by * 0.1f), 200, 2000);
    }
}
```

# [Lua](#tab/lua)

```lua
local Zooms = Script {}

-- On the camera.
function Zooms:Update(seconds)
    local camera = self.Object:Get(GameCamera)
    local by = self.Input:TakeWheel() + self.Input:Stick(PadStick.Right).Y * 5 * seconds
    local height = camera.ViewHeight * (1 - by * 0.1)
    camera.ViewHeight = math.max(200, math.min(2000, height))
end

return Zooms
```

***
