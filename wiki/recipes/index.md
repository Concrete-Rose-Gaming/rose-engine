# Script recipes

Small scripts for things that many games need. Each is whole, and is there in C# and in Lua: choose with the tabs above it. Choose
**Project > New script** in Rose Editor, give it the name after `class` or `local`, paste the script in, and add it to an object with
**+ Add component**. What can be set is in the Inspector.

They are made to be changed. [Scripting by example](../scripting/index.md) has smaller samples to begin with. [Scripts](../../docs/scripts.md) explains how a script works, and every class and method in them is in the
[reference](xref:Rose.Scenes.Behaviour).

| You want | Look in |
| --- | --- |
| Health, spikes, a potion, shooting, a dash | [Health and fighting](fighting.md) |
| Somebody who chases, keeps a distance, or comes in waves | [Enemies](enemies.md) |
| Keys and doors, switches, checkpoints, teleporters, falling platforms | [Levels](levels.md) |
| A countdown, a health bar, letters that appear one by one, numbers that float up | [On the screen](screen.md) |
| A camera that shakes, a flash, things that fade | [Making it feel good](feel.md) |

## What they expect

- Two objects meet only if both have a **Collider**. Take the tick off **Solid** for what is to be walked into, such as a potion.
- Numbers suit a 2D scene, where a unit is about a pixel. In 3D a unit is about a big step, so divide distances and speeds by about 50.
- Scripts that name others, such as `Health`, need that script in the project as well, best in the same language.
