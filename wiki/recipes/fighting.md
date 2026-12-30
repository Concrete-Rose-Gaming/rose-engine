# Health and fighting

## Health

For anything that can be hurt: the player, an enemy, a crate. After a hit nothing hurts it for a moment, or spikes would take everything at once.

# [C#](#tab/csharp)

```csharp
public partial class Health : Behaviour
{
    public int Most = 3;
    [DataTip("Seconds after a hit in which nothing hurts it.")]
    public float SafeTime = 0.8f;
    [DataTip("The scene starts again when this one dies. For the player.")]
    public bool RestartsScene;

    public int Now { get; private set; }
    private float _safe;

    public override void Start() => Now = Most;

    public override void Update(float seconds) => _safe -= seconds;

    public void Hurt(int by)
    {
        if (_safe > 0 || Now <= 0) return;
        _safe = SafeTime;
        Now -= by;
        if (Now > 0) return;
        if (RestartsScene) Scene.Load(Scene.Name);
        else Object.Destroy();
    }

    public void Heal(int by) => Now = Math.Min(Most, Now + by);
}
```

# [Lua](#tab/lua)

```lua
local Health = Script {
    Most = Whole(3),
    SafeTime = Field(0.8, { Tip = "Seconds after a hit in which nothing hurts it." }),
    RestartsScene = Field(false, { Tip = "The scene starts again when this one dies. For the player." }),
}

function Health:Start()
    self.Now = self.Most
    self.safe = 0
end

function Health:Update(seconds)
    self.safe = self.safe - seconds
end

function Health:Hurt(by)
    if self.safe > 0 or self.Now <= 0 then return end
    self.safe = self.SafeTime
    self.Now = self.Now - by
    if self.Now > 0 then return end
    if self.RestartsScene then
        self.Scene:Load(self.Scene.Name)
    else
        self.Object:Destroy()
    end
end

function Health:Heal(by)
    self.Now = math.min(self.Most, self.Now + by)
end

return Health
```

***

## Something that hurts

Spikes, fire, an enemy's body. It goes on hurting for as long as they touch.

# [C#](#tab/csharp)

```csharp
public partial class Hurts : Behaviour
{
    public int Damage = 1;

    private readonly List<SceneObject> _touching = [];

    public override void OnTouch(SceneObject other) => _touching.Add(other);
    public override void OnLeave(SceneObject other) => _touching.Remove(other);

    public override void Update(float seconds)
    {
        foreach (var other in _touching) other.Get<Health>()?.Hurt(Damage);
    }
}
```

# [Lua](#tab/lua)

```lua
local Hurts = Script {
    Damage = Whole(1),
}

function Hurts:Start()
    self.touching = {}
end

function Hurts:OnTouch(other) self.touching[other] = true end
function Hurts:OnLeave(other) self.touching[other] = nil end

function Hurts:Update(seconds)
    for other in pairs(self.touching) do
        local health = other:Get(Health)
        if health then health:Hurt(self.Damage) end
    end
end

return Hurts
```

***

## A potion

# [C#](#tab/csharp)

```csharp
public partial class Potion : Behaviour
{
    public int Heals = 1;
    public AssetId Sound;

    public override void OnTouch(SceneObject other)
    {
        // Left lying for later by somebody who is well.
        if (other.Get<Health>() is not { } health || other.Get<PlayerControl>() is null || health.Now >= health.Most) return;
        health.Heal(Heals);
        Audio.Play(Sound);
        Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local Potion = Script {
    Heals = Whole(1),
    Sound = Asset("Sound"),
}

function Potion:OnTouch(other)
    local health = other:Get(Health)
    -- Left lying for later by somebody who is well.
    if not health or not other:Get(PlayerControl) or health.Now >= health.Most then return end
    health:Heal(self.Heals)
    self.Audio:Play(self.Sound)
    self.Object:Destroy()
end

return Potion
```

***

## Shooting

This goes on the player, in 2D. `Shoot` is a control of your own: add it in **Project > Settings**, with a key or a mouse button. It shoots the way the
player looks. In a game whose player comes in at a **Player Start**, it aims at the pointer instead, online too.

# [C#](#tab/csharp)

```csharp
public partial class Shoots : Behaviour
{
    [DataTip("A prefab with a Bullet script.")]
    public string Shot = "Bullet";
    [DataTip("Shots in a second, while the button is held.")]
    public float Rate = 5;

    private float _wait;

    public override void Update(float seconds)
    {
        _wait -= seconds;
        if (_wait > 0 || !Input.Button("Shoot").IsDown) return;
        _wait = 1 / Rate;

        var here = Object.WorldPosition;
        var way = Object.Get<Sprite>() is { FlipX: true } ? -Vector3.UnitX : Vector3.UnitX;
        if (Player is { } me) way = new Vector3(me.PointsAt, here.Z) - here;
        if (way.Length() < 1) return;
        var bullet = Scene.Spawn(Shot, here).Get<Bullet>()!;
        (bullet.Way, bullet.From) = (Vector3.Normalize(way), Object);
    }
}
```

