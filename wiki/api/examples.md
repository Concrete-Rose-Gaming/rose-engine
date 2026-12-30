---
uid: 'Rose.Scenes.Sprite'
example: [*content]
---

A character that looks the way it goes, and swings once when asked:

# [C#](#tab/csharp)

```csharp
public partial class SpriteSample : Behaviour
{
    public override void Update(float seconds)
    {
        var sprite = Object.Get<Sprite>()!;
        var way = Input.Button("Right").Value - Input.Button("Left").Value;
        if (way != 0) sprite.FlipX = way < 0;
        if (Input.Button("Hit").TakePress()) sprite.Play("swing"); // a tag in its Aseprite file, once
        sprite.Color = sprite.Playing == "swing" ? new Vector4(1, 0.8f, 0.8f, 1) : Vector4.One;
    }
}
```

# [Lua](#tab/lua)

```lua
local SpriteSample = Script {}

function SpriteSample:Update(seconds)
    local sprite = self.Object:Get(Sprite)
    local way = self.Input:Button("Right").Value - self.Input:Button("Left").Value
    if way ~= 0 then sprite.FlipX = way < 0 end
    if self.Input:Button("Hit"):TakePress() then sprite:Play("swing") end -- a tag in its Aseprite file, once
    sprite.Color = sprite.Playing == "swing" and Vector4(1, 0.8, 0.8, 1) or Vector4.One
end

return SpriteSample
```

***

---
uid: 'Rose.Scenes.Shape3D'
example: [*content]
---

A box that becomes a ball, and turns gold, when it is touched:

# [C#](#tab/csharp)

```csharp
public partial class Shape3DSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        var shape = Object.Get<Shape3D>()!;
        shape.Shape = ShapeKind.Ball;
        shape.Color = new Vector4(1, 0.8f, 0.3f, 1);
        shape.Metallic = 1;   // these two show in scenes with realistic light
        shape.Roughness = 0.3f;
    }
}
```

# [Lua](#tab/lua)

```lua
local Shape3DSample = Script {}

function Shape3DSample:OnTouch(other)
    local shape = self.Object:Get(Shape3D)
    shape.Shape = ShapeKind.Ball
    shape.Color = Vector4(1, 0.8, 0.3, 1)
    shape.Metallic = 1 -- these two show in scenes with realistic light
    shape.Roughness = 0.3
end

return Shape3DSample
```

***

---
uid: 'Rose.Scenes.Model3D'
example: [*content]
---

Waves once with one arm, while the legs go on walking:

# [C#](#tab/csharp)

```csharp
public partial class Model3DSample : Behaviour
{
    public override void Update(float seconds)
    {
        var model = Object.Get<Model3D>()!;
        if (model.Playing is null && Input.Button("Wave").TakePress()) model.Play("wave", from: "arm-right");
    }
}
```

# [Lua](#tab/lua)

```lua
local Model3DSample = Script {}

function Model3DSample:Update(seconds)
    local model = self.Object:Get(Model3D)
    if not model.Playing and self.Input:Button("Wave"):TakePress() then model:Play("wave", "arm-right") end
end

return Model3DSample
```

***

---
uid: 'Rose.Scenes.Material'
example: [*content]
---

Water that grows clearer and glows. Every object made of this material changes with it:

# [C#](#tab/csharp)

```csharp
public partial class MaterialSample : Behaviour
{
    public Material? Water; // choose one from Content in the Inspector

    public override void Update(float seconds)
    {
        if (Water is null) return;
        Water.Opacity = 0.6f + 0.2f * MathF.Sin((float)Scene.Seconds);
        Water.GlowStrength = 0.5f;
    }
}
```

# [Lua](#tab/lua)

```lua
local MaterialSample = Script {
    Water = Data(Material), -- choose one from Content in the Inspector
}

function MaterialSample:Update(seconds)
    if not self.Water then return end
    self.Water.Opacity = 0.6 + 0.2 * math.sin(self.Scene.Seconds)
    self.Water.GlowStrength = 0.5
end

return MaterialSample
```

***

---
uid: 'Rose.Scenes.Label'
example: [*content]
---

A name above somebody's head. The label is on this object, which hangs on them:

# [C#](#tab/csharp)

```csharp
public partial class LabelSample : Behaviour
{
    public override void Start()
    {
        var label = Object.Get<Label>()!;
        label.Text = Object.Parent?.Name ?? "Nobody";
        label.Color = new Vector4(1, 1, 0.6f, 1);
    }
}
```

# [Lua](#tab/lua)

```lua
local LabelSample = Script {}

function LabelSample:Start()
    local label = self.Object:Get(Label)
    local parent = self.Object.Parent
    label.Text = parent and parent.Name or "Nobody"
    label.Color = Vector4(1, 1, 0.6, 1)
end

return LabelSample
```

***

---
uid: 'Rose.Scenes.Particles'
example: [*content]
---

A puff of dust at each landing. Set **Rate** to 0, so that nothing comes out by itself:

# [C#](#tab/csharp)

```csharp
public partial class ParticlesSample : Behaviour
{
    private bool _wasInTheAir;

    public override void Update(float seconds)
    {
        if (_wasInTheAir && !Object.InTheAir) Object.Get<Particles>()!.Emit(12);
        _wasInTheAir = Object.InTheAir;
    }
}
```

# [Lua](#tab/lua)

```lua
local ParticlesSample = Script {}

function ParticlesSample:Update(seconds)
    local inTheAir = self.Object.InTheAir
    if self.wasInTheAir and not inTheAir then self.Object:Get(Particles):Emit(12) end
    self.wasInTheAir = inTheAir
end

return ParticlesSample
```

***

---
uid: 'Rose.Scenes.Animations'
example: [*content]
---

A chest with a clip that opens it, and one that shuts it:

# [C#](#tab/csharp)

```csharp
public partial class AnimationsSample : Behaviour
{
    private bool _open;

    public override void OnTouch(SceneObject other)
    {
        _open = !_open;
        Object.Get<Animations>()!.Play(_open ? "open" : "shut", fade: 0.2f); // from where it is now
    }
}
```

# [Lua](#tab/lua)

