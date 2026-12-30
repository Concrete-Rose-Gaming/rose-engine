# Time and chance

Time is counted in seconds. `Update` is told how long it was since the last picture, and `Scene.Seconds` is how long the scene has been playing.

## Do something after a while

# [C#](#tab/csharp)

```csharp
public partial class Fuse : Behaviour
{
    public float Seconds = 2;

    public override void Update(float seconds)
    {
        if (Seconds <= 0) return; // it is over
        Seconds -= seconds;
        if (Seconds <= 0) Log.Info("bang"); // just now
    }
}
```

# [Lua](#tab/lua)

```lua
local Fuse = Script {
    Seconds = 2,
}

function Fuse:Update(seconds)
    if self.Seconds <= 0 then return end -- it is over
    self.Seconds = self.Seconds - seconds
    if self.Seconds <= 0 then print("bang") end -- just now
end

return Fuse
```

***

## Do something again and again

# [C#](#tab/csharp)

```csharp
public partial class Ticks : Behaviour
{
    public float Every = 0.5f;
    [DataIgnore] public int Count;

    private float _wait;

    public override void Update(float seconds)
    {
        _wait += seconds;
        while (_wait >= Every) // while, not if: a slow picture may be worth two
        {
            _wait -= Every;
            Count++;
        }
    }
}
```

# [Lua](#tab/lua)

```lua
local Ticks = Script {
    Every = 0.5,
}

function Ticks:Start()
    self.wait = 0
    self.Count = 0
end

function Ticks:Update(seconds)
    self.wait = self.wait + seconds
    while self.wait >= self.Every do -- while, not if: a slow picture may be worth two
        self.wait = self.wait - self.Every
        self.Count = self.Count + 1
    end
end

return Ticks
```

***

## Not too often

# [C#](#tab/csharp)

```csharp
public partial class Whistle : Behaviour
{
    public AssetId Sound;
    public float Rest = 1;

    private double _next;

    public override void Update(float seconds)
    {
        if (!Input.Button("Whistle").TakePress() || Scene.Seconds < _next) return;
        _next = Scene.Seconds + Rest;
        Audio.Play(Sound);
    }
}
```

# [Lua](#tab/lua)

```lua
local Whistle = Script {
    Sound = Asset("Sound"),
    Rest = 1,
}

function Whistle:Start()
    self.next = 0
end

function Whistle:Update(seconds)
    if not self.Input:Button("Whistle"):TakePress() or self.Scene.Seconds < self.next then return end
    self.next = self.Scene.Seconds + self.Rest
    self.Audio:Play(self.Sound)
end

return Whistle
```

***

## Steps, one after the other

# [C#](#tab/csharp)

```csharp
public partial class Traffic : Behaviour
{
    [DataIgnore] public string Shows = "";
    private readonly (string Light, float Seconds)[] _steps = [("green", 5), ("yellow", 1), ("red", 4)];
    private int _step;
    private float _left;

    public override void Start() => Go(0);

    public override void Update(float seconds)
    {
        _left -= seconds;
        if (_left <= 0) Go((_step + 1) % _steps.Length);
    }

    private void Go(int step)
    {
        _step = step;
        (Shows, _left) = _steps[step];
    }
}
```

# [Lua](#tab/lua)

```lua
local Traffic = Script {}

local steps = {
    { Light = "green", Seconds = 5 },
    { Light = "yellow", Seconds = 1 },
    { Light = "red", Seconds = 4 },
}

function Traffic:Start()
    self:Go(1)
end

function Traffic:Update(seconds)
    self.left = self.left - seconds
    if self.left <= 0 then self:Go(self.step % #steps + 1) end -- after the last comes the first
end

function Traffic:Go(step)
    self.step = step
    self.Shows, self.left = steps[step].Light, steps[step].Seconds
end

return Traffic
```

***

## From here to there in a given time

# [C#](#tab/csharp)

```csharp
public partial class SlidesOpen : Behaviour
{
    public Vector3 By = new(0, 120, 0);
    public float Seconds = 0.8f;

    private Vector3 _from;
    private float _time;

    public override void Start() => _from = Object.Position;

    public override void Update(float seconds)
    {
        if (_time >= Seconds) return;
        _time += seconds;
        var part = Math.Clamp(_time / Seconds, 0, 1); // 0 at the start, 1 at the end
        part = part * part * (3 - 2 * part);          // begins and ends gently
        Object.Position = _from + By * part;
    }
}
```

