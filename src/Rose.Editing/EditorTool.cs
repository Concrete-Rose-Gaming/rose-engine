using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Editing;

/// <summary>
/// Something of your own in Rose Editor: a script in the project's Tools folder, or in a plugin's. It shows in the Tools menu.
/// Its public fields are asked for in its window, and remembered. Tools are not in the finished game. Like a component, the
/// class must be <c>partial</c>.
/// </summary>
/// <example>
/// <code>
/// public partial class LineUp : EditorTool
/// {
///     public float Between = 100;
///     public override void Run()
///     {
///         for (var i = 1; i &lt; Editor.Selected.Count; i++)
///             Editor.Selected[i].Position = Editor.Selected[0].Position + new Vector3(i * Between, 0, 0);
///     }
/// }
/// </code>
/// </example>
public abstract class EditorTool : DataAsset
{
    /// <summary>The editor: the open scene, what is selected, and changes that can be undone.</summary>
    [DataIgnore] public IEditor Editor { get; internal set; } = null!;

    /// <summary>What it is called in the menu. The class name in words, if you don't say.</summary>
    public virtual string Title => "";
    /// <summary>One or two sentences at the top of its window.</summary>
    public virtual string About => "";

    /// <summary>
    /// Do it: the button in its window, or right from the menu when there is nothing to ask for. All that it changes in the scene is one
    /// step for undo. If it throws, the scene stays as it was, and the message is shown.
    /// </summary>
    public virtual void Run() { }

    /// <summary>More for its window, under the fields, with the calls of Dear ImGui: <c>if (ImGui.Button("Again")) ...</c>. Every frame while it is open.</summary>
    public virtual void Window() { }

    /// <summary>Lines and words over the scene, every frame while its window is open.</summary>
    /// <param name="view">What to draw with.</param>
    public virtual void Draw(ISceneView view) { }

    /// <summary>A click in the scene while its window is open.</summary>
    /// <param name="at">In a 2D scene the place, in a 3D one the nearest collider under the mouse, or else the ground.</param>
    /// <param name="on">The object there, if any.</param>
    /// <returns>True if that was for this tool, so that the click selects nothing.</returns>
    public virtual bool Click(Vector3 at, SceneObject? on) => false;

    /// <summary>More for the Inspector, under the fields of a component, with the calls of Dear ImGui. Asked for every component that is shown, whether or not its window is open.</summary>
    /// <returns>True if that changed the component or its object.</returns>
    /// <param name="component">The component that the Inspector shows.</param>
    public virtual bool Inspect(Behaviour component) => false;

    /// <summary>Before the open scene is saved, to put things in order in it.</summary>
    public virtual void BeforeSave() { }

    /// <summary>Before the game or its server is exported. Throw an exception to say what is wrong, and nothing is exported.</summary>
    public virtual void BeforeExport() { }

    public override void VisitData(IDataVisitor visitor) { }
}

/// <summary>What a tool can do with the editor.</summary>
public interface IEditor
{
    /// <summary>The scene or prefab that is open. Objects are made and removed in it as in a game: <c>Scene.Spawn("Tree", place)</c>.</summary>
    Scene Scene { get; }
    /// <summary>What is selected, in the order of the Objects panel.</summary>
    IReadOnlyList<SceneObject> Selected { get; }
    /// <summary>Select objects, in place of what is selected.</summary>
    /// <param name="objects">The objects. Empty selects nothing.</param>
    void Select(IEnumerable<SceneObject> objects);
    /// <summary>
    /// Change the scene in one step for undo. Not needed in <see cref="EditorTool.Run"/>, <see cref="EditorTool.Click"/> and
    /// <see cref="EditorTool.BeforeSave"/>, which are such a step already. From <see cref="EditorTool.Inspect"/> it happens at the end of the frame.
    /// </summary>
    /// <param name="what">What to call the step in the Edit menu.</param>
    /// <param name="change">Makes the change.</param>
    void Change(string what, Action change);
    /// <summary>The project's folder, with Content, Scenes, Prefabs and Scripts in it. What a tool writes into Content is built and appears in the panel.</summary>
    string Folder { get; }
    /// <summary>The names of the project's scenes and prefabs.</summary>
    IReadOnlyList<string> Scenes { get; }
    /// <summary>The names of the prefabs in the project and its plugins.</summary>
    IReadOnlyList<string> Prefabs { get; }
    /// <summary>Read a scene that is not open, to look through it. Changes to it are not kept.</summary>
    /// <param name="name">The name of the scene.</param>
    Scene ReadScene(string name);
}

/// <summary>The picture of the scene, for <see cref="EditorTool.Draw"/>.</summary>
public interface ISceneView
{
    /// <param name="color">Red, green, blue and how solid, from 0 to 1.</param>
    /// <summary>A line between two places.</summary>
    /// <param name="from">Where it begins.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="thickness">How wide it is, in pixels.</param>
    void Line(Vector3 from, Vector3 to, Vector4 color, float thickness = 2);
    /// <summary>The outline of a box that stands straight.</summary>
    /// <param name="middle">Its middle.</param>
    /// <param name="size">Its width, height and depth.</param>
    /// <param name="color">Its colour. The last number is how solid it is.</param>
    void Box(Vector3 middle, Vector3 size, Vector4 color);
    /// <summary>Words at a place in the scene.</summary>
    /// <param name="at">The place.</param>
    /// <param name="text">What they say.</param>
    /// <param name="color">Their colour. The last number is how solid they are.</param>
    void Text(Vector3 at, string text, Vector4 color);
    /// <summary>Where a click would be now, or null while the mouse is somewhere else.</summary>
    Vector3? Mouse { get; }
}
