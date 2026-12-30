# Making it feel good

## A camera that shakes

On the object with the **Game Camera**. Any script shakes it with `Scene.All<Shake>().FirstOrDefault()?.Add(0.5f)`, or
`self.Scene:All(Shake)[1]:Add(0.5)` in Lua. It tilts the camera, so it gets along
with **Follow**. Leave it off a 3D camera that the player turns.

# [C#](#tab/csharp)

```csharp
public partial class Shake : Behaviour
{
    [DataTip("Degrees at its strongest.")]
    public float Most = 4;
    [DataTip("How soon it is over: 2 is half a second.")]
    public float Calms = 2;

    private float _now;
    private float _straight;

    public override void Start() => _straight = Object.Rotation.Z;

    public void Add(float strength) => _now = MathF.Min(1, _now + strength);

    public override void Update(float seconds)
    {
        _now = MathF.Max(0, _now - Calms * seconds);
        var t = (float)Scene.Seconds;
        // Squared, so small knocks stay small. Two waves that never meet look like chance.
        Object.Rotation.Z = _straight + Most * _now * _now * (MathF.Sin(t * 71) + MathF.Sin(t * 113)) / 2;
    }
}
```

# [Lua](#tab/lua)

```lua
local Shake = Script {
    Most = Field(4, { Tip = "Degrees at its strongest." }),
    Calms = Field(2, { Tip = "How soon it is over: 2 is half a second." }),
}

function Shake:Start()
    self.now = 0
    self.straight = self.Object.Rotation
end

function Shake:Add(strength)
    self.now = math.min(1, self.now + strength)
end

function Shake:Update(seconds)
    self.now = math.max(0, self.now - self.Calms * seconds)
    local t = self.Scene.Seconds
    -- Squared, so small knocks stay small. Two waves that never meet look like chance.
    local tilt = self.Most * self.now * self.now * (math.sin(t * 71) + math.sin(t * 113)) / 2
    self.Object.Rotation = self.straight + Vector3(0, 0, tilt)
end

return Shake
```

***

## A white flash when hit

On something with a **Sprite** and the `Health` of [Health and fighting](fighting.md). A colour above 1 is brighter than the picture.

# [C#](#tab/csharp)

```csharp
public partial class FlashWhenHurt : Behaviour
{
    public Vector4 Flash = new(4, 4, 4, 1);

    private int _before;
    private float _left;
    private Vector4 _usual;

    public override void Start()
    {
        _usual = Object.Get<Sprite>()!.Color;
        _before = int.MinValue;
    }

    public override void Update(float seconds)
    {
        var now = Object.Get<Health>()!.Now;
        if (now < _before) _left = 0.1f;
        _before = now;
        _left -= seconds;
        Object.Get<Sprite>()!.Color = _left > 0 ? Flash : _usual;
    }
}
```

# [Lua](#tab/lua)

```lua
local FlashWhenHurt = Script {
    Flash = Vector4(4, 4, 4, 1),
}

function FlashWhenHurt:Start()
    self.usual = self.Object:Get(Sprite).Color
    self.left = 0
end

function FlashWhenHurt:Update(seconds)
    local now = self.Object:Get(Health).Now
    if self.before and now < self.before then self.left = 0.1 end
    self.before = now
    self.left = self.left - seconds
    self.Object:Get(Sprite).Color = self.left > 0 and self.Flash or self.usual
end

return FlashWhenHurt
```

***

## Squash and stretch

It lands flat and jumps long. On something with **Player Control**, 2D or 3D.

# [C#](#tab/csharp)

```csharp
public partial class Squash : Behaviour
{
    public float Amount = 0.25f;

    private bool _wasInAir;
    private float _now;
    private Vector3 _size;

    public override void Start() => _size = Object.Scale;

    public override void Update(float seconds)
    {
        if (_wasInAir != Object.InTheAir) _now = Object.InTheAir ? Amount : -Amount;
        _wasInAir = Object.InTheAir;
        _now *= MathF.Exp(-10 * seconds);
        Object.Scale = _size * new Vector3(1 - _now, 1 + _now, 1 - _now);
    }
}
```

# [Lua](#tab/lua)

```lua
local Squash = Script {
    Amount = 0.25,
}

function Squash:Start()
    self.size = self.Object.Scale
    self.now = 0
    self.wasInAir = false
end

function Squash:Update(seconds)
    local inAir = self.Object.InTheAir
    if self.wasInAir ~= inAir then self.now = inAir and self.Amount or -self.Amount end
    self.wasInAir = inAir
    self.now = self.now * math.exp(-10 * seconds)
    self.Object.Scale = self.size * Vector3(1 - self.now, 1 + self.now, 1 - self.now)
end

return Squash
```

***

The collider grows with the object, so keep the amount small.

## Fading in from black

On a **Panel** whose **Size** is 0, 0, which fills the screen, with a high **Layer**. `Out` fades to black and then goes to another scene.

# [C#](#tab/csharp)

```csharp
public partial class Fade : Behaviour
{
    public float Seconds = 0.5f;

    private float _dark = 1;
    private string? _next;

    public void Out(string scene) => _next = scene;

    public override void Update(float seconds)
    {
        _dark = Math.Clamp(_dark + (_next is null ? -seconds : seconds) / Seconds, 0, 1);
        Object.Get<Panel>()!.Color = new Vector4(0, 0, 0, _dark);
        if (_next is not null && _dark >= 1) Scene.Load(_next);
    }
}
```

# [Lua](#tab/lua)

```lua
local Fade = Script {
    Seconds = 0.5,
}

function Fade:Start()
    self.dark = 1
end

function Fade:Out(scene)
    self.next = scene
end

function Fade:Update(seconds)
    local by = (self.next and seconds or -seconds) / self.Seconds
    self.dark = math.max(0, math.min(1, self.dark + by))
    self.Object:Get(Panel).Color = Vector4(0, 0, 0, self.dark)
    if self.next and self.dark >= 1 then self.Scene:Load(self.next) end
end

return Fade
```

***

## Sounds that do not tire

The same sound at the same pitch every time is what makes footsteps and coins annoying.

# [C#](#tab/csharp)

```csharp
public partial class Coin : Behaviour
{
    public AssetId Sound;

    // Coins that follow quickly on each other climb a scale.
    private static double _last;
    private static int _step;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        _step = Scene.Seconds - _last is >= 0 and < 1 ? Math.Min(_step + 1, 12) : 0;
        _last = Scene.Seconds;
        Audio.Play(Sound, pitch: MathF.Pow(2, _step / 12f));
        Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local Coin = Script {
    Sound = Asset("Sound"),
}

-- Coins that follow quickly on each other climb a scale. All coins share these two.
local last, step = -1, 0

function Coin:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    local now = self.Scene.Seconds
    step = now - last < 1 and math.min(step + 1, 12) or 0
    last = now
    self.Audio:Play(self.Sound, nil, nil, 2 ^ (step / 12)) -- sound, bus, volume, pitch
    self.Object:Destroy()
end

return Coin
```

***
