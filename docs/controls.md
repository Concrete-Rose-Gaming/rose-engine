# Keys, mouse and gamepads

**Project > Settings** lists what the player can do, such as Jump, and the keys, mouse buttons and gamepad buttons that do it. Press **+** there to
add another key, or type a name below the list for something new, such as Shoot. Scripts ask by name, and never have to know which it was:

```csharp
public partial class Shooter : Behaviour
{
    public float Speed = 200;

    public override void Update(float seconds)
    {
        // How far each is pushed: 0 or 1 for a key, anything between for a stick.
        var turn = Input.Button("Right").Value - Input.Button("Left").Value;
        Object.Rotation.Z -= turn * Speed * seconds;

        if (Input.Button("Jump").TakePress()) Scene.Spawn("Bullet", Object.WorldPosition); // once for each press
        if (Input.IsDown(Key.LeftShift)) Object.Rotation.Z = 0;                            // or ask for a key itself
    }
}
```

- `IsDown`: held right now.
- `TakePress()`: true once for each press. Use it for jumps and shots.
- `Value`: how far, from 0 to 1.

## Gamepads

They work by themselves in both starters and in every menu. `Input.Stick(PadStick.Right)` is where a stick is pushed.

## Showing the key

In any text, `{Jump}` becomes the key for that control on whatever the player is using: "Press {Jump} to fly" reads "Press Space to fly", or names the
gamepad's button.

## Letting the player choose

A **Button** whose **Does** is **Change Key** lets the player choose another key for the control named in its **Target**, and **Reset Keys** brings back
yours. The starters have such a menu. What the player chose is kept for the next time.
