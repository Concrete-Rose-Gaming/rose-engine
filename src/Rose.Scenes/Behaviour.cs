using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>
/// A component: something an object is or does. The built-in ones draw, collide and move; a game adds its own by
/// deriving from this in a script. Public fields are saved with the scene and shown in the editor, with
/// <see cref="DataTipAttribute"/> and <see cref="DataRangeAttribute"/> honoured. The class must be <c>partial</c>: the
/// source generator writes the code that saves and shows it.
/// </summary>
/// <example>
/// <code>
/// public partial class Coin : Behaviour
/// {
///     public float TurnSpeed = 90;
///     public override void Update(float seconds) => Object.Rotation.Z += TurnSpeed * seconds;
///     public override void OnTouch(SceneObject other) { if (other.Name == "Player") Object.Destroy(); }
/// }
/// </code>
/// </example>
public abstract class Behaviour : DataAsset
{
    /// <summary>The object this component is on.</summary>
    [DataIgnore] public SceneObject Object { get; internal set; } = null!;
    /// <summary>The scene the object is in.</summary>
    public Scene Scene => Object.Scene;
    /// <summary>Keys and mouse: <c>Input.IsDown(Key.Space)</c>, or named actions.</summary>
    protected Input Input => Scene.Host.Input;
    /// <summary>Sounds and music: <c>Audio.Play(CoinSound)</c>, where <c>CoinSound</c> is a public <see cref="AssetId"/> field.</summary>
    protected Audio Audio => Scene.Host.Audio;
    /// <summary>Lines, words and numbers over the game, seen only in the editor: <c>Debug.Value("speed", speed)</c>.</summary>
    protected DebugView Debug => Scene.Debug;

    /// <summary>Whether it is still updated while the game stands still for a menu. Most scripts should stand still too.</summary>
    public virtual bool RunsWhilePaused => false;

    internal bool Started { get; set; }
    /// <summary>It threw while playing, so it is left alone until the scene starts again.</summary>
    internal bool Faulted { get; set; }

    /// <summary>Once, before the first update of the object while playing.</summary>
    public virtual void Start() { }
    /// <summary>
    /// Instead of <see cref="Start"/> when a saved game is loaded, once every object is there. All that the script
    /// remembered is back already: numbers, text, objects, components, and lists of them. Make again here what a save
    /// cannot hold, such as a sound that was playing.
    /// </summary>
    public virtual void OnLoaded() { }
    /// <summary>Every drawn frame while playing.</summary>
    public virtual void Update(float seconds) { }
    /// <summary>60 times a second while playing, however fast frames are drawn. Move things that collide here.</summary>
    public virtual void FixedUpdate(float seconds) { }
    /// <summary>This object's <see cref="Collider"/> started touching another's.</summary>
    public virtual void OnTouch(SceneObject other) { }
    /// <summary>They no longer touch, perhaps because <paramref name="other"/> is gone from the scene.</summary>
    public virtual void OnLeave(SceneObject other) { }
    /// <summary>The <see cref="Button"/> on this object was pressed.</summary>
    public virtual void OnPress() { }
    /// <summary>The player moved the <see cref="Slider"/> on this object, to <paramref name="value"/>, 0 to 1.</summary>
    public virtual void OnSlide(float value) { }
    /// <summary>Every drawn frame. Built-in components also draw while the scene is being edited; scripts only while playing.</summary>
    public virtual void Draw(Renderer renderer) { }

    /// <summary>The space it takes up around the object's position before the object's own size and turn, for picking with the mouse.</summary>
    public virtual (Vector3 Min, Vector3 Max)? Bounds => null;

    public override void VisitData(IDataVisitor visitor) { }
    /// <summary>What it remembers besides its data, for saved games: private fields too. Written by the generator.</summary>
    public virtual void VisitState(IDataVisitor visitor) { }
}

/// <summary>
/// A component whose class is not there: its script was deleted, renamed or does not compile yet. Keeps the saved text
/// as it was, so saving the scene does not lose it.
/// </summary>
internal sealed class MissingBehaviour(string typeName, string json) : Behaviour
{
    public override string DataTypeName => typeName;
    public string Json { get; } = json;
}
