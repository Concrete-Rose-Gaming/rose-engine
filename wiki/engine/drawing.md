# Drawing

Everything is drawn in `Render`, anew for each picture, through the [`Renderer`](xref:Rose.Render.Renderer). You say what is there; it sorts and groups by itself. The order
is: 3D, then `Sprites` through the camera, then `Ui` on the screen, then overlays such as the developer tools.

## Sprites

```csharp
public sealed class Creatures(GameContext context, AssetId rosebud)
{
    private readonly SpriteSheet _sheet = context.Assets.LoadSprite(rosebud);

    public void Draw(Renderer renderer, Vector2 at, double seconds, bool walks)
    {
        var frame = _sheet.FrameAt(_sheet.FindTag(walks ? "walk" : "idle"), seconds);
        renderer.Sprites.Draw(_sheet, frame, new Vector3(at, 0), layer: 1);
    }
}
```

Which frame it is depends only on the time, so nothing has to be remembered for each creature. Higher layers are drawn over lower ones; within a layer, what has the bigger
z is further back.

`renderer.Sprites.Draw(texture, place, size)` draws a plain picture. `assets.White` is a white dot for boxes and lines, in any colour.

## The camera

```csharp
// 2D: at a Zoom of 1 a unit is a pixel.
renderer.Camera.Orthographic = true;
renderer.Camera.Position = new Vector3(120, 40, 0);
renderer.Camera.Zoom = 2;

// 3D
renderer.Camera.Orthographic = false;
renderer.Camera.Position = new Vector3(0, 6, -10);
renderer.Camera.Rotation = Quaternion.CreateFromYawPitchRoll(0, 0.5f, 0);
```

`ScreenToWorld` and `ScreenToRay` say what is under the pointer. [`StrategyCamera`](xref:Rose.Render.StrategyCamera) is a ready one for looking at a map: it pans, turns, and
leans down as it comes closer.

## Text

```csharp
var (width, height) = renderer.Viewport;
var style = new TextStyle(32) { Color = new Vector4(1, 0.9f, 0.7f, 1) };
renderer.Text.Draw(renderer.Ui, "Midnight", new Vector2(width / 2f, height - 40), style);
```

`Ui` counts in pixels from the bottom left. With `renderer.Sprites` in its place, the text is in the world. `anchor` is the point of the text that goes there: `(0, 1)` is its
top left, and without one it is the middle.

## Meshes

Build a shape once, and draw it as often as you like. Copies of one mesh are one call.

```csharp
public sealed class Ground
{
    private Handle<Mesh> _tile;

    public void Init(Renderer renderer)
    {
        var builder = new MeshBuilder();
        Vector2[] square = [new(-1, -1), new(-1, 1), new(1, 1), new(1, -1)];
        var (top, side) = (new Vector4(0.45f, 0.7f, 0.4f, 1), new Vector4(0.4f, 0.3f, 0.25f, 1));
        builder.AddPrism([square], bottom: -0.5f, top: 0, top, side, side);
        _tile = renderer.Meshes.Create(builder.Build(), "tile");
    }

    public void Draw(Renderer renderer)
    {
        for (var x = -5; x <= 5; x++)
            for (var z = 0; z <= 10; z++) renderer.Meshes.Draw(_tile, new Vector3(x * 2, 0, z * 2));
    }
}
```

A triangle is seen from the side from which its corners go clockwise.

## Models

```csharp
public sealed class Hero(GameContext context, AssetId hero)
{
    private readonly Handle<Model> _model = context.Renderer.Models.Load(context.Assets, hero);
    private ModelPose? _pose;

    public void Draw(Renderer renderer, Vector3 at, float seconds)
    {
        var file = renderer.Models.Get(_model).File;
        _pose ??= new ModelPose(file);
        if (file.FindClip("walk") is { } walk) _pose.Sample(walk, seconds);
        renderer.Models.Draw(_model, Matrix4x4.CreateTranslation(at), _pose);
    }
}
```

`_pose.Blend(clip, seconds, weight)` mixes a second clip in, to go over smoothly. Bones are moved on the graphics card. A crowd
that shares a few poses costs a few calls, whatever its size. `NodeMatrix` says where a hand is, to put something into it.

## Light

```csharp
renderer.Lighting.Style = LightingStyle.Realistic;   // Toon, in three flat steps, if you don't say
renderer.Lighting.ToLight = Vector3.Normalize(new Vector3(0.4f, 1, -0.3f));
renderer.Lighting.SunIntensity = 2;
renderer.Lighting.ShadowDistance = 60;               // shadows reach this far, and are sharper the shorter it is
```

`Toon` is flat colour in steps, with haze in the distance. `Realistic` has metal and roughness, light from the sky and the ground, and shadows of the sun.

## The whole picture

- `renderer.Effects = new PictureEffects { Glow = 0.6f, Saturation = 1.1f }` changes the picture of the world and leaves `Ui` alone. `Effects.Steps` takes
  [shaders of your own](../../docs/shaders.md).
- `renderer.CreateTarget(512, 512)` makes a picture to draw into, and `renderer.DrawInto(target, () => { ... })` draws there first, with a camera and
  light of its own: a portrait, a mirror, a map on a table.
- `renderer.Billboards.Draw` is for many small pictures that face the camera, such as smoke.

## What it does not do

Meshes cannot be see-through; models can. Sprites don't disappear behind 3D things: use billboards for that.
