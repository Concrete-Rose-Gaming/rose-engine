# Cameras

A scene is seen through its **Game Camera**. Type the name of an object in **Follow**, and the camera keeps it in view. In a 3D scene, a camera that
is selected shows what it sees in the corner of the scene view.

## Changing from one to another

A scene can have several. The first in the list that is switched on and fills the window is the one the player looks through, so switch it off to
look through the next:

```csharp
public partial class LooksFromAbove : Behaviour
{
    public string Other = "Camera above";

    public override void OnTouch(SceneObject other)
    {
        // Find leaves out what is switched off, so this is how to get at it.
        if (Scene.FindTemplate(Other) is not { } above || Scene.Find("Camera") is not { } usual) return;
        above.Active = true;
        usual.Active = false;
    }
}
```

## A map in the corner, or two players on one screen

**Part** is the part of the window that a camera fills: left, bottom, width and height, where 1 is the whole of it.

- A map in the top right corner is a second camera that looks down, with a Part of 0.75, 0.7, 0.25 and 0.3.
- Two halves side by side are one camera with 0, 0, 0.5 and 1, and another with 0.5, 0, 0.5 and 1.

Texts, buttons and menus lie over all of them.

## A television

1. Add a camera, place it, and set **ShowsOn** to **Pictures**. Only the pictures show it then.
2. Add a **Camera picture** and choose the camera in its **Camera** field. It is flat, and seen from its front.

A camera's **PictureSize** is how sharp it is. Each camera draws the scene once more in every frame, so a few small ones are better than many big
ones.

## Glow, colours and darker corners

Add **Camera Effects** to the camera's object to change its whole picture. In the scene view you see them in the corner while the camera is
selected, and everywhere when you play. The texts, buttons and menus on the screen are not changed.

The fields can be keys of an animation, or set by a script. This one makes the picture red for a moment when the player is hurt:

```csharp
public partial class HurtFlash : Behaviour
{
    private float _hurt;

    public override void OnTouch(SceneObject other)
    {
        if (other.Name == "Spikes") _hurt = 1;
    }

    public override void Update(float seconds)
    {
        _hurt = MathF.Max(0, _hurt - seconds * 2);
        if (Scene.Find("Camera")?.Get<CameraEffects>() is { } effects)
        {
            effects.CornerColor = new Vector3(0.8f, 0, 0);
            effects.Corners = _hurt;
        }
    }
}
```
