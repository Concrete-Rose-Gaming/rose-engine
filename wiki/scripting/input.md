# Keys, mouse and gamepad

Scripts ask for a control by its name, such as Jump. **Project > Settings** says which keys and gamepad buttons do it, and the player can change them.

## Pressed, held, let go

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

`TakePress` takes it: the next one who asks for that press hears no. So let one script ask for each control.

## A key itself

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

The player can't change these, and a gamepad has none. Use them for yourself while you make the game.

## Hold to make it stronger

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

## Where the mouse points

`Input.Pointer` counts in pixels of the window. The camera knows which place in the scene that is.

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

## Shoot at the mouse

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

Give the control **Shoot** the left mouse button in **Project > Settings**. The bullet can have `FliesAhead` from [Moving and turning](moving.md).
`PointerOnMenu` keeps a click on a button from being a shot. In a game [online](../../docs/online.md), the server has no mouse: there, ask `Player.PointsAt`.

## The wheel, and a stick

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
