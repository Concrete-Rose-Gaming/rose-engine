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

A new clip starts at its own first key. With `clips.Play("shut", 0.3f)` things go there from where they are now, in 0.3 seconds, so a door that is only
half open does not jump.

## Characters

A glTF model or an Aseprite file can have clips of its own. In Aseprite, a clip is a tag. The fields of a **Model3D** or **Sprite** name the one to
play:

- **Animation** when nothing else is going on, such as `idle`.
- **MovingAnimation** while the object moves, such as `walk`, and **FastAnimation** when it goes at least as fast as **FastSpeed**, such as `run`.
- **AirAnimation** while it jumps or falls.

A model goes smoothly from each into the next, in **FadeTime** seconds. From walking into running its feet go on from where they are in their step.

### Playing a clip once

`Play` plays a clip once over the others and then goes back to them: an attack, a wave, opening a chest. For a model, you can say which part of it
the clip is for. Then the legs go on walking while the arm waves:

```csharp
public partial class Waves : Behaviour
{
    public string Arm = "arm-right"; // the name it has in the model's file

    public override void Update(float seconds)
    {
        var model = Object.Get<Model3D>()!;
        if (model.Playing is null && Input.Button("Wave").TakePress()) model.Play("wave", from: Arm);
    }
}
```

`Playing` is the clip while it goes on, and null when it is over. With `stay: true` it stays at its end, for lying down, until `Stop()`.
