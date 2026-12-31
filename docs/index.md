# Rose Editor

Rose Editor makes small 2D and 3D games. You put objects in a scene, give them components that say what they do, and write a script
in C# or Lua for what no component does. Nothing else has to be installed.

New here? Start with [Your first 2D game](first-2d-game.md). It takes about half an hour and needs no pictures or experience.

## The window

- **Objects**, on the left, lists everything in the scene.
- **The scene**, in the middle, is where you place things. What the game's camera sees is what you get when you press **Play**.
- The **Inspector**, on the right, shows what is selected, and changes it. Point at a name there to read what it is for, and what scripts
  call it: **Jump Height** is `JumpHeight` in a script, and in this help.
- **Content**, below, has the project's scenes, pictures, models, sounds, materials, prefabs and scripts. Drag things from there into the scene.
- Beside it are **Animation**, **Console** for messages and errors, and **Speed**.

**Code**, at the top, gives the whole window to your scripts, and **Scene** brings the panels back. F2 does the same.

Drag the tab of a panel to put it elsewhere. **View > Reset panels** puts them all back.

## Tutorials

- [Your first 2D game](first-2d-game.md): platforms, coins, a score, a pause menu, and a game to give to a friend.
- [Your first 3D game](first-3d-game.md): a small island with ramps, crates and a door that opens.
- [A whole game to take apart](adventure.md): a small 3D adventure that comes with the editor.

## Guides

- [Objects, parents and prefabs](objects.md)
- [Scripts](scripts.md)
- [Scripts in Lua](lua.md)
- [Colliders and physics](collision.md)
- [Keys, mouse and gamepads](controls.md)
- [Text, buttons and menus](text-and-menus.md)
- [Sound and music](sound.md)
- [Materials, daylight and fog](materials.md)
- [Walking and jumping](moving.md)
- [Cameras](cameras.md)
- [Shaders of your own](shaders.md)
- [Particles](particles.md)
- [Animation](animation.md)
- [Saved games](saving.md)
- [Games online](online.md)
- [Finding out what is wrong](debugging.md)
- [Giving your game to people](exporting.md)
- [Tools of your own](tools.md) for the editor
- [Plugins](plugins.md)

## To look things up

- [Every component](components.md)
- [Keys of the editor](keys.md)
- [Versions, and projects from older ones](versions.md)

## What is not there yet

Painting tile maps (the free LDtk does that), and 3D models that collide by their own shape. Arabic, Hindi and other writing whose letters join or run from right to left is not laid out properly.
