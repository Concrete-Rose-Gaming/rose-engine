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
    /// <remarks>Of an object that belongs to a player it is what that player presses, also on a server. There only the controls of the project come across, not single keys.</remarks>
    protected Input Input => Player?.Input ?? Scene.Host.Input;
    /// <summary>Whose object this is, or null. What hangs on it belongs to the same player.</summary>
    public Player? Player => Object.Player;
    /// <summary>Sounds and music: <c>Audio.Play(CoinSound)</c>, where <c>CoinSound</c> is a public <see cref="AssetId"/> field.</summary>
    protected Audio Audio => Scene.Repeats ? SceneHost.Silence : Scene.Host.Audio;
    /// <summary>Lines, words and numbers over the game, seen only in the editor: <c>Debug.Value("speed", speed)</c>.</summary>
    protected DebugView Debug => Scene.Debug;

    /// <summary>Whether it is still updated while the game stands still for a menu. Most scripts should stand still too.</summary>
    public virtual bool RunsWhilePaused => false;

    /// <summary>For a game online: where it runs when it is on an <see cref="Online"/> object, or on what hangs on one.</summary>
    public virtual RunsOn RunsOn => RunsOn.Server;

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
    /// <param name="seconds">The time since the last frame. Multiply by it, and things go equally fast on every computer.</param>
    public virtual void Update(float seconds) { }
    /// <summary>60 times a second while playing, however fast frames are drawn. Move things that collide here.</summary>
    /// <param name="seconds">The time of one step, always 1/60.</param>
    public virtual void FixedUpdate(float seconds) { }
    /// <summary>This object's <see cref="Collider"/> started touching another's.</summary>
    /// <param name="other">What it touched.</param>
    public virtual void OnTouch(SceneObject other) { }
    /// <summary>They no longer touch, perhaps because <paramref name="other"/> is gone from the scene.</summary>
    /// <param name="other">What it no longer touches.</param>
    public virtual void OnLeave(SceneObject other) { }
    /// <summary>The <see cref="Button"/> on this object was pressed.</summary>
    public virtual void OnPress() { }
    /// <summary>Somebody came into the game. Called where the script runs, for all scripts there are, also for those who came before the script.</summary>
    /// <param name="player">Who came.</param>
    public virtual void OnJoin(Player player) { }
    /// <summary>Somebody left the game. Their objects go right after this.</summary>
    /// <param name="player">Who left.</param>
    public virtual void OnQuit(Player player) { }
    /// <summary>
    /// Ask the server for something, from the computer of a player: to buy, to open, to say. There the same component hears it in
    /// <see cref="OnAsked"/>. The object has to be <see cref="Online"/>. In a game for one, it is heard at once.
    /// </summary>
    /// <param name="message">What to ask. Your own words, which <see cref="OnAsked"/> reads.</param>
    public void TellServer(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Scene.Repeats) return;
        if (Scene.Role == SceneRole.Player) Scene.Wire?.TellServer(this, message);
        else if (Scene.Me is { } me) OnAsked(me, message);
    }
    /// <summary>
    /// On the server: a player used <see cref="TellServer"/>. Anybody can send anything, whenever they like, so check that this player may
    /// do it, and can: that they are near, and have the gold.
    /// </summary>
    /// <param name="player">Who asks.</param>
    /// <param name="message">What they sent.</param>
    public virtual void OnAsked(Player player, string message) { }
    /// <summary>
    /// Tell all players that something happened that is over at once: a hit, a bang. The same component hears it in <see cref="OnTold"/>.
    /// What lasts belongs in a <see cref="SharedAttribute"/> field, which those who come later get too.
    /// </summary>
    /// <param name="message">What to tell. Your own words, which <see cref="OnTold"/> reads.</param>
    public void TellEveryone(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Scene.Role == SceneRole.Alone) OnTold(message);
        else if (Scene.Role == SceneRole.Server) Scene.Wire?.TellEveryone(this, message);
    }
    /// <summary>With every player: the server used <see cref="TellEveryone"/>. The place for sounds and sparks.</summary>
    /// <param name="message">What the server sent.</param>
    public virtual void OnTold(string message) { }
    /// <summary>The player moved the <see cref="Slider"/> on this object, to <paramref name="value"/>, 0 to 1.</summary>
    /// <param name="value">Where the slider is now.</param>
    public virtual void OnSlide(float value) { }
    /// <summary>The player pressed Enter in the <see cref="TextBox"/> on this object.</summary>
    /// <param name="text">What is in the box.</param>
    public virtual void OnEnter(string text) { }
    /// <summary>Every drawn frame. Built-in components also draw while the scene is being edited; scripts only while playing.</summary>
    /// <param name="renderer">What to draw with.</param>
    public virtual void Draw(Renderer renderer) { }

    /// <summary>The space it takes up around the object's position before the object's own size and turn, for picking with the mouse.</summary>
    public virtual (Vector3 Min, Vector3 Max)? Bounds => null;

    public override void VisitData(IDataVisitor visitor) { }
    /// <summary>What it remembers besides its data, for saved games: private fields too. Written by the generator.</summary>
    /// <param name="visitor">Gets each field in turn, and may change it.</param>
    public virtual void VisitState(IDataVisitor visitor) { }
    /// <summary>The fields that are <see cref="SharedAttribute"/>. Written by the generator.</summary>
    /// <param name="visitor">Gets each field in turn, and may change it.</param>
    public virtual void VisitShared(IDataVisitor visitor) { }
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
