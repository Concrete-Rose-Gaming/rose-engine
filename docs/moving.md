# Walking and jumping

**Add > Player** makes something that the player moves. It needs a collider to stop at walls, and a **Capsule Collider** goes best over uneven ground.
What it can do is in the fields of its **Player Control**:

- **RunSpeed**: hold Run (Left Shift, or X on an Xbox gamepad) to go faster. Give the model a **FastAnimation** for it.
- **StepHeight**: it goes up and down stairs. Anything higher is a wall, and what has a **Body** is pushed instead.
- **Jumps**: 2 for a double jump. With **ShortJumps**, how long Jump is held decides how high it goes.
- **SpeedUpTime** and **AirControl** make it heavy or light.

A jump that comes a tenth of a second too late, just over an edge, or too early, just before landing, still counts.

## Platforms that move

Whatever moves or turns takes along who stands on it: an **Animations** clip, a script or a vehicle. No setting is needed. Who jumps off keeps the
speed of the platform.

## A camera that the player turns

Select the camera, name the player's object in **Follow** and switch **PlayerTurns** on. The mouse, or the right stick of a gamepad, then turns the
camera around the player, and Up walks away from it. A wall behind the player brings the camera closer, if it has a collider.

- **Distance** 0 looks out of the player's eyes. The player is not in the picture then, and turns with the camera.
- **LookHeight** is how high the eyes are.

While you play, the pointer is hidden. It comes back in the game's menus, when you pause with F6, and when you stop.

## Your own

`Walk` moves anything that has feet: a script for an enemy can use it as well.

```csharp
public partial class Follows : Behaviour
{
    public string Who = "Player";
    public float Speed = 2;

    private float _fall;

    public override void FixedUpdate(float seconds)
    {
        if (Scene.Find(Who) is not { } target) return;
        var way = (target.WorldPosition - Object.WorldPosition) with { Y = 0 };
        if (way.Length() > 1) way = Vector3.Normalize(way);
        _fall -= 20 * seconds;
        var hit = Object.Walk((way * Speed + new Vector3(0, _fall, 0)) * seconds, stepHeight: 0.3f);
        if ((hit & Blocked.Below) != 0) _fall = 0;
    }
}
```

`Object.InTheAir` says whether the last step ended without ground.
