# Objects, parents and prefabs

A scene is a list of objects. An object has a name, a place, a turn and a size, and components that say what it is and does.

## Place, turn and size

- **Position** is right, up, and depth. In a 2D scene a unit is a pixel at the camera's usual height, and things with a bigger depth are drawn
  further back. In 3D a unit is about a big step.
- **Rotation** is in degrees around each axis.
- **Scale** makes it bigger or smaller, its collider too.

In the scene, W, E and R switch between moving, turning and scaling. **Snap** moves in steps on the grid, and holding Ctrl does the opposite.
The tick beside the name takes the object out of the game until a script switches it on.

## Parents

Drag an object onto another in the Objects list to hang it there. It then moves, turns, grows, switches off and goes away with it, and a copy
brings it along. Drag it below the list to take it off.

An object's **Position** counts from its parent. In a script, `WorldPosition` is where it is in the scene.

```csharp
public partial class PutOnHat : Behaviour
{
    public string Hat = "Hat";

    public override void Start()
    {
        if (Scene.Find(Hat) is not { } hat) return;
        hat.WorldPosition = Object.WorldPosition + new Vector3(0, 40, 0);
        hat.SetParent(Object); // it stays where it is, and follows from now on
    }
}
```

`Parent`, `Children`, `Descendants`, `WorldTurn` and `WorldScale` are there too.

## Prefabs

A prefab is an object kept in Content, with all that hangs on it, to use many times. Right-click an object in the list and choose **Make a prefab**.
Drag it from Content into any scene, as often as you like. Double-click it to change it, and every use of it changes.

A use has its own name, place, turn and size. Right-click it and choose **Unlink from prefab** to make it an ordinary object with settings of
its own. A prefab can have other prefabs in it.

A script makes new ones while the game runs:

```csharp
public partial class DropsCrates : Behaviour
{
    public float Every = 2;
    private float _wait;

    public override void Update(float seconds)
    {
        _wait -= seconds;
        if (_wait > 0) return;
        _wait = Every;
        Scene.Spawn("Crate", Object.WorldPosition);
    }
}
```
