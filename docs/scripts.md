# Scripts

A script is a component of your own, written in C# or in Lua. This page is about C#. [Scripts in Lua](lua.md) says the same
about Lua, and a game can have both.

**Project > New script** makes one. It is compiled when you save it. If something is wrong, the line and the reason show behind that line and
in the **Console**, and the game keeps the last scripts that worked. Then add it to an object with **Add component**.

You can write in the editor, or in a program such as Visual Studio Code: scripts are ordinary files in the project's `Scripts` folder, and the
editor notices when they change.

## Writing in the editor

**Code**, at the top of the window, or F2, puts your scripts in place of the scene. The project's files are on the left and those that are open in tabs.
F11 leaves only the code. The other keys are in [Keys of the editor](keys.md). Play starts from here too, and stopping brings you back.

## Visual Studio Code and Visual Studio

Both know the engine. Point at anything in a script, such as `Scene.Spawn`, to read what it does, what it needs and what it gives back. They also
complete names while you type, and underline mistakes.

1. Install one of the two, and the free .NET SDK, version 10, from dotnet.microsoft.com/download. Visual Studio brings it, if it is new enough
   for .NET 10. Only the code editor needs it: Rose Editor, and the games you make, don't.
2. In Rose Editor, choose **Project > Open in a code editor**. Visual Studio Code opens if it is there, or else Visual Studio.
3. The first time, Visual Studio Code offers to install its extension for C#. Accept that, and give it a minute.

Open the whole project folder, or the `.sln` file in it, and not one script by itself: a script alone doesn't know the engine. A project that comes from
somebody else has to be opened in Rose Editor once before that, which puts the engine's descriptions into it.

Play and export from Rose Editor as always. It compiles the scripts by itself, and the **Console** has the last word on mistakes.

## What a script looks like

```csharp
public partial class Turret : Behaviour
{
    // Public fields show in the Inspector and are saved with the scene.
    [DataTip("Shots in a second.")]
    public float Rate = 2;
    [DataRange(0, 1)] public float Spread = 0.1f;
    public Vector4 Color = Vector4.One;
    public AssetId Sound;             // something from Content
    public string Target = "Player"; // the name of an object in the scene

    // Private ones are the script's own memory.
    private float _wait;
    private SceneObject? _target;

    public override void Start() => _target = Scene.Find(Target);

    public override void Update(float seconds)
    {
        _wait -= seconds;
        if (_wait > 0 || _target is null || _target.Destroyed) return;
        _wait = 1 / Rate;
        Audio.Play(Sound);
        Log.Info($"{Object.Name} shoots at {_target.Name}");
    }
}
```

The class has the name of its file, and it always says `partial`.

## When it runs

- `Start()`: once, before anything else. Not in a constructor or a field's first value: the script is not in the scene yet there.
- `Update(float seconds)`: once for each picture. `seconds` is the time since the last one: multiply by it, and the game goes equally fast on
  every computer.
- `FixedUpdate(float seconds)`: 60 times a second. Move things that collide here.
- `OnTouch(SceneObject other)` and `OnLeave(SceneObject other)`: when it begins and stops touching something. Both need a collider.
- `OnPress()`, `OnSlide(float value)` and `OnEnter(string text)`: for the button, slider or text box on the same object.
- `Draw(Renderer renderer)`: to draw something of its own.
- `OnLoaded()`: in place of `Start`, when a [saved game](saving.md) is loaded.

## What it can reach

- `Object`: the object it is on. `Object.Position`, `Object.Rotation`, `Object.Active`, `Object.Destroy()`.
- `Object.Get<Sprite>()`: another component of the object, or null if it has none.
- `Scene.Find("Player")`: an object by its name. `Scene.All<Coin>()`: every component of a kind.
- `Scene.Spawn("Bullet", place)`: a new use of a [prefab](objects.md).
- `Scene.Load("level 2")`: go to another scene.
- `Input`: [keys, mouse and gamepads](controls.md). `Audio`: [sound and music](sound.md).
- `Log.Info("...")`: a message in the Console. `Debug`: [lines and numbers over the game](debugging.md).

## Moving something

```csharp
public partial class Chaser : Behaviour
{
    public string Target = "Player";
    public float Speed = 120;

    public override void FixedUpdate(float seconds)
    {
        if (Scene.Find(Target) is not { } target) return;
        var way = target.WorldPosition - Object.WorldPosition;
        if (way.Length() < 5) return;
        Object.Move(Vector3.Normalize(way) * Speed * seconds); // stops at walls, and slides along them
    }
}
```

Setting `Object.Position` puts it there at once, through walls too.

## Giving something another name

When you rename a field, the scenes don't know it: what they have under the old name would be left out, and the **Console** says so. Tell what it was
called before, and everything comes along: scenes, prefabs, animations and the saved games of your players.

```csharp
[DataWas("Shooter")]                      // the whole script had another name
public partial class Cannon : Behaviour
{
    [DataWas("Speed")] public float ShotSpeed = 400;
    [DataWas("Gold"), DataWas("Money")] public int Price = 10; // it had two before
}
```

Scenes get the new name when you save them. Leave it there as long as players may have saved games from before.

## Good to know

- `Update` runs for every object with the script, so look things up in `Start` and remember them.
- An error in a script stops that component and shows in the Console. The rest of the game goes on.
- Scripts can do anything that a program on your computer can. Open only projects from people you trust.