```lua
local AnimationsSample = Script {}

function AnimationsSample:OnTouch(other)
    self.open = not self.open
    self.Object:Get(Animations):Play(self.open and "open" or "shut", 0.2) -- from where it is now, in 0.2 seconds
end

return AnimationsSample
```

***

---
uid: 'Rose.Scenes.GameCamera'
example: [*content]
---

Holding a button looks closer, and the camera follows somebody else after a touch:

# [C#](#tab/csharp)

```csharp
public partial class GameCameraSample : Behaviour
{
    public override void Update(float seconds)
    {
        var camera = Object.Get<GameCamera>()!;
        var wanted = Input.Button("Look").IsDown ? 360 : 720f;
        camera.ViewHeight += (wanted - camera.ViewHeight) * MathF.Min(1, 6 * seconds); // softly
        if (Input.Button("Other").TakePress()) camera.Follow = "Dog";
    }
}
```

# [Lua](#tab/lua)

```lua
local GameCameraSample = Script {}

function GameCameraSample:Update(seconds)
    local camera = self.Object:Get(GameCamera)
    local wanted = self.Input:Button("Look").IsDown and 360 or 720
    camera.ViewHeight = camera.ViewHeight + (wanted - camera.ViewHeight) * math.min(1, 6 * seconds) -- softly
    if self.Input:Button("Other"):TakePress() then camera.Follow = "Dog" end
end

return GameCameraSample
```

***

---
uid: 'Rose.Scenes.CameraEffects'
example: [*content]
---

The picture loses its colours, and its corners grow red, as health goes down:

# [C#](#tab/csharp)

```csharp
public partial class CameraEffectsSample : Behaviour
{
    [DataRange(0, 1)] public float Health = 1;

    public override void Update(float seconds)
    {
        var effects = Object.Get<CameraEffects>()!; // on the camera
        effects.Saturation = Health;
        effects.CornerColor = new Vector3(0.6f, 0, 0);
        effects.Corners = 1 - Health;
    }
}
```

# [Lua](#tab/lua)

```lua
local CameraEffectsSample = Script {
    Health = Field(1, { Min = 0, Max = 1 }),
}

function CameraEffectsSample:Update(seconds)
    local effects = self.Object:Get(CameraEffects) -- on the camera
    effects.Saturation = self.Health
    effects.CornerColor = Vector3(0.6, 0, 0)
    effects.Corners = 1 - self.Health
end

return CameraEffectsSample
```

***

---
uid: 'Rose.Scenes.PictureShader'
example: [*content]
---

Fades a shader of your own in and out:

# [C#](#tab/csharp)

```csharp
public partial class PictureShaderSample : Behaviour
{
    public bool Dreaming;

    public override void Update(float seconds)
    {
        var shader = Object.Get<PictureShader>()!;
        shader.Amount = Math.Clamp(shader.Amount + (Dreaming ? seconds : -seconds), 0, 1);
    }
}
```

# [Lua](#tab/lua)

```lua
local PictureShaderSample = Script {
    Dreaming = false,
}

function PictureShaderSample:Update(seconds)
    local shader = self.Object:Get(PictureShader)
    local amount = shader.Amount + (self.Dreaming and seconds or -seconds)
    shader.Amount = math.max(0, math.min(1, amount))
end

return PictureShaderSample
```

***

---
uid: 'Rose.Scenes.CameraPicture'
example: [*content]
---

A television that changes the channel:

# [C#](#tab/csharp)

```csharp
public partial class CameraPictureSample : Behaviour
{
    private readonly string[] _cameras = ["Garden camera", "Cellar camera"];
    private int _now;

    public override void OnTouch(SceneObject other)
    {
        _now = (_now + 1) % _cameras.Length;
        Object.Get<CameraPicture>()!.Camera = _cameras[_now];
    }
}
```

# [Lua](#tab/lua)

```lua
local CameraPictureSample = Script {}

local cameras = { "Garden camera", "Cellar camera" }

function CameraPictureSample:Start()
    self.now = 1
end

function CameraPictureSample:OnTouch(other)
    self.now = self.now % #cameras + 1
    self.Object:Get(CameraPicture).Camera = cameras[self.now]
end

return CameraPictureSample
```

***

---
uid: 'Rose.Scenes.Daylight'
example: [*content]
---

A whole day in two minutes:

# [C#](#tab/csharp)

```csharp
public partial class DaylightSample : Behaviour
{
    public override void Update(float seconds)
    {
        var day = (float)(Scene.Seconds / 120 % 1);         // 0 to 1
        var height = MathF.Sin(day * MathF.Tau);            // below 0 it is night
        var light = Object.Get<Daylight>()!;
        light.SunStrength = MathF.Max(0.1f, height);
        light.SkyStrength = MathF.Max(0.2f, height);
        light.SunColor = Vector3.Lerp(new(1, 0.5f, 0.3f), Vector3.One, MathF.Max(0, height));
        Scene.Sun = new Vector2(MathF.Max(5, height * 80), -40); // how high it is, and from where, in degrees
    }
}
```

# [Lua](#tab/lua)

```lua
local DaylightSample = Script {}

function DaylightSample:Update(seconds)
    local day = self.Scene.Seconds / 120 % 1      -- 0 to 1
    local height = math.sin(day * 2 * math.pi)    -- below 0 it is night
    local light = self.Object:Get(Daylight)
    light.SunStrength = math.max(0.1, height)
    light.SkyStrength = math.max(0.2, height)
    light.SunColor = Vector3.Lerp(Vector3(1, 0.5, 0.3), Vector3.One, math.max(0, height))
    self.Scene.Sun = Vector2(math.max(5, height * 80), -40) -- how high it is, and from where, in degrees
end

return DaylightSample
```

***

---
uid: 'Rose.Scenes.PlayerControl'
example: [*content]
---

Boots that give a second jump:

# [C#](#tab/csharp)

```csharp
public partial class PlayerControlSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not { } control) return;
        control.Jumps = 2;
        control.Speed *= 1.2f;
        Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local PlayerControlSample = Script {}

function PlayerControlSample:OnTouch(other)
    local control = other:Get(PlayerControl)
    if not control then return end
    control.Jumps = 2
    control.Speed = control.Speed * 1.2
    self.Object:Destroy()
end

return PlayerControlSample
```

***

