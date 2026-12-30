# Text, buttons and menus

There are two kinds of text. A **Label** is in the scene, like a sign or a name over a head. **Screen Text** stays on the screen while the game moves
behind it.

## On the screen

**Add > On the screen** has **Text**, **Button**, **Text box**, **Slider or bar** and **Panel or picture**. Each has a **Spot**, a corner, an edge or the middle, that it keeps
to whatever the size of the window. Its **Position** moves it from there, right and up. The screen counts as 720 high.

Hang a button on a panel, and it keeps to a spot of the panel.

```csharp
public partial class HealthBar : Behaviour
{
    public float Health = 100;

    // On an object with a Slider whose Player Moves It is off.
    public override void Update(float seconds) => Object.Get<Slider>()!.Value = Health / 100;
}
```

## Buttons

A button's **Does** says what happens: open or close a menu, go to a scene, start again, save, load, quit. For anything else, leave it on
**Nothing** and put a script on the same object:

```csharp
public partial class BuySword : Behaviour
{
    public override void OnPress()
    {
        var gold = Scene.Progress.Get("gold", 0);
        if (gold < 10) return;
        Scene.Progress.Set("gold", gold - 10);
        Object.Get<Button>()!.Text = "Yours";
    }
}
```

Buttons work with the mouse, with the arrow keys and Enter, and with a gamepad.

## Typing

A **Text Box** is a line that the player types in. `Object.Get<TextBox>()!.Text` is what it says now, and a script on the same object is told when the
player presses Enter:

```csharp
public partial class AskName : Behaviour
{
    public override void OnEnter(string text)
    {
        Scene.Progress.Set("name", text);
        Scene.Load("level 1");
    }
}
```

To open one with a key, as chats do, call its `StartTyping()`.

## Menus

An object with a **Menu** component is a menu. What hangs on it shows only while it is open, and the game stands still behind it.

- **Add > On the screen > Pause menu** makes a whole one, which Escape opens.
- For a title screen, tick **OpenAtStart**.
- For a shop, call `Scene.OpenMenu("Shop")` in a script, with the name of the object that has the Menu.

Select a menu to see it in the scene. While playing in the editor, Escape goes to a game that has a menu for it; F5 stops.

## Fonts

Without a **Font**, text is in the engine's own. Drop a TTF or OTF file on the window to use another.

## Drawing it yourself

A script can write anywhere on the screen. Here 0, 0 is the bottom-left corner and a unit is a pixel:

```csharp
public partial class Clock : Behaviour
{
    public override void Draw(Renderer renderer) =>
        renderer.Text.Draw(renderer.Ui, $"{Scene.Seconds:0} seconds", new Vector2(20, 20), new TextStyle(32), anchor: Vector2.Zero);
}
```
