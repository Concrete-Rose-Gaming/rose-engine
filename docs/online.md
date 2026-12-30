# Games online

A game can run on a server, where many play in it together. You write no network code: you say which objects everybody sees the same, and the rest
of your scripts stay as they are.

The quickest look at it: make a new project from the **Online starter**, choose **2 players** beside **Play**, and press **Play**.

## How it works

The scene runs on the server. It decides what happens there: who touched the coin first, whether the door is open. Every player's computer has the scene
too, and shows what the server says.

- An object with an **Online** component is the server's. Its scripts run there, and all players see the same one: players, monsters, coins, doors.
- An object without it is each player's own: walls, the camera, menus, scores on the screen. Its scripts run on every player's computer, and not on
  the server. Its colliders are in the way everywhere.

## Players

1. Make an object that a player is to play with. Give it a **Player Control** and an **Online** component, make a prefab of it, and delete it from
   the scene.
2. Put a **Player Start** where players come in, and write the prefab's name in it. Put down several, and they take turns.
3. Write the prefab's name in the camera's **Follow**. Each camera follows the player whose screen it is on.

It works for one player as well, without a server, so you can build and try most of a game alone.

In a script on the prefab, `Player` is who it belongs to, with a `Name`, and `Input` is what that player presses. `Scene.Players` has everybody, and
`Scene.Me` is the one at this computer.

## What all players should know

The place, the turn and the size of an Online object are sent by themselves, and so are the fields of the engine's own components on it: when a script on the
server changes the text of a **Label**, everybody reads it. For a field of your own, write `[Shared]`:

```csharp
public partial class Door : Behaviour
{
    [Shared] public bool Open;

    // On the server.
    public override void OnTouch(SceneObject other)
    {
        if (Open || other.Player is not { } player) return;
        Open = true;
        Object.Get<BoxCollider>()!.Solid = false;
        TellEveryone($"{player.Name} opened the door");
    }

    // With every player.
    public override void OnTold(string message) => Log.Info(message);
}
```

- `[Shared]` is for what lasts. Who comes in later gets it too.
- `TellEveryone` and `OnTold` are for what is over at once: a bang, a hit. Play sounds there, because a server has no speakers.
- What the server spawns from a prefab with `Scene.Spawn("Rat", place)` appears for all players, and is gone for all when it is destroyed.

## What a player wants

The controls reach the server by themselves. For anything else, a script asks:

```csharp
public partial class Shop : Behaviour
{
    // With the player who pressed the button on this object.
    public override void OnPress() => TellServer("buy sword");

    // On the server.
    public override void OnAsked(Player player, string message)
    {
        if (message != "buy sword") return;
        var gold = player.Progress.Get("gold", 0);
        if (gold < 10) return;
        player.Progress.Set("gold", gold - 10);
        player.Progress.Set("sword", true);
    }
}
```

Somebody who cheats can send any message at any time. So the server checks everything: is there enough gold, is the player near the shop?

`player.Progress` is what a player keeps. The server saves it, and it is there again when they come back on another day. Players don't see it: put what
they should see in a `[Shared]` field or a text.

## Where a script runs

Scripts on an Online object run on the server. Say otherwise with `RunsOn`:

```csharp
public partial class Wobble : Behaviour
{
    // Only to look at, so it runs with every player.
    public override RunsOn RunsOn => RunsOn.Players;

    public override void Update(float seconds) => Object.Rotation.Z = MathF.Sin((float)Scene.Seconds * 5) * 4;
}
```

**Player Control** runs in both places, on the server and with the player whose character it is: `RunsOn.ServerAndOwner`. So a step or a jump shows at once,
and the server still has the last word. A script of your own that moves a character can do the same, if it goes only by `Input`, its own fields and what is in
the way.

## Big scenes

In a small scene everybody is told of everything. In a big one that is too much for a connection, and lets cheats look through walls. **Project > Settings >
Players see** says how far from their character players get to know of things. Make it reach a little past the edges of the screen.

What is further away is not in the player's scene, so `Scene.All<Rat>()` in a script there finds only the near ones, and `player.Object` is null for
somebody who is far away. On the server everything is there. Tick **Everywhere** on the **Online** component for what has no place, such as the score
or the weather. What is on the screen, such as a chat, reaches everybody by itself.

## Trying it out

- Beside **Play**, choose how many play. A server starts, and a window opens for each of the others. They all go into the open scene, if it has a
  **Player Start**.
- What the server and the other players log is in the Console too, with their name before it.
- With one player, the game starts as it does for people who have it. When it goes online, that is to a server on your computer.

## Going online

A button whose **Does** is **Go Online** connects to the game's server; **Go Offline** leaves it. In **Project > Settings**, **First scene** is what the game
begins in, such as a title with that button, and **Server's scene** is where players then come to.

While that takes a moment, and when it does not work, the button says so.

A player needs no password: the first time they get an account by themselves, and their computer remembers it. To let them choose a name, put a **Text Box** on
the screen whose **Holds** is **Player Name**. With a second one that holds a **Password**, they can come back from another computer too.

A script can do the same with `Scene.GoOnline(name, password)`, and read `Scene.Connection` and `Scene.ConnectionProblem`.

## Rooms

By itself a server is one world where everybody meets. For a game that a few play together, set **Project > Settings > Players in a room**. Each room is
then a game of its own on the server, which begins when somebody comes in and ends when the last one leaves.

- **Go Online** finds a room that has space, with whoever is there.
- **Make Room** makes a new one for friends. They need its code: write `{Room}` in a **Screen Text**, and it shows there.
- **Join Room** goes to the room whose code is in the **Text Box** that holds a **Room Code**.

## Your own server

1. **File > Export server** makes a folder with the server in it. Copy it to a computer that stays on, and start **Server** there.
2. It says its address, which ends with `:7777#` and a code. Put that into **Project > Settings > Server**, with the name or number that the computer has
   on the internet in front of it, such as `play.example.com:7777#...`. For players in your own house, its number in the house will do.
3. Open port 7777 in its firewall, and in the router if it is at home, for both TCP and UDP.
4. **File > Export game**, and give that to people.

Export the server again after you change the game, into the same folder: players keep what they have. The game and the server have to be made from the same
scenes and scripts, or players are told that they have another version.

The server runs on the kind of system that the editor runs on. To make one for Linux on Windows, export it with the editor for Linux, or take
`RosePlayer` from `Built/Editor/Player` of the Linux download, call it `Server`, and put it beside the `Game` folder of the server that you exported.

`Server help` lists what else it can do: ban somebody, give them a new password, put back a backup. It makes one every day, in `Backups`.

## What to know

- A saved game is for one player. Online, `Player.Progress` takes its place.
- Menus don't stop the game online.
- When the server goes to another scene with `Scene.Load`, everybody goes along.
- Things with a **Body** are pushed and fall on the server. Players see the result.
