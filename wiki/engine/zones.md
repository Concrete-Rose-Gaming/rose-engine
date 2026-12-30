# Zones, maps and paths

A zone is one piece of the world with its players: the rules, a map, and what lives there. [Networking](networking.md) shows the smallest one.

## What the rules can add

`IZoneRules` is the least that a zone needs. Implement these beside it for more:

| Interface | What for |
| --- | --- |
| [`ILimitsSight`](xref:Rose.Server.ILimitsSight) | Players are sent only what is near them. A full zone then fits a home connection, and a cheat has nothing to reveal. |
| [`IRemembersPlayers<TSave>`](xref:Rose.Server.IRemembersPlayers`1) | What a player keeps between visits, in a [data asset](data.md) class of your own. The server saves it every 30 seconds, when they leave and when it stops. |

For a trade, `IPlayerSaves.SaveNow(a, b)` saves two players as one: after a crash both have it, or neither.

`ZoneServer` runs one zone for everybody. `LobbyServer` runs a copy for each [room](../servers/rooms.md), with the same rules and nothing shared between
them. All rooms take turns on one thread, so the number of rooms times the cost of one has to fit into a tick.

## A map

Zones are square tiles on up to 16 floors above each other. Draw them in [LDtk](https://ldtk.io), which is free, with one level for each zone.

1. Add IntGrid layers called `Floor0`, `Floor1` and so on, from the bottom up.
2. Name the values `Ground`, `Wall`, `StairsNorth`, `StairsEast`, `StairsSouth` and `StairsWest`, the way they climb. What is not painted is empty.
3. Paint stairs on the lower floor, and leave the tile above them empty.

A bridge is a deck on `Floor1`, with ground under it on `Floor0`. Floors join only at stairs. [Forge](content.md) refuses stairs that lead nowhere. If a file has several
levels, write `level = Name` into its `.meta`.

```csharp
public static class Maps
{
    // On a server too: it needs no window.
    public static TileMap Read(string path) => new(MapFile.Read(File.ReadAllBytes(path)));

    // Players with other walls than the server's are then refused.
    public static ReplicationSchema Check(ReplicationSchema schema, TileMap map) => schema.RequireContent(map.ContentHash);
}
```

## Walking

`MapMover.Move` stops a square body at walls and ledges, slides it along them, and takes it up and down stairs. It gives the same result to the last bit on the server
and with the player, so a player's game can walk ahead.

```csharp
public static class Walk
{
    public static MapPosition Step(TileMap map, MapPosition at, Vector2 way, float seconds) =>
        MapMover.Move(map, at, way * 200 * seconds, radius: 12);
}
```

A [`MapPosition`](xref:Rose.Maps.MapPosition) is a place and a floor. The radius is at least 1, and a little less than half a tile.

## Finding the way

One [`PathService`](xref:Rose.Maps.PathService) serves a whole zone. Ask, wait until it is found, and walk:

```csharp
public sealed class Creature(PathService paths)
{
    private PathRequest? _path;
    private PathWalker _walker;
    public MapPosition At;

    public void GoTo(MapPosition there) => (_path, _walker) = (paths.Request(At, there, radius: 12), default);

    // Each tick, and once for all creatures: paths.Tick()
    public void Tick(float seconds)
    {
        if (_path is not { HasPath: true }) return; // still searching, or there is no way
        if (_walker.Walk(paths.Map, _path, ref At, distance: 130 * seconds) != WalkResult.Walking) _path = null;
    }
}
```

All searches together look at no more than 4,000 tiles in a tick (`TilesPerTick`), and go on in the next one, so a hundred creatures that ask at once don't make the
server stumble. Whether two places are joined at all is known without a search.

A map doesn't change once it is loaded, and creatures don't yet go around each other.