# [Lua](#tab/lua)

```lua
local SlidesOpen = Script {
    By = Vector3(0, 120, 0),
    Seconds = 0.8,
}

function SlidesOpen:Start()
    self.from = self.Object.Position
    self.time = 0
end

function SlidesOpen:Update(seconds)
    if self.time >= self.Seconds then return end
    self.time = self.time + seconds
    local part = math.min(1, self.time / self.Seconds) -- 0 at the start, 1 at the end
    part = part * part * (3 - 2 * part)                -- begins and ends gently
    self.Object.Position = self.from + self.By * part
end

return SlidesOpen
```

***

## Slow motion for one object

There is no switch for the speed of the whole game. A script can go slower by itself:

# [C#](#tab/csharp)

```csharp
public partial class Slowed : Behaviour
{
    public float Pace = 0.3f; // 1 is the usual
    public float Speed = 100;

    public override void Update(float seconds)
    {
        seconds *= Pace;
        Object.Position.X += Speed * seconds;
    }
}
```

# [Lua](#tab/lua)

```lua
local Slowed = Script {
    Pace = 0.3, -- 1 is the usual
    Speed = 100,
}

function Slowed:Update(seconds)
    seconds = seconds * self.Pace
    self.Object.Position = self.Object.Position + Vector3(self.Speed * seconds, 0, 0)
end

return Slowed
```

***

## Chance

# [C#](#tab/csharp)

```csharp
public partial class Dice : Behaviour
{
    public override void Start()
    {
        var eyes = Random.Shared.Next(1, 7);           // 1 to 6: the last number is never reached
        var part = Random.Shared.NextSingle();         // 0 to 1
        var between = 50 + part * 100;                 // 50 to 150
        var lucky = Random.Shared.NextSingle() < 0.2f; // one time in five
        string[] names = ["Ann", "Bo", "Cy"];
        var name = names[Random.Shared.Next(names.Length)];
        Random.Shared.Shuffle(names);                  // mixes them
        Log.Info($"{eyes}, {between:0}, {lucky}, {name}, {string.Join(" ", names)}");
    }
}
```

# [Lua](#tab/lua)

```lua
local Dice = Script {}

function Dice:Start()
    local eyes = math.random(1, 6)       -- 1 to 6
    local part = math.random()           -- 0 to 1
    local between = 50 + part * 100      -- 50 to 150
    local lucky = math.random() < 0.2    -- one time in five
    local names = { "Ann", "Bo", "Cy" }
    local name = names[math.random(#names)]
    for i = #names, 2, -1 do             -- mixes them
        local other = math.random(i)
        names[i], names[other] = names[other], names[i]
    end
    print(eyes, math.floor(between), lucky, name, table.concat(names, " "))
end

return Dice
```

***

## Some more often than others

# [C#](#tab/csharp)

```csharp
public partial class Loot : Behaviour
{
    private readonly (string Prefab, int Weight)[] _table = [("Gold", 70), ("Potion", 25), ("Sword", 5)];

    public string Draw()
    {
        var number = Random.Shared.Next(_table.Sum(t => t.Weight)); // 0 to 99
        foreach (var (prefab, weight) in _table)
        {
            if (number < weight) return prefab;
            number -= weight;
        }
        return _table[0].Prefab;
    }

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        Scene.Spawn(Draw(), Object.WorldPosition);
        Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local Loot = Script {}

local prizes = {
    { Prefab = "Gold", Weight = 70 },
    { Prefab = "Potion", Weight = 25 },
    { Prefab = "Sword", Weight = 5 },
}

function Loot:Pick()
    local all = 0
    for _, prize in ipairs(prizes) do all = all + prize.Weight end
    local number = math.random(all) -- 1 to 100
    for _, prize in ipairs(prizes) do
        if number <= prize.Weight then return prize.Prefab end
        number = number - prize.Weight
    end
end

function Loot:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    self.Scene:Spawn(self:Pick(), self.Object.WorldPosition)
    self.Object:Destroy()
end

return Loot
```

***