---
uid: 'Rose.Scenes.Spin'
example: [*content]
---

A fan that slows down when it is switched off:

# [C#](#tab/csharp)

```csharp
public partial class SpinSample : Behaviour
{
    public bool On = true;

    public override void Update(float seconds)
    {
        var spin = Object.Get<Spin>()!;
        var wanted = On ? 720f : 0;
        spin.Speed.Z += (wanted - spin.Speed.Z) * MathF.Min(1, 2 * seconds);
    }
}
```

# [Lua](#tab/lua)

```lua
local SpinSample = Script {
    On = true,
}

function SpinSample:Update(seconds)
    local spin = self.Object:Get(Spin)
    local wanted = self.On and 720 or 0
    spin.Speed = spin.Speed + Vector3(0, 0, (wanted - spin.Speed.Z) * math.min(1, 2 * seconds))
end

return SpinSample
```

***

---
uid: 'Rose.Scenes.Body'
example: [*content]
---

Kicked away from who touches it:

# [C#](#tab/csharp)

```csharp
public partial class BodySample : Behaviour
{
    public float Kick = 500;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is null) return;
        var way = Vector3.Normalize(Object.WorldPosition - other.WorldPosition);
        Object.Get<Body>()!.Velocity = way * Kick + new Vector3(0, 200, 0);
    }
}
```

# [Lua](#tab/lua)

```lua
local BodySample = Script {
    Kick = 500,
}

function BodySample:OnTouch(other)
    if not other:Get(PlayerControl) then return end
    local way = Vector3.Normalize(self.Object.WorldPosition - other.WorldPosition)
    self.Object:Get(Body).Velocity = way * self.Kick + Vector3(0, 200, 0)
end

return BodySample
```

***

---
uid: 'Rose.Scenes.Collider'
example: [*content]
---

A door that lets people through once it is open. This works with every kind of collider:

# [C#](#tab/csharp)

```csharp
public partial class ColliderSample : Behaviour
{
    public void Open()
    {
        Object.Get<Collider>()!.Solid = false; // it still notices touches
        if (Object.Get<Sprite>() is { } sprite) sprite.Color.W = 0.3f;
    }

    public override void OnTouch(SceneObject other)
    {
        if (Scene.Progress.Get("has key", false)) Open();
    }
}
```

# [Lua](#tab/lua)

```lua
local ColliderSample = Script {}

function ColliderSample:Open()
    self.Object:Get(Collider).Solid = false -- it still notices touches
    local sprite = self.Object:Get(Sprite)
    if sprite then sprite.Color = Vector4(1, 1, 1, 0.3) end
end

function ColliderSample:OnTouch(other)
    if self.Scene.Progress:Get("has key", false) then self:Open() end
end

return ColliderSample
```

***

---
uid: 'Rose.Scenes.BoxCollider'
example: [*content]
---

A box made by a script, with a collider of the same size:

# [C#](#tab/csharp)

```csharp
public partial class BoxColliderSample : Behaviour
{
    public override void Start()
    {
        var wall = Scene.Add("Wall");
        wall.Position = Object.WorldPosition + new Vector3(0, 100, 0);
        wall.Add(new Sprite { Size = new(200, 20) });
        wall.Add(new BoxCollider { Size = new(200, 20, 1) });
    }
}
```

# [Lua](#tab/lua)

```lua
local BoxColliderSample = Script {}

function BoxColliderSample:Start()
    local wall = self.Scene:Add("Wall")
    wall.Position = self.Object.WorldPosition + Vector3(0, 100, 0)
    wall:Add(Sprite).Size = Vector2(200, 20)
    wall:Add(BoxCollider).Size = Vector3(200, 20, 1)
end

return BoxColliderSample
```

***

---
uid: 'Rose.Scenes.BallCollider'
example: [*content]
---

A bubble that grows until it touches something:

# [C#](#tab/csharp)

```csharp
public partial class BallColliderSample : Behaviour
{
    private bool _done;

    public override void Update(float seconds)
    {
        if (!_done) Object.Get<BallCollider>()!.Radius += 20 * seconds;
    }

    public override void OnTouch(SceneObject other) => _done = true;
}
```

# [Lua](#tab/lua)

```lua
local BallColliderSample = Script {}

function BallColliderSample:Update(seconds)
    if self.done then return end
    local ball = self.Object:Get(BallCollider)
    ball.Radius = ball.Radius + 20 * seconds
end

function BallColliderSample:OnTouch(other)
    self.done = true
end

return BallColliderSample
```

***

---
uid: 'Rose.Scenes.CapsuleCollider'
example: [*content]
---

Ducking makes somebody half as high, with the feet where they were:

# [C#](#tab/csharp)

```csharp
public partial class CapsuleColliderSample : Behaviour
{
    public override void Update(float seconds)
    {
        var body = Object.Get<CapsuleCollider>()!;
        var ducks = Input.Button("Duck").IsDown;
        body.Height = ducks ? 32 : 64;
        body.Offset.Y = ducks ? -16 : 0;
    }
}
```

# [Lua](#tab/lua)

```lua
local CapsuleColliderSample = Script {}

function CapsuleColliderSample:Update(seconds)
    local body = self.Object:Get(CapsuleCollider)
    local ducks = self.Input:Button("Duck").IsDown
    body.Height = ducks and 32 or 64
    body.Offset = Vector3(0, ducks and -16 or 0, 0)
end

return CapsuleColliderSample
```

***

---
uid: 'Rose.Scenes.RampCollider'
example: [*content]
---

A ramp made by a script, to walk up:

# [C#](#tab/csharp)

```csharp
public partial class RampColliderSample : Behaviour
{
    public override void Start()
    {
        var ramp = Scene.Add("Ramp");
        ramp.Position = Object.WorldPosition;
        ramp.Add(new RampCollider { Size = new(200, 60, 1) });
    }
}
```

# [Lua](#tab/lua)

```lua
local RampColliderSample = Script {}

function RampColliderSample:Start()
    local ramp = self.Scene:Add("Ramp")
    ramp.Position = self.Object.WorldPosition
    ramp:Add(RampCollider).Size = Vector3(200, 60, 1)
end

return RampColliderSample
```

***

---
uid: 'Rose.Scenes.SoundSource'
example: [*content]
---

