---
uid: 'Rose.Scenes.Sprite'
example: [*content]
---

A character that looks the way it goes, and swings once when asked:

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

---
uid: 'Rose.Scenes.Shape3D'
example: [*content]
---

A box that becomes a ball, and turns gold, when it is touched:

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

---
uid: 'Rose.Scenes.Model3D'
example: [*content]
---

Waves once with one arm, while the legs go on walking:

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

---
uid: 'Rose.Scenes.Material'
example: [*content]
---

Water that grows clearer and glows. Every object made of this material changes with it:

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

---
uid: 'Rose.Scenes.Label'
example: [*content]
---

A name above somebody's head. The label is on this object, which hangs on them:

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

---
uid: 'Rose.Scenes.Particles'
example: [*content]
---

A puff of dust at each landing. Set **Rate** to 0, so that nothing comes out by itself:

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

---
uid: 'Rose.Scenes.Animations'
example: [*content]
---

A chest with a clip that opens it, and one that shuts it:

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

---
uid: 'Rose.Scenes.GameCamera'
example: [*content]
---

Holding a button looks closer, and the camera follows somebody else after a touch:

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

---
uid: 'Rose.Scenes.CameraEffects'
example: [*content]
---

The picture loses its colours, and its corners grow red, as health goes down:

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

---
uid: 'Rose.Scenes.PictureShader'
example: [*content]
---

Fades a shader of your own in and out:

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

---
uid: 'Rose.Scenes.CameraPicture'
example: [*content]
---

A television that changes the channel:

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

---
uid: 'Rose.Scenes.Daylight'
example: [*content]
---

A whole day in two minutes:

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

---
uid: 'Rose.Scenes.PlayerControl'
example: [*content]
---

Boots that give a second jump:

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

---
uid: 'Rose.Scenes.Spin'
example: [*content]
---

A fan that slows down when it is switched off:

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

---
uid: 'Rose.Scenes.Body'
example: [*content]
---

Kicked away from who touches it:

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

---
uid: 'Rose.Scenes.Collider'
example: [*content]
---

A door that lets people through once it is open. This works with every kind of collider:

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

---
uid: 'Rose.Scenes.BoxCollider'
example: [*content]
---

A box made by a script, with a collider of the same size:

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

---
uid: 'Rose.Scenes.BallCollider'
example: [*content]
---

A bubble that grows until it touches something:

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

---
uid: 'Rose.Scenes.CapsuleCollider'
example: [*content]
---

Ducking makes somebody half as high, with the feet where they were:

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

---
uid: 'Rose.Scenes.RampCollider'
example: [*content]
---

A ramp made by a script, to walk up:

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

---
uid: 'Rose.Scenes.SoundSource'
example: [*content]
---

A radio that is switched on and off:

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

---
uid: 'Rose.Scenes.ScreenText'
example: [*content]
---

How many are left:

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

---
uid: 'Rose.Scenes.Panel'
example: [*content]
---

A flash of white over the whole screen. **Size** 0, 0 fills it:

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

---
uid: 'Rose.Scenes.Button'
example: [*content]
---

A button that buys something, and shows whether there is enough gold:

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

---
uid: 'Rose.Scenes.Slider'
example: [*content]
---

A setting for how fast the camera turns, kept for the next scene:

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

---
uid: 'Rose.Scenes.TextBox'
example: [*content]
---

A secret word:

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

---
uid: 'Rose.Scenes.Menu'
example: [*content]
---

Opens the menu called Game over when nobody is left:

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

---
uid: 'Rose.Scenes.PlayerStart'
example: [*content]
---

Everybody who comes in gets a colour of their own:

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

---
uid: 'Rose.Scenes.Online'
example: [*content]
---

A gem that the first who comes gets. The server decides, and all see it go:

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

---
uid: 'Rose.Scenes.SharedAttribute'
example: [*content]
---

A score that everybody sees, also those who come later:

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

---
uid: 'Rose.Scenes.Behaviour.TellServer(System.String)'
example: [*content]
---

A shop. The player asks, and the server checks before it gives:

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

---
uid: 'Rose.Scenes.Behaviour.TellEveryone(System.String)'
example: [*content]
---

A bang that all hear and see:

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

---
uid: 'Rose.Scenes.Player'
example: [*content]
---

Lists who plays. There are players only in a scene with a [Player Start](xref:Rose.Scenes.PlayerStart):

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

---
uid: 'Rose.Scenes.SceneObject'
example: [*content]
---

Put somewhere, turned, made twice as big, and given a new component:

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

---
uid: 'Rose.Scenes.SceneObject.Move(System.Numerics.Vector3)'
example: [*content]
---

