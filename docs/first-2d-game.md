# Your first 2D game

You make a platformer from nothing: ground to run on, coins to collect, a score, and a pause menu. Coloured boxes stand in for pictures.
Whatever goes wrong, Ctrl+Z undoes it.

## 1. A new project

Choose **File > New project**, type a name, choose **Empty** and press **Create**. The scene has one object, the camera.

## 2. Something to stand on

1. Choose **Add > Wall or floor**. A grey bar appears.
2. In the Inspector, set its **Position** to 0, -200 and its **Scale** to 4, 1. Drag over a number to change it, or double-click it to type.

## 3. A player

1. Choose **Add > Player**, and set its **Position** to 0, 0.
2. Under **Player Control**, set **Style** to **Platformer**. The other style is for games seen from above.
3. Press **Play**. Run with A and D, or the arrow keys, and jump with Space. Press **Stop** when you have seen it.

What changes while the game is played is not kept, so do your building while it is stopped.

## 4. A camera that follows

Select **Camera** in the Objects list and type `Player` in its **Follow** field.

## 5. More to jump on

1. Select the wall and press Ctrl+D. That makes a copy. Set its **Scale** to 1, 1.
2. Drag it up and to the right, by the arrows or by the square between them.
3. Make a few more. The player jumps about 140 units high, so leave no bigger step than that.

Press **Play** now and then and see if you can get everywhere.

## 6. A coin

1. Choose **Add > Sprite**. At the top of the Inspector, change its name to `Coin`.
2. Under **Sprite**, set **Size** to 28, 28 and choose a yellow **Color**.
3. Press **Add component** and choose **Box Collider**. Take the tick off **Solid**, so the player can run into it without being stopped.
4. Press **Add component** and choose **Spin**.

A coin goes away when it is touched, which takes a script. Choose **Project > New script**, call it `Coin`, and put this in it:

```csharp
public partial class Coin : Behaviour
{
    public override void OnTouch(SceneObject other)
    {
        // Only the player collects coins.
        if (other.Get<PlayerControl>() is null) return;
        Object.Destroy();
    }
}
```

Press **Save**, at the top right. If something is wrong with the script, the reason appears behind the line it is about. Then press **Scene**, at the
top left, to get back from the code, select the coin in the Objects list, press **Add component** and choose **Coin**, which is at the end of the list.

Drag the coin to a place where the player gets to, press **Play** and collect it.

## 7. Many coins

1. Right-click the coin in the Objects list and choose **Make a prefab**. It now stands in **Content**, and the one in the scene is a use of it.
2. Drag it from **Content** into the scene, as often as you like.

Double-click the prefab in Content to change it, its colour for instance, and all the coins change. **File > Open scene > main** goes back.

## 8. A score

1. Choose **Add > On the screen > Text**, and call it `Score`. Set its **Spot** to **TopLeft** and its **Position** to 30, -40.
2. Make a script called `Score`:

```csharp
public partial class Score : Behaviour
{
    private int _all;

    public override void Start() => _all = Scene.All<Coin>().Count();

    public override void Update(float seconds)
    {
        var left = Scene.All<Coin>().Count();
        Object.Get<ScreenText>()!.Text = left == 0 ? "You found them all!" : $"Coins {_all - left} of {_all}";
    }
}
```

3. Save it, select the text and add the **Score** component to it.

## 9. Falling off

A player who misses a jump falls for ever. This script puts them back at the start. Call it `BackToStart` and add it to the player:

```csharp
public partial class BackToStart : Behaviour
{
    [DataTip("Lower than this counts as fallen.")]
    public float Lowest = -800;

    private Vector3 _start;

    public override void Start() => _start = Object.Position;

    public override void FixedUpdate(float seconds)
    {
        if (Object.Position.Y < Lowest) Object.Position = _start;
    }
}
```

`Lowest` is public, so it stands in the Inspector, where you can change it without touching the script.

## 10. A pause menu

Choose **Add > On the screen > Pause menu**. That is all: Escape opens it while the game is played. Click its buttons in the scene to change
what they say. **View > Things on the screen** hides them while you work on the rest.

## 11. Give it to someone

Save with Ctrl+S, then choose **File > Export game** and a folder. In it is your game with an executable of its own, which runs on computers
that have the same system as yours. Zip the folder and send it.

## What next

- Put pictures in **Content** (drop PNG or Aseprite files on the window) and choose them in the **Picture** field of your sprites.
- Give the coin a sound: [Sound and music](sound.md).
- Let a platform move: [Animation](animation.md).
- Open the **2D starter** as another project, and look at how its enemy, goal and settings are made.
