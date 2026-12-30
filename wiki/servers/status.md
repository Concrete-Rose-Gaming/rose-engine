# How the server is doing

```sh
./sandbox-server run --key server.key --status 7780
```

and <http://localhost:7780> on the same machine shows, second by second, who is on, in which room and with what connection, how
long the ticks take, the traffic, players still to be saved, and errors, with lines for the last ten minutes. It says at the top
if something needs a look. The page only shows: nothing on the server can be changed through it.

It has no password, so only the server's own machine can open it. From another, go through SSH, and open the same address there:

```sh
ssh -L 7780:localhost:7780 pi@raspberrypi.local
```

A server installed with the service script has the page on already. `/status.json` is the same for a program, and `/metrics` is
for Prometheus. `--status ADDRESS:PORT` opens it to whoever reaches that address, for a network where you trust everybody.

![The status page: players, rooms, memory and errors, three graphs, and a list of who is on](../images/server-status.webp)

## How many players it holds

Fill a running server with bots, players that are not there, and see:

```sh
./sandbox-server bots --key server.key --connect <server>:7777 --count 100 --seconds 30
```

It says whether all of them got in and stayed, whether the server kept its rate for each, the traffic per player and the
round trip, and ends with GOOD or NOT GOOD (and a matching exit code). Run it on another machine than the server, or both slow
each other down; the server's own log and its status page say how long its ticks take, of the 50 ms there are. `--net-loss` and `--net-delay` make
the bots' connections bad ones. On a server with `--rooms` they fill room after room. In a game of your own, `Bots.Run` takes what
your bots do each tick.
