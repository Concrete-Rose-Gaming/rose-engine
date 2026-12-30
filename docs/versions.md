# Versions

**Help**, at the bottom, says which Rose Engine this is, such as 0.4.0. Tell it when you report a problem.

## A project from an older version

Open it. It works as it did: scenes, prefabs, data and the player's saved games are read in the way they were written then. The first time, the
editor puts a copy of the scenes, prefabs and scripts as they were into the project's `Backups` folder, and says so in the **Console**. If something
is not as you want it, go on with the older version from that copy.

A project that was opened with a newer version does not open in an older one, because the older one would drop what it doesn't know.

## What the numbers say

- The **last** one, as in 0.4.**1**: repairs. Nothing in your project has to change, and projects go both ways between them.
- The **middle** one, as in 0.**5**.0: new things. Scripts may need a change here and there, because names in the engine can still improve until 1.0.
  The **Console** says in which file and line.
- The **first** one, from **1**.0 on: only this one changes when scripts that worked could stop working.

What is new in each is in `CHANGELOG.md` of the engine's own files.

## Games you have given to people

An exported game has its engine inside it, and never changes by itself. When you export it again with a newer version, players keep their saved games.
For a game [online](online.md), export the server again too, with the same version.

## When you rename things yourself

Your own scripts have older versions too: scenes and saved games that were made before you renamed a field. Say what it was called, and they keep what
they have. See [Scripts](scripts.md).