# [Lua](#tab/lua)

```lua
local Shoots = Script {
    Shot = Field("Bullet", { Tip = "A prefab with a Bullet script." }),
    Rate = Field(5, { Tip = "Shots in a second, while the button is held." }),
}

function Shoots:Start()
    self.wait = 0
end

function Shoots:Update(seconds)
    self.wait = self.wait - seconds
    if self.wait > 0 or not self.Input:Button("Shoot").IsDown then return end
    self.wait = 1 / self.Rate

    local here = self.Object.WorldPosition
    local sprite = self.Object:Get(Sprite)
    local way = Vector3(sprite and sprite.FlipX and -1 or 1, 0, 0)
    if self.Player then way = Vector3(self.Player.PointsAt, here.Z) - here end
    if way:Length() < 1 then return end
    local bullet = self.Scene:Spawn(self.Shot, here):Get(Bullet)
    bullet.Way, bullet.From = Vector3.Normalize(way), self.Object
end

return Shoots
```

***

And this goes on the bullet: a small sprite with a **Ball Collider** that is not **Solid**, made into a prefab called `Bullet`.

# [C#](#tab/csharp)

```csharp
public partial class Bullet : Behaviour
{
    public float Speed = 900;
    public int Damage = 1;
    [DataTip("Seconds until it goes away by itself.")]
    public float Life = 2;

    [DataIgnore] public Vector3 Way = Vector3.UnitX;
    [DataIgnore] public SceneObject? From;

    public override void FixedUpdate(float seconds)
    {
        Life -= seconds;
        // Look ahead, or a fast one would jump over a thin wall.
        var step = Speed * seconds;
        if (Scene.Look(Object.WorldPosition, Way, step, except: From) is { } hit)
        {
            hit.Object.Get<Health>()?.Hurt(Damage);
            Object.Destroy();
            return;
        }
        Object.WorldPosition += Way * step;
        if (Life <= 0) Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local Bullet = Script {
    Speed = 900,
    Damage = Whole(1),
    Life = Field(2, { Tip = "Seconds until it goes away by itself." }),
}

-- Who shoots it sets Way, which is where it flies, and From, which it does not hit.
function Bullet:FixedUpdate(seconds)
    self.Life = self.Life - seconds
    -- Look ahead, or a fast one would jump over a thin wall.
    local way, step = self.Way or Vector3.UnitX, self.Speed * seconds
    local hit = self.Scene:Look(self.Object.WorldPosition, way, step, self.From)
    if hit then
        local health = hit.Object:Get(Health)
        if health then health:Hurt(self.Damage) end
        self.Object:Destroy()
        return
    end
    self.Object.WorldPosition = self.Object.WorldPosition + way * step
    if self.Life <= 0 then self.Object:Destroy() end
end

return Bullet
```

***

## A dash

A burst of speed in the direction of the keys, for something with **Player Control**. Add `Dash` in **Project > Settings**.

# [C#](#tab/csharp)

```csharp
public partial class Dash : Behaviour
{
    public float Speed = 1200;
    public float Lasts = 0.15f;
    public float Rest = 0.6f;

    private float _left, _rest;
    private Vector3 _way;

    public override void FixedUpdate(float seconds)
    {
        _rest -= seconds;
        if (_rest <= 0 && Input.Button("Dash").TakePress())
        {
            var way = new Vector3(Input.Button("Right").Value - Input.Button("Left").Value, 0, 0);
            if (way != Vector3.Zero) (_way, _left, _rest) = (Vector3.Normalize(way), Lasts, Rest);
        }
        if (_left <= 0) return;
        _left -= seconds;
        Object.Move(_way * Speed * seconds); // stops at walls
    }
}
```

# [Lua](#tab/lua)

```lua
local Dash = Script {
    Speed = 1200,
    Lasts = 0.15,
    Rest = 0.6,
}

function Dash:Start()
    self.left, self.rest = 0, 0
end

function Dash:FixedUpdate(seconds)
    self.rest = self.rest - seconds
    if self.rest <= 0 and self.Input:Button("Dash"):TakePress() then
        local way = self.Input:Button("Right").Value - self.Input:Button("Left").Value
        if way ~= 0 then
            self.way = Vector3(way > 0 and 1 or -1, 0, 0)
            self.left, self.rest = self.Lasts, self.Rest
        end
    end
    if self.left <= 0 then return end
    self.left = self.left - seconds
    self.Object:Move(self.way * self.Speed * seconds) -- stops at walls
end

return Dash
```

***
