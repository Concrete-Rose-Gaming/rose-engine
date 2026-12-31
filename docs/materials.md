# Materials

A material says what things in a 3D scene are made of. **New > New material** in **Content** makes one. Click it, and the Inspector shows it on a ball, to
change it there:

- a colour, or a picture and how big the picture is in the scene
- opacity: below 1 what is behind shows through, as with water and glass
- how rough and how metallic it is
- a normal map, for bumps
- glow

Drag it onto a shape or model in the scene, or choose it in the component's **Material** field. Everything made of it changes with it. Bricks stay as
big as they are however long the wall is, unless the material stretches one picture over each side.

**Holes** is for fences and leaves: what is see-through in the picture is cut out, and the rest stays solid. Use **Opacity** for what is see-through all
over or fades out at the edges. See-through things are drawn after everything solid, the furthest first, and cast no shadow.

To fade out one thing and not all that share a material, leave its material empty and lower the last number of its **Color**. On a model that works
with materials too.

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

## Evening, night and fog

**Add > Daylight** changes the light of the whole scene: the colour and strength of the sun and the sky, and fog. The sky behind everything is the
scene's own **Background**, which is also the colour of the fog. An **Animations** component on the same object can turn the evening into the morning,
and so can a script:

```csharp
public partial class Dawn : Behaviour
{
    public float Seconds = 20;

    public override void Update(float seconds)
    {
        if (Object.Get<Daylight>() is not { } light) return;
        light.SunStrength = MathF.Min(1, light.SunStrength + seconds / Seconds);
        Scene.Background = Vector3.Lerp(new(0.05f, 0.06f, 0.12f), new(0.62f, 0.78f, 0.9f), light.SunStrength);
    }
}
```