A radio that is switched on and off:

# [C#](#tab/csharp)

```csharp
public partial class SoundSourceSample : Behaviour
{
    private bool _on;

    public override void OnTouch(SceneObject other)
    {
        var radio = Object.Get<SoundSource>()!; // with Loop and In World on, and Play On Start off
        _on = !_on;
        if (_on) radio.Play();
        else radio.Stop(fadeOut: 0.5f);
    }
}
```

# [Lua](#tab/lua)

```lua
local SoundSourceSample = Script {}

function SoundSourceSample:OnTouch(other)
    local radio = self.Object:Get(SoundSource) -- with Loop and In World on, and Play On Start off
    self.on = not self.on
    if self.on then
        radio:Play()
    else
        radio:Stop(0.5) -- fades out in half a second
    end
end

return SoundSourceSample
```

***

---
uid: 'Rose.Scenes.ScreenText'
example: [*content]
---

How many are left:

# [C#](#tab/csharp)

```csharp
public partial class ScreenTextSample : Behaviour
{
    public override void Update(float seconds)
    {
        var left = Scene.Objects.Count(o => o.Name == "Coin" && !o.Destroyed);
        var text = Object.Get<ScreenText>()!;
        text.Text = left == 0 ? "All found!" : $"{left} to find";
        text.Color = left == 0 ? new Vector4(0.5f, 1, 0.5f, 1) : Vector4.One;
    }
}
```

# [Lua](#tab/lua)

```lua
local ScreenTextSample = Script {}

function ScreenTextSample:Update(seconds)
    local left = 0
    for _, o in ipairs(self.Scene.Objects) do
        if o.Name == "Coin" and not o.Destroyed then left = left + 1 end
    end
    local text = self.Object:Get(ScreenText)
    text.Text = left == 0 and "All found!" or left .. " to find"
    text.Color = left == 0 and Vector4(0.5, 1, 0.5, 1) or Vector4.One
end

return ScreenTextSample
```

***

---
uid: 'Rose.Scenes.Panel'
example: [*content]
---

A flash of white over the whole screen. **Size** 0, 0 fills it:

# [C#](#tab/csharp)

```csharp
public partial class PanelSample : Behaviour
{
    public void Flash() => Object.Get<Panel>()!.Color = Vector4.One;

    public override void Update(float seconds)
    {
        var panel = Object.Get<Panel>()!;
        panel.Color.W = MathF.Max(0, panel.Color.W - 2 * seconds); // gone after half a second
    }
}
```

# [Lua](#tab/lua)

```lua
local PanelSample = Script {}

function PanelSample:Flash()
    self.white = 1
end

function PanelSample:Update(seconds)
    self.white = math.max(0, (self.white or 0) - 2 * seconds) -- gone after half a second
    self.Object:Get(Panel).Color = Vector4(1, 1, 1, self.white)
end

return PanelSample
```

***

---
uid: 'Rose.Scenes.Button'
example: [*content]
---

A button that buys something, and shows whether there is enough gold:

# [C#](#tab/csharp)

```csharp
public partial class ButtonSample : Behaviour
{
    public int Price = 10;

    public override void Update(float seconds)
    {
        var enough = Scene.Progress.Get("gold", 0) >= Price;
        Object.Get<Button>()!.TextColor = enough ? Vector4.One : new Vector4(1, 1, 1, 0.4f);
    }

    public override void OnPress()
    {
        var gold = Scene.Progress.Get("gold", 0);
        if (gold < Price) return;
        Scene.Progress.Set("gold", gold - Price);
        Object.Get<Button>()!.Text = "Yours";
    }
}
```

# [Lua](#tab/lua)

```lua
local ButtonSample = Script {
    Price = Whole(10),
}

function ButtonSample:Update(seconds)
    local enough = self.Scene.Progress:Get("gold", 0) >= self.Price
    self.Object:Get(Button).TextColor = Vector4(1, 1, 1, enough and 1 or 0.4)
end

function ButtonSample:OnPress()
    local gold = self.Scene.Progress:Get("gold", 0)
    if gold < self.Price then return end
    self.Scene.Progress:Set("gold", gold - self.Price)
    self.Object:Get(Button).Text = "Yours"
end

return ButtonSample
```

***

---
uid: 'Rose.Scenes.Slider'
example: [*content]
---

A setting for how fast the camera turns, kept for the next scene:

# [C#](#tab/csharp)

```csharp
public partial class SliderSample : Behaviour
{
    public override void Start() => Object.Get<Slider>()!.Value = Scene.Progress.Get("turn speed", 0.5f);

    public override void OnSlide(float value)
    {
        Scene.Progress.Set("turn speed", value);
        foreach (var camera in Scene.All<GameCamera>()) camera.TurnSpeed = 0.5f + value; // 0.5 to 1.5
    }
}
```

# [Lua](#tab/lua)

```lua
local SliderSample = Script {}

function SliderSample:Start()
    self.Object:Get(Slider).Value = self.Scene.Progress:Get("turn speed", 0.5)
end

function SliderSample:OnSlide(value)
    self.Scene.Progress:Set("turn speed", value)
    for _, camera in ipairs(self.Scene:All(GameCamera)) do camera.TurnSpeed = 0.5 + value end -- 0.5 to 1.5
end

return SliderSample
```

***

---
uid: 'Rose.Scenes.TextBox'
example: [*content]
---

A secret word:

# [C#](#tab/csharp)

```csharp
public partial class TextBoxSample : Behaviour
{
    public override void Start() => Object.Get<TextBox>()!.StartTyping(); // without a click

    public override void OnEnter(string text)
    {
        if (text.Trim().Equals("rose", StringComparison.OrdinalIgnoreCase)) Scene.Load("secret room");
        else Object.Get<TextBox>()!.Text = "";
    }
}
```

# [Lua](#tab/lua)

```lua
local TextBoxSample = Script {}

function TextBoxSample:Start()
    self.Object:Get(TextBox):StartTyping() -- without a click
end

function TextBoxSample:OnEnter(text)
    if text:lower():match("^%s*rose%s*$") then -- spaces around it do not matter
        self.Scene:Load("secret room")
    else
        self.Object:Get(TextBox).Text = ""
    end
end

return TextBoxSample
```

