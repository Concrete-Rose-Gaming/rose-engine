# Particles

Fire, smoke, sparks, a bang and snow are ready to use: **Add > Particles**. Select what you added to see it in the scene view, and change it in the
Inspector while it goes on. When you play, all of them are seen.

- They leave along the object's up direction. Turn the object to aim them, and make it bigger for a bigger fire.
- **Rate**, **Life** and **Size** say how much there is of it. A Rate times Life of a few hundred is plenty, and more than 5000 are never out at once.
- **Shine** is for what gives off light. Together with the **Glow** of [Camera Effects](cameras.md) it lights up its surroundings on the screen.
- For a picture of your own, a white one on a see-through ground works best, because **Color** and **EndColor** then give it any colour.

## Letting some out from a script

`Emit` lets out as many as you say, once. With a **Rate** of 0 there are no others:

```csharp
public partial class DustOnLanding : Behaviour
{
    public int Amount = 12;

    public override void OnTouch(SceneObject other)
    {
        Object.Get<Particles>()?.Emit(Amount);
    }
}
```

## A bang where something was

Make a **Bang**, drag it from the Objects list into Content to make it a prefab, and take it out of the scene. Then a script can put it anywhere. It
takes itself away when it is over, because **RemoveWhenDone** is on.

```csharp
public partial class BreaksWithABang : Behaviour
{
    public string Bang = "Bang";

    public override void OnTouch(SceneObject other)
    {
        Scene.Spawn(Bang, Object.WorldPosition);
        Object.Destroy();
    }
}
```
