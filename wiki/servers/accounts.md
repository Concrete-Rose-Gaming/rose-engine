# Accounts and backups

Run the server with `--accounts` and a folder to keep them in, and players make an account with a name and a password
instead of being sent tokens:

```sh
./sandbox-server run --key server.key --port 7777 --accounts accounts   # prints the address for the game, with its code
Sandbox --connect <server>:7777#0A1B2C3D4E5F6G7H8J9K0M1N2P --new-account Eddie   # the first time; asks for a password
Sandbox --connect <server>:7777#0A1B2C3D4E5F6G7H8J9K0M1N2P --sign-in Eddie       # after that
```

Signing in uses **TCP** with the same port number as the game's UDP, so let both through (most routers have a "both"
choice). What each player has is kept in the same folder: it is all there is, so see [Backups](#backups). The code after `#` is how a client knows that it talks to the right server and nobody in between: keep
`accounts/login.pfx`, or the code changes. `--new-accounts no` stops new ones. An account plays from one place at a time.

These work while the server runs:

```sh
./sandbox-server accounts --accounts accounts                                  # list them
./sandbox-server accounts --accounts accounts --ban NAME --reason "..."        # and --unban NAME
./sandbox-server accounts --accounts accounts --new-password NAME              # for someone who forgot theirs: prints a new one
./sandbox-server accounts --accounts accounts --delete NAME
```

With the service script it is `sudo rose-server accounts on`, and then `rose-server accounts` with the same options.
A game of your own puts the address in the client and calls `LoginClient` from its sign-in screen; each answer holds the
token for `NetClient.Connect`, a sentence for the player if it did not work, and a `Session` to keep on the player's
machine, which signs in the next time without a password.

## Backups

`run --accounts accounts --backups backups` copies the accounts and what players have to a file a day, and keeps the last 14.
Each holds everything as it was at one moment. A machine can break, so keep one somewhere else now and then:

```sh
./sandbox-server backup --accounts accounts --backups backups        # one now, while the server runs; prints its name
./sandbox-server restore --accounts accounts --from rose-2026-12-30-041314.zip   # into a folder with no accounts in it
```

With the service script the daily ones are on as soon as accounts are. `rose-server backup` puts one in the folder you are in, and
`sudo rose-server restore FILE` brings one back, also on a new machine; the accounts that were there are set aside. If a
new build does not start, `install` puts the one before it back.
