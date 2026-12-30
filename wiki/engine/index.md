# The engine in C#

Rose Editor is one way to use Rose Engine. The other is to write a program: your own `Main`, your own classes, and the engine as a library. That is for
games that need what scenes don't give, such as a world with thousands of creatures and a hundred players on a server.

| | Rose Editor | The engine in C# |
| --- | --- | --- |
| You need | the download | the .NET 10 SDK and Git |
| A game is | scenes, components and scripts | a class that implements [`IGame`](xref:Rose.IGame) |
| It is given away as | the player program with your scripts in it | one native executable |
| Online | the **Online** component | entities, snapshots and messages of your own |

Start with [a first game in C#](first-game.md).

## The parts

| Assembly | What it is | Needs a window |
| --- | --- | --- |
| `Rose.Core` | Handles, time, math, file formats, tile maps and walking on them, data assets, logging | no |
| `Rose.Sim` | Entities and components, what goes over the network, pathfinding, the loop of a server | no |
| `Rose.Net` | Encrypted connections, snapshots, messages, input, rooms, signing in | no |
| `Rose.Server` | Runs a zone or many rooms, accounts, saved players, backups, the status page, bots | no |
| `Rose.Engine` | The window, the graphics card, assets, sprites, 3D, text, sound, input, the game loop | yes |
| `Rose.Tools` | The developer tools behind F1, in debug builds only | yes |
| `Rose.Scenes` | What Rose Editor makes: scenes, components, scripts, collisions, saved games | yes |
| `Rose.Lua` | Runs scripts written in [Lua](../../docs/lua.md) | yes |
| `Rose.Editing` | What [tools for the editor](../../docs/tools.md) are written against | yes |

They depend on each other one way only: `Core` ← `Sim` ← `Net` ← `Server`, and `Core` ← `Engine` ← `Scenes`. Keep your own rules in a project that refers to
`Rose.Sim` and not to `Rose.Engine`, and a server without a screen runs exactly the code that the game does.

## Ideas that run through all of it

- **Handles, not references.** What lives on the graphics card is reached through a [`Handle<T>`](xref:Rose.Handle`1), a number and its generation. One that is out of
  date is noticed, and does not show something else.
- **Nothing is looked up by reflection.** Source generators write the code that saves, sends and shows your types, so everything works in a native executable. That is
  why those types are `partial`.
- **2D is 3D with constraints.** There is one camera with a switch, `Orthographic`. +x is right, +y is up, +z goes into the screen.
- **The rules run in even steps.** `FixedUpdate` is always the same length, and drawing goes in between.

## Reading on

The code in these pages leaves out the `using` lines. The names are in `Rose` and the namespaces under it, which the [reference](../reference.md) lists.

- [Content and Forge](content.md): how pictures, models and sounds get into a game
- [Drawing](drawing.md): sprites, text, 3D, light
- [Input and sound](input-and-sound.md)
- [Data assets](data.md): numbers and settings in files
- [Entities](entities.md): a world of things
- [Networking](networking.md): the same world on many computers
- [Zones, maps and paths](zones.md): a server's rules, walls and finding the way
- [Developer tools](dev-tools.md)
- [In detail](details.md): how each part works, and its limits
- [Working on the engine itself](contributing.md)
