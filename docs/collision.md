# Colliders and physics

A collider gives an object a space of its own, in 2D and 3D alike. There are four: **Box**, **Ball**, **Capsule** and **Ramp Collider**. They turn and grow
with the object, and a green outline shows them. An object can have several.

- **Solid** colliders stop what moves: walls, floors, crates.
- Without **Solid**, a collider only notices being touched: coins, doorways, traps.

A 3D model does not collide by its own shape. Put boxes, balls and ramps on it, or on objects that hang on it.

**View > Colliders while playing** draws them over the running game.

## Being touched

`OnTouch` is called on both objects when they meet, and `OnLeave` when they part.

```csharp
public partial class Lamp : Behaviour
{
    public override void OnTouch(SceneObject other) => Light(other, on: true);
    public override void OnLeave(SceneObject other) => Light(other, on: false);

    private void Light(SceneObject other, bool on)
    {
        if (other.Name == "Player") Object.Get<Sprite>()!.Color = on ? new Vector4(1, 1, 0.4f, 1) : Vector4.One;
    }
}
```

## Moving and stopping at walls

`Object.Move(step)` goes as far as it can, slides along what is in the way, and tells what stopped it. `Object.Walk(step)` also follows slopes.
Use them in `FixedUpdate`.

```csharp
public partial class Walker : Behaviour
{
    public float Speed = 80;

    public override void FixedUpdate(float seconds)
    {
        var hit = Object.Walk(new Vector3(Speed * seconds, -300 * seconds, 0));
        if ((hit & Blocked.X) != 0) Speed = -Speed; // a wall: turn around
    }
}
```

**Player Control** does this for you. It walks up slopes of at most 50 degrees.

## Physics

Add a **Body**, and physics moves the object: it falls, tumbles and bounces, and a player can push it. Leave it off walls and floors, and off
things that a script or Player Control moves. In a game seen from above, set **Weight** to 0 and give it some **Drag**.

```csharp
public partial class Trampoline : Behaviour
{
    public float Speed = 900;

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Body>() is { } body) body.Velocity = new Vector3(0, Speed, 0);
    }
}
```

## Looking along a line

`Scene.Look` tells what is the first solid thing in some direction: whether an enemy can see the player, or what a shot hits.

```csharp
public partial class Guard : Behaviour
{
    public float Sight = 500;

    public override void Update(float seconds)
    {
        if (Scene.Find("Player") is not { } player) return;
        var way = player.WorldPosition - Object.WorldPosition;
        var seen = Scene.Look(Object.WorldPosition, way, Sight, except: Object);
        Object.Get<Sprite>()!.Color = seen?.Object == player ? new Vector4(1, 0.3f, 0.3f, 1) : Vector4.One;
    }
}
```