***

---
uid: 'Rose.Scenes.Menu'
example: [*content]
---

Opens the menu called Game over when nobody is left:

# [C#](#tab/csharp)

```csharp
public partial class MenuSample : Behaviour
{
    private bool _over;

    public override void Update(float seconds)
    {
        if (_over || Scene.All<PlayerControl>().Any()) return;
        _over = true;
        Scene.OpenMenu("Game over"); // the name of the object with the Menu
    }
}
```

# [Lua](#tab/lua)

```lua
local MenuSample = Script {}

function MenuSample:Update(seconds)
    if self.over or #self.Scene:All(PlayerControl) > 0 then return end
    self.over = true
    self.Scene:OpenMenu("Game over") -- the name of the object with the Menu
end

return MenuSample
```

***

---
uid: 'Rose.Scenes.PlayerStart'
example: [*content]
---

Everybody who comes in gets a colour of their own:

# [C#](#tab/csharp)

```csharp
public partial class PlayerStartSample : Behaviour
{
    // On the server, on an object with an Online component.
    public override void OnJoin(Player player)
    {
        Vector4[] colors = [new(1, 0.4f, 0.4f, 1), new(0.4f, 0.7f, 1, 1), new(0.5f, 1, 0.5f, 1)];
        if (player.Object?.Get<Sprite>() is { } sprite) sprite.Color = colors[player.Number % colors.Length];
    }
}
```

# [Lua](#tab/lua)

```lua
local PlayerStartSample = Script {}

local colors = { Vector4(1, 0.4, 0.4, 1), Vector4(0.4, 0.7, 1, 1), Vector4(0.5, 1, 0.5, 1) }

-- On the server, on an object with an Online component.
function PlayerStartSample:OnJoin(player)
    local sprite = player.Object and player.Object:Get(Sprite)
    if sprite then sprite.Color = colors[player.Number % #colors + 1] end
end

return PlayerStartSample
```

***

---
uid: 'Rose.Scenes.Online'
example: [*content]
---

A gem that the first who comes gets. The server decides, and all see it go:

# [C#](#tab/csharp)

```csharp
public partial class OnlineSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Player is not { } player) return;
        player.Progress.Set("gems", player.Progress.Get("gems", 0) + 1);
        Object.Destroy(); // gone for everybody
    }
}
```

# [Lua](#tab/lua)

```lua
local OnlineSample = Script {}

function OnlineSample:OnTouch(other)
    local player = other.Player
    if not player then return end
    player.Progress:Set("gems", player.Progress:Get("gems", 0) + 1)
    self.Object:Destroy() -- gone for everybody
end

return OnlineSample
```

***

---
uid: 'Rose.Scenes.SharedAttribute'
example: [*content]
---

A score that everybody sees, also those who come later:

# [C#](#tab/csharp)

```csharp
public partial class SharedSample : Behaviour
{
    [Shared] public int Goals; // the server counts, and everybody is told

    public override void OnTouch(SceneObject other)
    {
        if (other.Name == "Ball") Goals++;
    }
}
```

# [Lua](#tab/lua)

```lua
local SharedSample = Script {
    Goals = Whole(0, { Shared = true }), -- the server counts, and everybody is told
}

function SharedSample:OnTouch(other)
    if other.Name == "Ball" then self.Goals = self.Goals + 1 end
end

return SharedSample
```

***

---
uid: 'Rose.Scenes.Behaviour.TellServer(System.String)'
example: [*content]
---

A shop. The player asks, and the server checks before it gives:

# [C#](#tab/csharp)

```csharp
public partial class TellServerSample : Behaviour
{
    public override void OnPress() => TellServer("buy potion"); // with the player who pressed

    public override void OnAsked(Player player, string message) // on the server
    {
        var gold = player.Progress.Get("gold", 0);
        if (message != "buy potion" || gold < 5) return;
        player.Progress.Set("gold", gold - 5);
        player.Progress.Set("potions", player.Progress.Get("potions", 0) + 1);
    }
}
```

# [Lua](#tab/lua)

```lua
local TellServerSample = Script {}

function TellServerSample:OnPress() -- with the player who pressed
    self:TellServer("buy potion")
end

function TellServerSample:OnAsked(player, message) -- on the server
    local progress = player.Progress
    local gold = progress:Get("gold", 0)
    if message ~= "buy potion" or gold < 5 then return end
    progress:Set("gold", gold - 5)
    progress:Set("potions", progress:Get("potions", 0) + 1)
end

return TellServerSample
```

***

---
uid: 'Rose.Scenes.Behaviour.TellEveryone(System.String)'
example: [*content]
---

A bang that all hear and see:

# [C#](#tab/csharp)

```csharp
public partial class TellEveryoneSample : Behaviour
{
    public AssetId Bang;

    public override void OnTouch(SceneObject other) => TellEveryone("bang"); // on the server

    public override void OnTold(string message) // with every player
    {
        Audio.PlayAt(Bang, Object.WorldPosition, reach: 1200);
        Object.Get<Particles>()?.Emit(30);
    }
}
```

# [Lua](#tab/lua)

```lua
local TellEveryoneSample = Script {
    Bang = Asset("Sound"),
}

function TellEveryoneSample:OnTouch(other) -- on the server
    self:TellEveryone("bang")
end

function TellEveryoneSample:OnTold(message) -- with every player
    self.Audio:PlayAt(self.Bang, self.Object.WorldPosition, 1200) -- heard this far away
    local particles = self.Object:Get(Particles)
    if particles then particles:Emit(30) end
end

return TellEveryoneSample
```

***

---
uid: 'Rose.Scenes.Player'
example: [*content]
---

Lists who plays. There are players only in a scene with a [Player Start](xref:Rose.Scenes.PlayerStart):

# [C#](#tab/csharp)

```csharp
public partial class PlayerSample : Behaviour
{
    public override void Update(float seconds)
    {
        var names = Scene.Players.Select(p => p.IsMe ? $"{p.Name} (you)" : p.Name);
        Object.Get<ScreenText>()!.Text = string.Join("\n", names);
    }
}
```

# [Lua](#tab/lua)

