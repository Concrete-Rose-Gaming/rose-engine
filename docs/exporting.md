# Giving your game to people

**File > Export game** asks for a folder and puts the finished game in it, with an executable of its own. The player installs nothing. Zip the folder and
send it, or put it on a site such as itch.io.

- The game runs on the system that the editor runs on. For a Windows game, export with the editor for Windows, and so on.
- **Project > Settings** has its name, the size of its window, and the scene that it begins with.
- The scenes, scripts and content are packed for the game. The files of your project are not in it.

A game that is played online also needs a [server](online.md): **File > Export server**.

## Keeping your work safe

A project is an ordinary folder: `project.rose`, `Content`, `Scenes`, `Prefabs`, `Scripts`, and `Tools` and `Plugins` if there are any. Copy it to keep it, or put it in Git, for which it is
suited: scenes are text files. The `.rose` folder in it is only a cache, with the games you saved while testing, and can stay out.