To and fro between two walls:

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

---
uid: 'Rose.Scenes.SceneObject.Walk(System.Numerics.Vector3,System.Single)'
example: [*content]
---

Falls, lands, and jumps by itself:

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

---
uid: 'Rose.Scenes.SceneObject.Get``1'
example: [*content]
---

Does something only to what has health of its own, here a Player Control:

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

---
uid: 'Rose.Scenes.SceneObject.SetParent(Rose.Scenes.SceneObject,System.Boolean)'
example: [*content]
---

Picks up a hat, and puts it on:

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

---
uid: 'Rose.Scenes.SceneObject.Destroy'
example: [*content]
---

Gone after three seconds:

```csharp
public partial class DestroySample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Scene.Seconds > 3) Object.Destroy();
    }
}
```

---
uid: 'Rose.Scenes.Scene'
example: [*content]
---

What a script can ask its scene:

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

---
uid: 'Rose.Scenes.Scene.Find(System.String)'
example: [*content]
---

Comes nearer until it is there:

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

---
uid: 'Rose.Scenes.Scene.All``1'
example: [*content]
---

Switches off all sounds in the scene:

```csharp
public partial class AllSample : Behaviour
{
    public override void OnPress()
    {
        foreach (var source in Scene.All<SoundSource>()) source.Stop();
    }
}
```

---
uid: 'Rose.Scenes.Scene.Spawn(System.String,System.Numerics.Vector3)'
example: [*content]
---

Ten coins in a circle. **Coin** is a prefab in Content:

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

---
uid: 'Rose.Scenes.Scene.Look(System.Numerics.Vector3,System.Numerics.Vector3,System.Single,Rose.Scenes.SceneObject)'
example: [*content]
---

How far the ground is:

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

---
uid: 'Rose.Scenes.Scene.Load(System.String)'
example: [*content]
---

Begins the scene again:

```csharp
public partial class LoadSample : Behaviour
{
    public override void Update(float seconds)
    {
        if (Input.Button("Restart").TakePress()) Scene.Load(Scene.Name);
    }
}
```

---
uid: 'Rose.Scenes.Scene.SaveGame(System.String)'
example: [*content]
---

Saves when the player comes by:

```csharp
public partial class SaveGameSample : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        if (other.Get<PlayerControl>() is not null && Scene.SaveGame("checkpoint")) Log.Info("saved");
    }
}
```

---
uid: 'Rose.Scenes.Progress'
example: [*content]
---

Numbers, words, and yes or no, each with what to take when there is none yet:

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

---
uid: 'Rose.Scenes.DebugView'
example: [*content]
---

Shows how far somebody sees, and what they think:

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

---
uid: 'Rose.Input'
example: [*content]
---

Three ways to ask:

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

---
uid: 'Rose.InputButton'
example: [*content]
---

Runs while it is held, by how far it is pushed:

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

---
uid: 'Rose.Audio'
example: [*content]
---

Music, a sound here and there, and one that goes on until it is stopped:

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

---
uid: 'Rose.Log'
example: [*content]
---

Messages in the Console:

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

---
uid: 'Rose.Data.DataTipAttribute'
example: [*content]
---

What the Inspector shows when it is pointed at:

```csharp
public partial class InspectorSampleTip : Behaviour
{
    [DataTip("Units per second.")]
    public float Speed = 100;
}
```

---
uid: 'Rose.Data.DataRangeAttribute'
example: [*content]
---

A slider in the Inspector:

```csharp
public partial class InspectorSampleRange : Behaviour
{
    [DataRange(0, 1)] public float Chance = 0.5f;
}
```

---
uid: 'Rose.Data.DataColorAttribute'
example: [*content]
---

A colour to choose:

```csharp
public partial class InspectorSampleColor : Behaviour
{
    [DataColor] public Vector3 Night = new(0.1f, 0.1f, 0.3f);
}
```

---
uid: 'Rose.Data.DataLinesAttribute'
example: [*content]
---

Room for more than one line:

```csharp
public partial class InspectorSampleLines : Behaviour
{
    [DataLines] public string Story = "Once upon a time";
}
```

---
uid: 'Rose.Data.DataIgnoreAttribute'
example: [*content]
---

For other scripts to use, but neither saved nor in the Inspector:

```csharp
public partial class InspectorSampleIgnore : Behaviour
{
    [DataIgnore] public int Hits;
}
```

---
uid: 'Rose.Data.DataWasAttribute'
example: [*content]
---

A field that had another name, so that scenes made before still know it:

```csharp
public partial class InspectorSampleWas : Behaviour
{
    [DataWas("Speed")] public float WalkSpeed = 100;
}
```
