# Plan for saving and loading a game

Nothing here is built yet. It covers the Project 4X-2 campaign: one file holds one game, written and read by
`games/CaravanWars.Sim`, so the tests and a headless server can do it too.

## The idea

Save the state, not the orders. Replaying orders would give the same game, but takes longer the longer the game
has run, and any change to a rule would turn an old save into a different game.

Loading builds the campaign from the map files as a new game does, then overwrites everything that changes during play.
The land, the roads and the zones' names and places are never saved: they come from the map files.

## What to save

`Campaign.Digest.cs` lists nearly all of it. New state goes there first, so the list does not go stale.

| What | Fields |
| --- | --- |
| Clock | `_steps`, `_owed` (the part of a step still due), `_nextArmy`, `ComputerPlays`, the player's faction |
| Factions | those that rose since the start, with all of their record, in place, `_risings`; stock, levy, creed, grief, `Aim`, `Held`, capital, starving; opinions; each relation; offers on the table |
| Counties | owner, influence, envoy days, buildings, restored sites, road, project, recruiting, capture, `Pressing` |
| People | `Folk`, `Savings`, `Lives`, `Life`, `Unmet`, `Lacks`, `Left`, `Arrived`, `LeftFor` |
| Cultures | `Mix` and `Moods` by culture id, `Happiness`, `Grudge`, `Relief`, `Drafted`, `Anger`, `QuietUntil`, `Risings`, `Ruled`, `SelfRule`; the mix of each group of migrants |
| Markets | `Price`, `Store`, `In`, `Out` (they decide tomorrow's traders), `Made`, `Wanted`, `Got` and `Jobs` (shown on screen) |
| Trade routes | `Flow` (tomorrow's grows from today's), `Capacity`, `Blocked` |
| Zones | owner, watch, `DaysAlone` |
| Armies | all of `Army`, in list order, because the order decides who acts first |
| Migrants | all of `Migrants`, in list order |
| Log | day, text, who it is about, major |
| Battles | see below |

Not saved: `_margins` (worked out before it is used), the camera, the map mode and the speed.

## Names for things

- Counties by FIPS code, never by index: adding a state shifts the indices.
- Cultures by id. Dropping one from the file then needs a line in the loader.
- Factions by id, as `tennessee.factions` promises.
- Sites and zones by name within their county. Renaming one in the map files then needs a line in the loader.
- Buildings, units, stances and other enums as a number each. New kinds go at the end of the enum, never in the middle.
- Armies by `Id`.

If the file names something the map does not have, loading stops and says which, as the map files do. A county the
file does not mention (a state added since) starts as it would in a new game.

## The format

Hand-written binary with `BinaryWriter`, like the engine's asset files; no reflection, so it works under Native AOT.

1. The letters `RCWS`, a format version, the name of the map, the day and the player's faction. Enough for a list of saves
   without reading the rest.
2. The tables above, in that order, each starting with its count.
3. A checksum, so a file cut short is refused instead of half loaded.

The version goes up with every change to the layout. The loader reads the current one and may keep code for older
ones once players have saves worth keeping; before that it refuses them with a clear message.
Write to a temporary file and rename it, so a crash cannot destroy the last good save.

The code is one file, `Campaign.Save.cs`, with `Save(Stream)` and a static `Load(Stream)`. Writing and reading a thing sit
next to each other, so a field added to one is hard to forget in the other.

## Battles under way

Battles cannot be ruled out by only saving in peace: in long computer games there was more than one at once about a third
of the time. There are three ways:

| Way | For | Against |
| --- | --- | --- |
| No saving during a battle | no work | there is nearly always one somewhere |
| Save who fights and the plans, and start the fight again | short, and survives changes to the battle rules | reloading heals morale and calls back those who ran, and the game after loading is not the game before |
| Save every squad | an exact copy | some 25 fields a squad, and changes whenever the battle rules do |

**Recommendation: save every squad.** Only then can the test below compare whole games, and nobody gains by reloading.
The field itself (woods, ruins, streets, houses, lanes) is not saved: `MakeField` builds the same one again from the
county, the zone, the direction of the attack and whether there is a fort. Building in the county is closed during a
battle, so that cannot change halfway. The zone's number and `From` must be saved exactly for this.

Since squads became individuals, each soldier counts too: id, position, facing, post and whether it is dead. Ways and aims are
worked out again. To save besides the squads: both sides and their armies in order, the start day and men, the town watch (an army that is not in
the campaign's list), what each army was last known to have (`Known`), the plans, resolves, automatic reserves, the clock,
who fell back, and the private `_nextId`, `_startPower`, `_startCount` and `_nextReserve`. A squad's `Target` is
worked out every step, but keep it as the squad's id, because the plan of the others looks at it. Houses are kept by their number.

A change to how fields are built (the city blocks, for one) moves the houses under old squads. Such a change
raises a second number, the field version. A save with an older one restarts its battles as in the second way,
and keeps everything else. That keeps the cheap way as a fallback and not as the rule.

Do this part last, when the city battles have settled.

## How it is tested

1. **The same game goes on.** Play 60 days with the computer, save, load, and compare `Digest()` line by line. Then advance
   both games 60 more days and compare again. The second half finds the fields that were forgotten: they show up as
   drift. Do it for several days, including one with a battle being planned and one with a battle being fought.
2. **Saving twice gives the same bytes**: save, load, save.
3. **Bad files are refused** with a message: cut short, wrong letters, a newer version, a county that is not on the map.
4. **An old save still opens**: from the first release on, keep one small save file of each version in the tests.

## Order of work

1. Clock, factions, counties, people, markets, routes and zones, with test 1 on a game without armies at war. (a day)
2. Armies, migrants, offers and the log, and refuse to save while a battle runs. (half a day)
3. Battles, as above. (a day, after the city battles are done)
4. Buttons and an autosave every ten days: the game's side, nothing in the rules. (half a day)
