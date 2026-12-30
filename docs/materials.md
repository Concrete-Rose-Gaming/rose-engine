# Materials

A material says what things in a 3D scene are made of. **New material** in **Content** makes one. Click it, and the Inspector shows it on a ball, to
change it there:

- a colour, or a picture and how big the picture is in the scene
- how rough and how metallic it is
- a normal map, for bumps
- glow

Drag it onto a shape or model in the scene, or choose it in the component's **Material** field. Everything made of it changes with it. Bricks stay as
big as they are however long the wall is, unless the material stretches one picture over each side.

A model with several materials of its own lists them under **Parts**, where each can have another.

Shine, bumps and glow show in scenes with **Realistic light**. Click an empty place in the scene to find it in the Inspector.

```csharp
public partial class TurnsToStone : Behaviour
{
    public Material? Stone; // choose it in the Inspector

    public override void OnTouch(SceneObject other)
    {
        if (other.Get<Shape3D>() is { } shape) shape.Material = Stone;
    }
}
```
