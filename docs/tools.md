# Tools of your own

A tool is a script that works in the editor and not in the game. It fills a scene with trees, lines things up, checks that no level lacks a start, or
draws the way a monster walks. **Tools > New tool** makes one, in the project's `Tools` folder, and it is in the **Tools** menu as soon as you save it.

Tools are not in the game that you export.

## One that does something

```csharp
public partial class Scatter : EditorTool
{
    public override string About => "Puts copies of the selected objects around them, each turned another way.";

    public int Copies = 20;
    [DataRange(1, 5000)] public float Width = 500;

    public override void Run()
    {
        foreach (var o in Editor.Selected)
        {
            for (var i = 0; i < Copies; i++)
            {
                var away = new Vector2(Random.Shared.NextSingle() - 0.5f, Random.Shared.NextSingle() - 0.5f) * Width;
                var copy = Editor.Scene.Spawn(o, o.Position + (Editor.Scene.Is3D ? new Vector3(away.X, 0, away.Y) : new Vector3(away, 0)));
                if (Editor.Scene.Is3D) copy.Rotation.Y = Random.Shared.Next(360);
                else copy.Rotation.Z = Random.Shared.Next(360);
            }
        }
    }
}
```

- The public fields are in its window, as those of a component are in the Inspector, with the same `[DataTip]` and `[DataRange]`. What you fill in is remembered.
- `Run` is the button. A tool without fields has no window: choosing it in the menu runs it.
- `Editor.Scene` is the open scene. What you know from [scripts](scripts.md) works: `Find`, `All<Coin>()`, `Spawn`, `Destroy`, `Add`. The scripts of your game are there too.
- `Editor.Selected` is what is selected, and `Editor.Select(...)` selects something else.
- Everything that `Run` changes is one step for **Undo**. If something goes wrong in it, the scene stays as it was, and the Console says where.

## One that looks

`Draw` puts lines and words over the scene while the window is open, and `Click` gets the clicks in the scene.

```csharp
public partial class Ruler : EditorTool
{
    public override string About => "Click two places to see how far apart they are.";

    private Vector3? _from, _to;

    public override bool Click(Vector3 at, SceneObject? on)
    {
        if (_from is null || _to is not null) (_from, _to) = (at, null);
        else _to = at;
        return true; // the click was for the ruler, and selects nothing
    }

    public override void Draw(ISceneView view)
    {
        if (_from is not { } from || (_to ?? view.Mouse) is not { } to) return;
        view.Line(from, to, new Vector4(1, 0.8f, 0.3f, 1));
        view.Text((from + to) / 2, $"{Vector3.Distance(from, to):0.##}", new Vector4(1, 1, 1, 1));
    }
}
```

## One that checks

`BeforeExport` runs before the game or its server is exported. Throw an exception, and nothing is exported until it is put right. `BeforeSave` runs before
a scene is saved, and may tidy it up.

```csharp
public partial class CheckScenes : EditorTool
{
    public override void Run() => Check();
    public override void BeforeExport() => Check();

    private void Check()
    {
        foreach (var name in Editor.Scenes)
            if (!Editor.ReadScene(name).All<GameCamera>().Any())
                throw new Exception($"The scene {name} has no camera");
        Log.Info("Every scene has a camera.");
    }
}
```

`RoseEditor "My Game" --tool CheckScenes --frames 1` runs a tool without anybody there, for a build machine. It ends with 1 if the tool threw.

## More in windows and in the Inspector

`Window` adds to the tool's own window, and `Inspect` adds to a component in the Inspector. Both use Dear ImGui, which the
editor is made with: a call draws a thing and says whether it was used.

```csharp
public partial class BodyHelper : EditorTool
{
    public override bool Inspect(Behaviour component)
    {
        if (component is not Body || component.Object.Get<Collider>() is not null) return false;
        ImGui.TextWrapped("Without a collider it falls through everything.");
        if (!ImGui.Button("Add a box")) return false;
        var o = component.Object;
        Editor.Change("Add a box", () => o.Add(new BoxCollider()));
        return false; // true is for changing a field right here
    }
}
```

To bring in a kind of file that the editor doesn't know, read it in `Run` and write a picture, a model or a scene into `Path.Combine(Editor.Folder, "Content")`.
The editor notices, and it is in **Content** a moment later.

A tool can be used in other projects as well: put it into a [plugin](plugins.md).
