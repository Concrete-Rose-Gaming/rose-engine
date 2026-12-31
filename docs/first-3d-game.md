# Your first 3D game

You make a small island: a player who walks and jumps, a ramp, crates to push, and a door that opens when someone steps on a plate.
If you have not made [the 2D game](first-2d-game.md) yet, it explains the first steps more slowly.

## 1. A 3D scene

1. Choose **File > New project**, choose **Empty** and press **Create**.
2. Choose **File > New scene**, call it `island`, tick **3D** and press **Create**.
3. Choose **Project > Settings** and set **First scene** to `island`, so that the finished game begins there.

To look around, hold the right mouse button in the scene and move the mouse. While you hold it, W, A, S and D fly. F goes to what is selected.

## 2. Ground, player and camera

1. Choose **Add > Ground** and set its **Position** to 0, 0, 0. Choose a green **Color** for it.
2. Choose **Add > Player** and set its **Position** to 0, 0.5, 0.
3. Select the **Camera** and type `Player` in its **Follow** field. It keeps the distance that it has now.
4. Press **Play**. W, A, S and D walk, Space jumps.

In 3D, X is to the right, Y is up and Z is forwards. Things from the **Add** menu are one unit big, about as much as a big step.

## 3. A wall with a way through

1. Choose **Add > Box**, call it `Wall left`, and set its **Position** to -3, 1, 5 and its **Scale** to 4, 2, 0.5.
2. Press Ctrl+D, call the copy `Wall right`, and set its **Position** to 3, 1, 5.
3. Choose **Add > Box**, call it `Door`, and set its **Position** to 0, 1, 5 and its **Scale** to 2, 2, 0.3. Give it another colour.

## 4. The door opens

1. Select the door, open the **Animation** panel beside Content and press **Animate Door**. That makes a clip, one second long.
2. Press the button with the three dots and call the clip `open`.
3. Take the ticks off **Loop** and **At start**: it plays once, and only when it is asked for.
4. Click the ruler at 1, the end of the second, and press **Record**. In the Inspector, set the door's **Position** to 0, -1.1, 5: under the ground.
5. Press **Record** again to stop recording. Drag along the ruler to watch the door sink.

## 5. The plate that opens it

1. Choose **Add > Box**, call it `Plate`, and set its **Position** to 3, 0.05, 2 and its **Scale** to 1, 0.1, 1.
2. Under **Box Collider**, take the tick off **Solid**.
3. Make a script called `Plate` with **Project > New script**:

```csharp
public partial class Plate : Behaviour
{
    [DataTip("The name of the object with the clip.")]
    public string Opens = "Door";
    public string Clip = "open";

    private bool _used;

    public override void OnTouch(SceneObject other)
    {
        // The ground touches it all the time; only the player and crates count.
        if (_used || (other.Get<PlayerControl>() is null && other.Get<Body>() is null)) return;
        _used = true;
        Scene.Find(Opens)?.Get<Animations>()?.Play(Clip);
    }
}
```

4. Save it, press **Scene** at the top left to get back from the code, and add it to the plate. Its **Opens** field has the name of the door.

## 6. Something to climb and something to push

1. Choose **Add > Ramp**, and set its **Position** to -4, 0.5, 7 and its **Scale** to 2, 1, 2. It climbs forwards.
2. Choose **Add > Box**, and set its **Position** to -4, 0.5, 9 and its **Scale** to 2, 1, 2: a ledge at the top of the ramp.
3. Choose **Add > Crate to push**, and stack a few with Ctrl+D behind the wall.

## 7. Light and materials

1. Click an empty place in the scene. The Inspector shows the scene itself: tick **Realistic light**, and drag **Sun** to move the shadows.
2. In **Content**, press **New**, choose **New material** and call it `Gold`. Choose a yellow **Color**, set **Metallic** to 1 and **Roughness** to 0.3.
3. Drag it from Content onto the plate.

There is more about them in [Materials](materials.md).

## What next

- Drop a `.glb` model on the window, and add it with **Add > 3D model** or drag it from Content. [Animation](animation.md) says how it walks.
- Coins, a score and a pause menu work here as they do in [the 2D game](first-2d-game.md).
- Open the **3D starter** as another project, and look at how it is made. [The Last Lantern](adventure.md) is a bigger one.
