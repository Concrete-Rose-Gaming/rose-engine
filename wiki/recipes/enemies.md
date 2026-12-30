# Enemies

Going back and forth is in the 2D and 3D starters, as the script **Patrol**. These go further.

## One that chases what it sees

It waits until nothing solid is between it and the player, follows, and gives up when it has not seen them for a while. Give it a collider.

# [C#](#tab/csharp)

```csharp
public partial class Hunter : Behaviour
{
    public string Prey = "Player";
    public float Sight = 500;
    public float Speed = 140;
    [DataTip("Seconds it goes on after it lost sight.")]
    public float Remembers = 1.5f;

    private float _knows;
    private Vector3 _lastSeen;

    public override void FixedUpdate(float seconds)
    {
        _knows -= seconds;
        if (Scene.Find(Prey) is { } prey && Sees(prey)) (_knows, _lastSeen) = (Remembers, prey.WorldPosition);
        if (_knows <= 0) return;
        var way = _lastSeen - Object.WorldPosition;
        var step = Speed * seconds;
        if (way.Length() > step) Object.Move(Vector3.Normalize(way) * step);
    }

    private bool Sees(SceneObject prey) =>
        Scene.Look(Object.WorldPosition, prey.WorldPosition - Object.WorldPosition, Sight, except: Object)?.Object == prey;
}
```

# [Lua](#tab/lua)

```lua
local Hunter = Script {
    Prey = "Player",
    Sight = 500,
    Speed = 140,
    Remembers = Field(1.5, { Tip = "Seconds it goes on after it lost sight." }),
}

function Hunter:Start()
    self.knows = 0
end

function Hunter:FixedUpdate(seconds)
    self.knows = self.knows - seconds
    local prey = self.Scene:Find(self.Prey)
    if prey and self:Sees(prey) then self.knows, self.lastSeen = self.Remembers, prey.WorldPosition end
    if self.knows <= 0 then return end
    local way = self.lastSeen - self.Object.WorldPosition
    local step = self.Speed * seconds
    if way:Length() > step then self.Object:Move(Vector3.Normalize(way) * step) end
end

function Hunter:Sees(prey)
    local here = self.Object.WorldPosition
    local seen = self.Scene:Look(here, prey.WorldPosition - here, self.Sight, self.Object)
    return seen and seen.Object == prey
end

return Hunter
```

***

It walks straight at the player, and slides along walls. It does not find its way around a maze.

## One that keeps its distance and shoots

It uses the `Bullet` of [Health and fighting](fighting.md).

# [C#](#tab/csharp)

```csharp
public partial class Archer : Behaviour
{
    public string Prey = "Player";
    public string Shot = "Bullet";
    public float Sight = 600;
    public float Likes = 300;
    public float Speed = 90;
    public float SecondsBetween = 1.2f;

    private float _wait;

    public override void FixedUpdate(float seconds)
    {
        _wait -= seconds;
        if (Scene.Find(Prey) is not { } prey) return;
        var way = prey.WorldPosition - Object.WorldPosition;
        var distance = way.Length();
        if (distance > Sight || distance < 1) return;
        way /= distance;

        // Closer when far away, back when too near, and still in between.
        if (MathF.Abs(distance - Likes) > 40) Object.Move(way * MathF.Sign(distance - Likes) * Speed * seconds);

        if (_wait > 0) return;
        _wait = SecondsBetween;
        var bullet = Scene.Spawn(Shot, Object.WorldPosition).Get<Bullet>()!;
        (bullet.Way, bullet.From) = (way, Object);
    }
}
```

# [Lua](#tab/lua)

```lua
local Archer = Script {
    Prey = "Player",
    Shot = "Bullet",
    Sight = 600,
    Likes = 300,
    Speed = 90,
    SecondsBetween = 1.2,
}

function Archer:Start()
    self.wait = 0
end

function Archer:FixedUpdate(seconds)
    self.wait = self.wait - seconds
    local prey = self.Scene:Find(self.Prey)
    if not prey then return end
    local way = prey.WorldPosition - self.Object.WorldPosition
    local distance = way:Length()
    if distance > self.Sight or distance < 1 then return end
    way = way / distance

    -- Closer when far away, back when too near, and still in between.
    if distance - self.Likes > 40 then
        self.Object:Move(way * self.Speed * seconds)
    elseif distance - self.Likes < -40 then
        self.Object:Move(-way * self.Speed * seconds)
    end

    if self.wait > 0 then return end
    self.wait = self.SecondsBetween
    local bullet = self.Scene:Spawn(self.Shot, self.Object.WorldPosition):Get(Bullet)
    bullet.Way, bullet.From = way, self.Object
end

return Archer
```

***

## Waves

Put this on an empty object. It lets out a wave, waits until all of it is gone, and sends a bigger one. Other scripts can read `Wave`.

# [C#](#tab/csharp)

```csharp
public partial class Waves : Behaviour
{
    [DataTip("The prefab to send.")]
    public string Enemy = "Enemy";
    public int First = 3;
    public int MoreEachTime = 2;
    public float Pause = 2;
    [DataTip("How far from this object they come out.")]
    public float Around = 300;

    public int Wave { get; private set; }
    private readonly List<SceneObject> _alive = [];
    private float _wait;

    public override void Update(float seconds)
    {
        _alive.RemoveAll(o => o.Destroyed);
        if (_alive.Count > 0) { _wait = Pause; return; }
        _wait -= seconds;
        if (_wait > 0) return;

        var many = First + MoreEachTime * Wave++;
        for (var i = 0; i < many; i++)
        {
            var (y, x) = MathF.SinCos(MathF.Tau * i / many);
            _alive.Add(Scene.Spawn(Enemy, Object.WorldPosition + new Vector3(x, y, 0) * Around));
        }
        Log.Info($"Wave {Wave}: {many}");
    }
}
```

# [Lua](#tab/lua)

```lua
local Waves = Script {
    Enemy = Field("Enemy", { Tip = "The prefab to send." }),
    First = Whole(3),
    MoreEachTime = Whole(2),
    Pause = 2,
    Around = Field(300, { Tip = "How far from this object they come out." }),
}

function Waves:Start()
    self.Wave = 0
    self.alive = {}
    self.wait = 0
end

function Waves:Update(seconds)
    for i = #self.alive, 1, -1 do
        if self.alive[i].Destroyed then table.remove(self.alive, i) end
    end
    if #self.alive > 0 then
        self.wait = self.Pause
        return
    end
    self.wait = self.wait - seconds
    if self.wait > 0 then return end

    local many = self.First + self.MoreEachTime * self.Wave
    self.Wave = self.Wave + 1
    for i = 1, many do
        local turn = 2 * math.pi * i / many
        local place = self.Object.WorldPosition + Vector3(math.cos(turn), math.sin(turn), 0) * self.Around
        table.insert(self.alive, self.Scene:Spawn(self.Enemy, place))
    end
    print("Wave " .. self.Wave .. ": " .. many)
end

return Waves
```

***