```lua
local PlayerSample = Script {}

function PlayerSample:Update(seconds)
    local names = {}
    for i, player in ipairs(self.Scene.Players) do names[i] = player.Name .. (player.IsMe and " (you)" or "") end
    self.Object:Get(ScreenText).Text = table.concat(names, "\n")
end

return PlayerSample
```

***

---
uid: 'Rose.Scenes.SceneObject'
example: [*content]
---

Put somewhere, turned, made twice as big, and given a new component:

# [C#](#tab/csharp)

```csharp
public partial class SceneObjectSample : Behaviour
{
    public override void Start()
    {
        Object.Position = new Vector3(100, 50, 0);
        Object.Rotation.Z = 45;          // degrees
        Object.Scale = new Vector3(2, 2, 1);
        if (Object.Get<Spin>() is null) Object.Add(new Spin { Speed = new(0, 0, 90) });
        foreach (var child in Object.Children) Log.Info($"{child.Name} hangs on {Object.Name}");
    }
}
```

# [Lua](#tab/lua)

```lua
local SceneObjectSample = Script {}

function SceneObjectSample:Start()
    self.Object.Position = Vector3(100, 50, 0)
    self.Object.Rotation = Vector3(0, 0, 45) -- degrees
    self.Object.Scale = Vector3(2, 2, 1)
    if not self.Object:Get(Spin) then self.Object:Add(Spin).Speed = Vector3(0, 0, 90) end
    for _, child in ipairs(self.Object.Children) do print(child.Name .. " hangs on " .. self.Object.Name) end
end

return SceneObjectSample
```

***

---
uid: 'Rose.Scenes.SceneObject.Move(System.Numerics.Vector3)'
example: [*content]
---

To and fro between two walls:

# [C#](#tab/csharp)

```csharp
public partial class MoveSample : Behaviour
{
    public float Speed = 120;

    public override void FixedUpdate(float seconds)
    {
        var hit = Object.Move(new Vector3(Speed * seconds, 0, 0));
        if (hit.HasFlag(Blocked.X)) Speed = -Speed;
    }
}
```

# [Lua](#tab/lua)

```lua
local MoveSample = Script {
    Speed = 120,
}

function MoveSample:FixedUpdate(seconds)
    local hit = self.Object:Move(Vector3(self.Speed * seconds, 0, 0))
    if hit:Has(Blocked.X) then self.Speed = -self.Speed end
end

return MoveSample
```

***

---
uid: 'Rose.Scenes.SceneObject.Walk(System.Numerics.Vector3,System.Single)'
example: [*content]
---

Falls, lands, and jumps by itself:

# [C#](#tab/csharp)

```csharp
public partial class WalkSample : Behaviour
{
    public float Gravity = 1800;
    private float _up;

    public override void FixedUpdate(float seconds)
    {
        _up -= Gravity * seconds;
        var hit = Object.Walk(new Vector3(0, _up * seconds, 0));
        if (hit.HasFlag(Blocked.Below)) _up = 600; // it stands: jump
    }
}
```

# [Lua](#tab/lua)

```lua
local WalkSample = Script {
    Gravity = 1800,
}

function WalkSample:Start()
    self.up = 0
end

function WalkSample:FixedUpdate(seconds)
    self.up = self.up - self.Gravity * seconds
    local hit = self.Object:Walk(Vector3(0, self.up * seconds, 0))
    if hit:Has(Blocked.Below) then self.up = 600 end -- it stands: jump
end

return WalkSample
```

***

---
uid: 'Rose.Scenes.SceneObject.Get``1'
example: [*content]
---

Does something only to what has health of its own, here a Player Control:

# [C#](#tab/csharp)

```csharp
public partial class GetSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is { } control) control.Speed *= 0.5f; // mud
    }

    public override void OnLeave(SceneObject other)
    {
        if (other.Get<PlayerControl>() is { } control) control.Speed *= 2;
    }
}
```

# [Lua](#tab/lua)

```lua
local GetSample = Script {}

function GetSample:OnTouch(other)
    local control = other:Get(PlayerControl)
    if control then control.Speed = control.Speed * 0.5 end -- mud
end

function GetSample:OnLeave(other)
    local control = other:Get(PlayerControl)
    if control then control.Speed = control.Speed * 2 end
end

return GetSample
```

***

---
uid: 'Rose.Scenes.SceneObject.SetParent(Rose.Scenes.SceneObject,System.Boolean)'
example: [*content]
---

Picks up a hat, and puts it on:

# [C#](#tab/csharp)

```csharp
public partial class SetParentSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Name != "Hat") return;
        other.SetParent(Object);
        other.Position = new Vector3(0, 40, 0); // from now on it counts from the parent
    }
}
```

# [Lua](#tab/lua)

```lua
local SetParentSample = Script {}

function SetParentSample:OnTouch(other)
    if other.Name ~= "Hat" then return end
    other:SetParent(self.Object)
    other.Position = Vector3(0, 40, 0) -- from now on it counts from the parent
end

return SetParentSample
```

***

---
uid: 'Rose.Scenes.SceneObject.Destroy'
example: [*content]
---

Gone after three seconds:

# [C#](#tab/csharp)

```csharp
public partial class DestroySample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Scene.Seconds > 3) Object.Destroy();
    }
}
```

# [Lua](#tab/lua)

```lua
local DestroySample = Script {}

function DestroySample:Update(seconds)
    if self.Scene.Seconds > 3 then self.Object:Destroy() end
end

return DestroySample
```

***

---
uid: 'Rose.Scenes.Scene'
example: [*content]
---

What a script can ask its scene:

# [C#](#tab/csharp)

```csharp
public partial class SceneSample : Behaviour
{
    public override void Start()
    {
        Log.Info($"{Scene.Name} has {Scene.Objects.Count} objects");
        Scene.Background = new Vector3(0.5f, 0.7f, 0.9f); // sky blue
        var coin = Scene.Spawn("Coin", Object.WorldPosition);
        coin.Name = "My coin";
    }

    public override void Update(float seconds)
    {
        if (Scene.Find("My coin") is null) Scene.Load("level 2"); // somebody took it
    }
}
```

# [Lua](#tab/lua)

