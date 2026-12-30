# Rooms, private or open

Run the server with `--rooms` and, instead of one shared zone, each group of friends gets a room of its own:

```sh
./sandbox-server run --key server.key --rooms 20 --room-size 8      # up to 20 rooms of 8
Sandbox --connect <server>:7777 --token rose1.... --name Alice --create-room   # prints a code, say K7QF2
Sandbox --connect <server>:7777 --token rose1.... --name Bob --room K7QF2
```

The first player in leads the room and presses Enter to start. Friends can still join, or come back, with the same
code while the game runs; if the leader goes, the next player leads; the room closes when the last one leaves. Every
player still needs their own connect token: the code finds a room, it does not let anyone onto the server.

A room can also be open to everybody on the server. `--any-room` puts a player in the fullest open room that has space, or
makes one if there is none; `--open-room` makes one in any case. The leader can close a room to all but those with the code, open it
again, and remove somebody, who then can't come back to that room. In a game of your own, `LobbyClient` does all of this: `JoinAny`,
`Create` with a size of its own, `AskForRooms` for a list to choose from, `SetOpen` and `Remove`.
