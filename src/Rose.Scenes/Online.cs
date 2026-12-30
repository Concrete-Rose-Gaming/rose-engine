using System.Numerics;
using Rose.Data;

namespace Rose.Scenes;

/// <summary>Where a component of an <see cref="Online"/> object runs. In a game for one player there is only one place, and everything runs there.</summary>
public enum RunsOn
{
    /// <summary>Only on the server, which decides what happens. The players see what comes of it.</summary>
    Server,
    /// <summary>With every player, for what is only seen or heard.</summary>
    Players,
    /// <summary>
    /// On the server, and with the player whose object it is, who then need not wait for the server's answer. It has to do the
    /// same in both places: use only the controls, its own fields and what is in the way.
    /// </summary>
    ServerAndOwner,
}

/// <summary>Somebody who plays. A game for one has one.</summary>
public sealed class Player
{
    internal Player(int number, string name, Input input) => (Number, Name, Input) = (number, name, input);

    /// <summary>Nobody else gets it as long as the game runs.</summary>
    public int Number { get; }
    /// <summary>What the player is called.</summary>
    public string Name { get; internal set; }
    /// <summary>What they play with: what <see cref="PlayerStart"/> made for them. Null once it is destroyed.</summary>
    public SceneObject? Object
    {
        get => field is { Destroyed: false } ? field : null;
        internal set;
    }
    /// <summary>It is the one at this computer. On a server, nobody is.</summary>
    public bool IsMe { get; internal init; }

    /// <summary>
    /// What this player keeps: their gold, their level. On a server with accounts it is there again when they come back, on another
    /// day too, and it is known only there: share with <see cref="SharedAttribute"/> what players should see of it.
    /// In a game for one it is <see cref="Scene.Progress"/>, and part of each saved game.
    /// </summary>
    public Progress Progress { get; internal init; } = new();

    /// <summary>What they press.</summary>
    internal Input Input { get; }
    /// <summary>On a server: this tick has something of theirs to go by. Without it their objects wait, so that they move as they did for them.</summary>
    internal bool HasInput { get; set; }
    /// <summary>What their camera sees, for whoever has it elsewhere.</summary>
    internal (Quaternion Look, Vector2 Points)? Seen { get; set; }

    /// <summary>3D: which way their camera looks.</summary>
    public Quaternion Look => Seen?.Look ?? Object?.Scene.MainCamera?.Object.WorldOrientation ?? Quaternion.Identity;
    /// <summary>2D: the place in the scene that their mouse points at.</summary>
    public Vector2 PointsAt => Seen?.Points ?? Object?.Scene.PointsAt ?? default;

    public override string ToString() => Name;
}

/// <summary>
/// Everybody who plays sees the same one: it lives on the server, which sends where it is to the players. Its scripts run there too, and their
/// controls are those of the player it belongs to. What has no Online is each player's own: walls, cameras, menus and decoration.
/// What hangs on it comes along, but moves on its own for others only with an Online of its own.
/// </summary>
public sealed partial class Online : Behaviour
{
    /// <summary>All players know of it, wherever they are. For what has no place, such as the score or the weather, in a game whose settings say how far players see.</summary>
    [DataTip("All players know of it, wherever they are. For what has no place, such as the score or the weather, in a game whose settings say how far players see.")]
    public bool Everywhere;

    public override RunsOn RunsOn => RunsOn.Server;
}

/// <summary>A place where players come into the game. Each gets a copy of a prefab, which belongs to them. With several of these they take turns.</summary>
public sealed partial class PlayerStart : Behaviour
{
    /// <summary>The name of the prefab that a player gets. For a game online it needs an Online component.</summary>
    [DataTip("The name of the prefab that a player gets. For a game online it needs an Online component.")]
    public string Prefab = "Player";
}

/// <summary>
/// Sent to all players when it changes, for a field of a script on an <see cref="Online"/> object: health, a score, whether a door is
/// open. It is the server's to change; what a player's computer puts there is gone again with the next change.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class SharedAttribute : Attribute;

internal enum SceneRole
{
    /// <summary>A game for one: everything is here.</summary>
    Alone,
    Server,
    /// <summary>One of the players of a game that runs on a server.</summary>
    Player,
}

/// <summary>What connects a scene on a server with its players.</summary>
internal interface ISceneWire
{
    /// <summary>On the server: something new is in the scene, with all that hangs on it.</summary>
    void Came(SceneObject o);
    void TellServer(Behaviour from, string message);
    void TellEveryone(Behaviour from, string message);
}

/// <summary>The <see cref="SharedAttribute"/> fields of a component, in the shape that is written and read.</summary>
internal sealed class SharedState(Behaviour of) : DataAsset
{
    public override string DataTypeName => of.DataTypeName;
    public override void VisitData(IDataVisitor visitor) => of.VisitShared(visitor);
}