```lua
local SceneSample = Script {}

function SceneSample:Start()
    print(self.Scene.Name .. " has " .. #self.Scene.Objects .. " objects")
    self.Scene.Background = Vector3(0.5, 0.7, 0.9) -- sky blue
    local coin = self.Scene:Spawn("Coin", self.Object.WorldPosition)
    coin.Name = "My coin"
end

function SceneSample:Update(seconds)
    if not self.Scene:Find("My coin") then self.Scene:Load("level 2") end -- somebody took it
end

return SceneSample
```

***

---
uid: 'Rose.Scenes.Scene.Find(System.String)'
example: [*content]
---

Comes nearer until it is there:

# [C#](#tab/csharp)

```csharp
public partial class FindSample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Scene.Find("Player") is not { } player) return; // not there, or switched off
        Object.Position = Vector3.Lerp(Object.Position, player.WorldPosition, MathF.Min(1, 2 * seconds));
    }
}
```

# [Lua](#tab/lua)

```lua
local FindSample = Script {}

function FindSample:Update(seconds)
    local player = self.Scene:Find("Player")
    if not player then return end -- not there, or switched off
    self.Object.Position = Vector3.Lerp(self.Object.Position, player.WorldPosition, math.min(1, 2 * seconds))
end

return FindSample
```

***

---
uid: 'Rose.Scenes.Scene.All``1'
example: [*content]
---

Switches off all sounds in the scene:

# [C#](#tab/csharp)

```csharp
public partial class AllSample : Behaviour
{
    public override void OnPress()
    {
        foreach (var source in Scene.All<SoundSource>()) source.Stop();
    }
}
```

# [Lua](#tab/lua)

```lua
local AllSample = Script {}

function AllSample:OnPress()
    for _, source in ipairs(self.Scene:All(SoundSource)) do source:Stop() end
end

return AllSample
```

***

---
uid: 'Rose.Scenes.Scene.Spawn(System.String,System.Numerics.Vector3)'
example: [*content]
---

Ten coins in a circle. **Coin** is a prefab in Content:

# [C#](#tab/csharp)

```csharp
public partial class SpawnSample : Behaviour
{
    public override void Start()
    {
        for (var i = 0; i < 10; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 10);
            Scene.Spawn("Coin", Object.WorldPosition + new Vector3(cos, sin, 0) * 150);
        }
    }
}
```

# [Lua](#tab/lua)

```lua
local SpawnSample = Script {}

function SpawnSample:Start()
    for i = 1, 10 do
        local turn = i * 2 * math.pi / 10
        self.Scene:Spawn("Coin", self.Object.WorldPosition + Vector3(math.cos(turn), math.sin(turn), 0) * 150)
    end
end

return SpawnSample
```

***

---
uid: 'Rose.Scenes.Scene.Look(System.Numerics.Vector3,System.Numerics.Vector3,System.Single,Rose.Scenes.SceneObject)'
example: [*content]
---

How far the ground is:

# [C#](#tab/csharp)

```csharp
public partial class LookSample : Behaviour
{
    public override void Update(float seconds)
    {
        var below = Scene.Look(Object.WorldPosition, -Vector3.UnitY, 1000, except: Object);
        if (below is { } ground) Debug.Value("height", ground.Distance);
    }
}
```

# [Lua](#tab/lua)

```lua
local LookSample = Script {}

function LookSample:Update(seconds)
    local ground = self.Scene:Look(self.Object.WorldPosition, -Vector3.UnitY, 1000, self.Object) -- all but itself
    if ground then self.Debug:Value("height", ground.Distance) end
end

return LookSample
```

***

---
uid: 'Rose.Scenes.Scene.Load(System.String)'
example: [*content]
---

Begins the scene again:

# [C#](#tab/csharp)

```csharp
public partial class LoadSample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Input.Button("Restart").TakePress()) Scene.Load(Scene.Name);
    }
}
```

# [Lua](#tab/lua)

```lua
local LoadSample = Script {}

function LoadSample:Update(seconds)
    if self.Input:Button("Restart"):TakePress() then self.Scene:Load(self.Scene.Name) end
end

return LoadSample
```

***

---
uid: 'Rose.Scenes.Scene.SaveGame(System.String)'
example: [*content]
---

Saves when the player comes by:

# [C#](#tab/csharp)

```csharp
public partial class SaveGameSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null && Scene.SaveGame("checkpoint")) Log.Info("saved");
    }
}
```

# [Lua](#tab/lua)

```lua
local SaveGameSample = Script {}

function SaveGameSample:OnTouch(other)
    if other:Get(PlayerControl) and self.Scene:SaveGame("checkpoint") then print("saved") end
end

return SaveGameSample
```

***

---
uid: 'Rose.Scenes.Progress'
example: [*content]
---

Numbers, words, and yes or no, each with what to take when there is none yet:

# [C#](#tab/csharp)

```csharp
public partial class ProgressSample : Behaviour
{
    public override void Start()
    {
        var progress = Scene.Progress;
        progress.Set("score", progress.Get("score", 0) + 1);
        progress.Set("hero", "Rose");
        progress.Set("has key", true);
        Log.Info($"{progress.Get("hero", "nobody")}: {progress.Get("score", 0)}, {progress.Get("has key", false)}");
    }
}
```

# [Lua](#tab/lua)

```lua
local ProgressSample = Script {}

function ProgressSample:Start()
    local progress = self.Scene.Progress
    progress:Set("score", progress:Get("score", 0) + 1)
    progress:Set("hero", "Rose")
    progress:Set("has key", true)
    print(progress:Get("hero", "nobody"), progress:Get("score", 0), progress:Get("has key", false))
end

return ProgressSample
```

***

---
uid: 'Rose.Scenes.DebugView'
example: [*content]
---

Shows how far somebody sees, and what they think:

# [C#](#tab/csharp)

```csharp
public partial class DebugViewSample : Behaviour
{
    public float Sight = 200;

    public override void Update(float seconds)
    {
        Debug.Circle(Object.WorldPosition, Sight);
        Debug.Text(Object.WorldPosition, "bored");
        Debug.Value("seconds", Scene.Seconds);
    }
}
```

# [Lua](#tab/lua)

