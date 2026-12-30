# Animation

There are two kinds: movement that you make in the editor, and clips that come with a character's file.

## Movement you make

1. Select an object, open the **Animation** panel and press the **Animate** button, which has the object's name on it.
2. Click a moment on the ruler.
3. Press **Record**, and move, turn or scale the object, or anything that hangs on it, in the scene or in the Inspector. Each change becomes a key at that moment, and the engine
   fills in the way between the keys.

- **+ Animate** adds colours, sizes, pictures and other fields of components, your own scripts' too.
- Double-click a line for another key, and drag a key to another moment.
- Right-click a key to choose how it goes on to the next: smoothly, evenly, faster, slower, or at once.

Movement comes on top of the object's own place, so copies of a coin all bob where they stand.

**At start** is for the clip that plays when the scene starts, and **Loop** for one that goes on and on. A script plays the others:

```csharp
public partial class Chest : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        var clips = Object.Get<Animations>()!;
        if (other.Get<PlayerControl>() is not null && clips.Playing is null) clips.Play("open");
    }
}
```

## Characters

A glTF model or an Aseprite file can have clips of its own. The **Animation** field of a **Model3D** or **Sprite** names the one to play, and
**MovingAnimation** the one while the object moves: `idle` and `walk`, for instance. In Aseprite, a clip is a tag.
