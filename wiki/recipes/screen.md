# On the screen

## A health bar

On an object with a **Slider** whose **PlayerMovesIt** is off. It uses the `Health` of [Health and fighting](fighting.md).

# [C#](#tab/csharp)

```csharp
public partial class ShowsHealth : Behaviour
{
    public string Of = "Player";

    public override void Update(float seconds)
    {
        var bar = Object.Get<Slider>()!;
        var wanted = Scene.Find(Of)?.Get<Health>() is { } health ? health.Now / (float)health.Most : 0;
        bar.Value += (wanted - bar.Value) * MathF.Min(1, seconds * 10); // glides there
    }
}
```

# [Lua](#tab/lua)

```lua
local ShowsHealth = Script {
    Of = "Player",
}

function ShowsHealth:Update(seconds)
    local bar = self.Object:Get(Slider)
    local who = self.Scene:Find(self.Of)
    local health = who and who:Get(Health)
    local wanted = health and health.Now / health.Most or 0
    bar.Value = bar.Value + (wanted - bar.Value) * math.min(1, seconds * 10) -- glides there
end

return ShowsHealth
```

***

## A countdown

On an object with a **Screen Text**.

# [C#](#tab/csharp)

```csharp
public partial class Countdown : Behaviour
{
    public float Seconds = 60;
    [DataTip("The menu that opens when time is up.")]
    public string Menu = "Time is up";

    public override void Update(float seconds)
    {
        if (Seconds <= 0) return;
        Seconds = MathF.Max(0, Seconds - seconds);
        var left = (int)MathF.Ceiling(Seconds);
        var text = Object.Get<ScreenText>()!;
        text.Text = $"{left / 60}:{left % 60:00}";
        if (left <= 10) text.Color = new Vector4(1, 0.35f, 0.35f, 1);
        if (Seconds <= 0) Scene.OpenMenu(Menu);
    }
}
```

# [Lua](#tab/lua)

```lua
local Countdown = Script {
    Seconds = 60,
    Menu = Field("Time is up", { Tip = "The menu that opens when time is up." }),
}

function Countdown:Update(seconds)
    if self.Seconds <= 0 then return end
    self.Seconds = math.max(0, self.Seconds - seconds)
    local left = math.ceil(self.Seconds)
    local text = self.Object:Get(ScreenText)
    text.Text = string.format("%d:%02d", math.floor(left / 60), left % 60)
    if left <= 10 then text.Color = Vector4(1, 0.35, 0.35, 1) end
    if self.Seconds <= 0 then self.Scene:OpenMenu(self.Menu) end
end

return Countdown
```

***

## Letters one by one

For speech. On an object with a **Screen Text**; other scripts call `Say`. `Next` is a control of your own, for going on faster.

# [C#](#tab/csharp)

```csharp
public partial class Speech : Behaviour
{
    public string First = "Hello there.";
    public float LettersPerSecond = 40;

    private string _all = "";
    private float _shown;

    public bool Done => _shown >= _all.Length;

    public override void Start() => Say(First);

    public void Say(string text) => (_all, _shown) = (text, 0);

    public override void Update(float seconds)
    {
        if (Input.Button("Next").TakePress()) _shown = _all.Length;
        _shown = MathF.Min(_all.Length, _shown + LettersPerSecond * seconds);
        Object.Get<ScreenText>()!.Text = _all[..(int)_shown];
    }
}
```

# [Lua](#tab/lua)

```lua
local Speech = Script {
    First = "Hello there.",
    LettersPerSecond = 40,
}

function Speech:Start()
    self:Say(self.First)
end

function Speech:Say(text)
    self.all, self.shown = text, 0
end

function Speech:Done()
    return self.shown >= #self.all
end

function Speech:Update(seconds)
    if self.Input:Button("Next"):TakePress() then self.shown = #self.all end
    self.shown = math.min(#self.all, self.shown + self.LettersPerSecond * seconds)
    self.Object:Get(ScreenText).Text = self.all:sub(1, math.floor(self.shown))
end

return Speech
```

***

## Numbers that float up

Make a **Label** with this script into a prefab called `Number`. Then `FloatingNumber.Show(Scene, place, "-3")` in any script lets one
rise. In Lua it is `FloatingNumber.Show(self.Scene, place, "-3")`.

# [C#](#tab/csharp)

```csharp
public partial class FloatingNumber : Behaviour
{
    public float Life = 0.8f;
    public float Rises = 90;

    private float _age;

    public static void Show(Scene scene, Vector3 at, string text) => scene.Spawn("Number", at).Get<Label>()!.Text = text;

    public override void Update(float seconds)
    {
        _age += seconds;
        Object.Position += new Vector3(0, Rises * seconds, 0);
        Object.Get<Label>()!.Color.W = Math.Clamp(2 - 2 * _age / Life, 0, 1);
        if (_age >= Life) Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local FloatingNumber = Script {
    Life = 0.8,
    Rises = 90,
}

-- With a dot and not a colon, because it belongs to the script as a whole.
function FloatingNumber.Show(scene, at, text)
    scene:Spawn("Number", at):Get(Label).Text = text
end

function FloatingNumber:Start()
    self.age = 0
end

function FloatingNumber:Update(seconds)
    self.age = self.age + seconds
    self.Object.Position = self.Object.Position + Vector3(0, self.Rises * seconds, 0)
    self.Object:Get(Label).Color = Vector4(1, 1, 1, math.max(0, math.min(1, 2 - 2 * self.age / self.Life)))
    if self.age >= self.Life then self.Object:Destroy() end
end

return FloatingNumber
```

***