```lua
local DebugViewSample = Script {
    Sight = 200,
}

function DebugViewSample:Update(seconds)
    self.Debug:Circle(self.Object.WorldPosition, self.Sight)
    self.Debug:Text(self.Object.WorldPosition, "bored")
    self.Debug:Value("seconds", self.Scene.Seconds)
end

return DebugViewSample
```

***

---
uid: 'Rose.Input'
example: [*content]
---

Three ways to ask:

# [C#](#tab/csharp)

```csharp
public partial class InputSample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Input.Button("Jump").TakePress()) Log.Info("a control, by its name");
        if (Input.IsDown(Key.Tab)) Log.Info("a key itself");
        if (Input.Stick(PadStick.Right) is { X: > 0.5f }) Log.Info("a stick to the right");
    }
}
```

# [Lua](#tab/lua)

```lua
local InputSample = Script {}

function InputSample:Update(seconds)
    if self.Input:Button("Jump"):TakePress() then print("a control, by its name") end
    if self.Input:IsDown(Key.Tab) then print("a key itself") end
    if self.Input:Stick(PadStick.Right).X > 0.5 then print("a stick to the right") end
end

return InputSample
```

***

---
uid: 'Rose.InputButton'
example: [*content]
---

Runs while it is held, by how far it is pushed:

# [C#](#tab/csharp)

```csharp
public partial class InputButtonSample : Behaviour
{
    public override void Update(float seconds)
    {
        var gas = Input.Button("Gas");
        if (gas.IsDown) Object.Position.X += gas.Value * 300 * seconds; // a trigger can be pushed halfway
    }
}
```

# [Lua](#tab/lua)

```lua
local InputButtonSample = Script {}

function InputButtonSample:Update(seconds)
    local gas = self.Input:Button("Gas")
    if gas.IsDown then -- a trigger can be pushed halfway
        self.Object.Position = self.Object.Position + Vector3(gas.Value * 300 * seconds, 0, 0)
    end
end

return InputButtonSample
```

***

---
uid: 'Rose.Audio'
example: [*content]
---

Music, a sound here and there, and one that goes on until it is stopped:

# [C#](#tab/csharp)

```csharp
public partial class AudioSample : Behaviour
{
    public AssetId Song, Bell, Engine; // choose them in the Inspector
    private Playing _engine;

    public override void Start()
    {
        Audio.PlayMusic(Song, volume: 0.5f);
        _engine = Audio.Play(Engine, loop: true);
    }

    public override void OnTouch(SceneObject other)
    {
        Audio.PlayAt(Bell, Object.WorldPosition, reach: 800);
        Audio.Stop(_engine, fadeOut: 0.5f);
    }
}
```

# [Lua](#tab/lua)

```lua
local AudioSample = Script {
    Song = Asset("Sound"), -- choose them in the Inspector
    Bell = Asset("Sound"),
    Engine = Asset("Sound"),
}

function AudioSample:Start()
    self.Audio:PlayMusic(self.Song, 0.5)
    self.engine = self.Audio:Play(self.Engine, nil, nil, nil, nil, true) -- sound, bus, volume, pitch, pan, loop
end

function AudioSample:OnTouch(other)
    self.Audio:PlayAt(self.Bell, self.Object.WorldPosition, 800)
    self.Audio:Stop(self.engine, 0.5)
end

return AudioSample
```

***

---
uid: 'Rose.Log'
example: [*content]
---

Messages in the Console:

# [C#](#tab/csharp)

```csharp
public partial class LogSample : Behaviour
{
    public override void Start()
    {
        Log.Info($"{Object.Name} is at {Object.Position}");
        if (Object.Get<Collider>() is null) Log.Warn($"{Object.Name} has no collider, so nothing can touch it");
    }
}
```

# [Lua](#tab/lua)

```lua
local LogSample = Script {}

function LogSample:Start()
    print(self.Object.Name, "is at", self.Object.Position) -- the same as Log.Info
    if not self.Object:Get(Collider) then Log.Warn(self.Object.Name .. " has no collider, so nothing can touch it") end
end

return LogSample
```

***

---
uid: 'Rose.Data.DataTipAttribute'
example: [*content]
---

What the Inspector shows when it is pointed at:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleTip : Behaviour
{
    [DataTip("Units per second.")]
    public float Speed = 100;
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleTip = Script {
    Speed = Field(100, { Tip = "Units per second." }),
}

return InspectorSampleTip
```

***

---
uid: 'Rose.Data.DataRangeAttribute'
example: [*content]
---

A slider in the Inspector:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleRange : Behaviour
{
    [DataRange(0, 1)] public float Chance = 0.5f;
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleRange = Script {
    Chance = Field(0.5, { Min = 0, Max = 1 }),
}

return InspectorSampleRange
```

***

---
uid: 'Rose.Data.DataColorAttribute'
example: [*content]
---

A colour to choose:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleColor : Behaviour
{
    [DataColor] public Vector3 Night = new(0.1f, 0.1f, 0.3f);
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleColor = Script {
    Night = Field(Vector3(0.1, 0.1, 0.3), { Color = true }),
}

return InspectorSampleColor
```

***

---
uid: 'Rose.Data.DataLinesAttribute'
example: [*content]
---

Room for more than one line:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleLines : Behaviour
{
    [DataLines] public string Story = "Once upon a time";
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleLines = Script {
    Story = Field("Once upon a time", { Lines = true }),
}

return InspectorSampleLines
```

***

---
uid: 'Rose.Data.DataIgnoreAttribute'
example: [*content]
---

For other scripts to use, but not in the Inspector:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleIgnore : Behaviour
{
    [DataIgnore] public int Hits;
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleIgnore = Script {}

-- What is not in the table above is not in the Inspector. Saved games do keep it.
function InspectorSampleIgnore:Start()
    self.Hits = 0
end

return InspectorSampleIgnore
```

***

---
uid: 'Rose.Data.DataWasAttribute'
example: [*content]
---

A field that had another name, so that scenes made before still know it:

# [C#](#tab/csharp)

```csharp
public partial class InspectorSampleWas : Behaviour
{
    [DataWas("Speed")] public float WalkSpeed = 100;
}
```

# [Lua](#tab/lua)

```lua
local InspectorSampleWas = Script {
    WalkSpeed = Field(100, { Was = "Speed" }),
}

return InspectorSampleWas
```

***
