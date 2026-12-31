# What is new in Rose Engine

What the numbers mean is in [docs/versions.md](docs/versions.md).

## Not in a numbered version yet

- **Code has the whole window:** **Code**, at the top, or F2, puts scripts in place of the scene, with the project's files, tabs, line numbers, colours,
  finding, and errors behind the lines they are about. F11 leaves only the code. New lines keep their place in a block, and Escape no longer throws away
  what was typed.
- **A new look for Rose Editor:** clearer panels, icons for objects and components, names on the left of their fields in the Inspector, a Content panel
  with cards, filters and search, a list of components to search, and short messages when something is saved or exported.
- **Fewer ways for the editor to end by itself:** making a panel very small, or a % in an error message, can't do it any more, and a fault in one panel
  leaves the others as they are. **Don't save** now really goes back to the saved scripts.
- **Code and materials that were not saved survive a crash** of the editor too, like scenes. The next time the project opens, they are offered.
- **Scripts in Lua:** a script can be written in Lua as well as in C#, and a game can have both. Fields show in the Inspector, and saved games, online
  play, exported games and servers work the same. The guide is [docs/lua.md](docs/lua.md).
- **Visual Studio Code and Visual Studio know the engine:** point at a method, field or class of the engine in a script to read what it does, what it needs
  and what it changes. **Project > Open in a code editor** opens the whole project there. Older projects get what it takes when they are opened.
- **Everything that scripts can use has a description,** and so does each parameter.
- **What ended the editor or a game no longer does:** a graphics driver that refuses a frame while the window changes its size, a script that fails while
  it is made, a scene file with too few numbers, a button that a script removes while it is pressed, and bodies with impossible numbers.
- **Players without a password stay who they are** on a server, however long they were away. Before, they were somebody new after 30 days. This needs
  both a new server and a newly exported game. Whoever can't be signed in again hears so, and does not lose their place without a word.
- **One player can no longer spoil a game online for all others:** by making rooms over and over (a server allows six a minute for each account), by
  opening connections without coming in, or with a message that a script can't read. Such a script goes on, and only the message is dropped.
- **A server that stops saves everybody it can,** also when something goes wrong with one of them. A deleted account no longer comes back when its
  player was still on the server.
- **An export that fails** leaves the last one as it was. One broken scene no longer keeps the project's other scenes shut.

## 0.4.0

The first version with a number of its own. What went into it since the first Rose Editor:

- **Scenes:** objects that hang on others, prefabs, a physics engine, animation, menus with buttons, sliders and text boxes, controls that the
  player can change, sound and music, particles, saved games.
- **The editor:** undo for everything, a script editor with colours, a material editor, a panel with the speed of the game, and a guide on F1.
- **3D:** realistic light and materials, shadows, evenings, nights and fog, glow, see-through materials, several cameras, shaders of your own.
- **Online:** games made in Rose Editor can be played on a server, with rooms, names, chat and saved players. For games written in code: accounts,
  open rooms, daily backups, a status page, and bots to try how many players a server holds.
- **Tools and plugins:** scripts that work in the editor, with windows, checks before an export, and lines over the scene; and folders of components,
  tools, content and prefabs to use in several projects.
- **The Last Lantern,** a small 3D adventure to play and take apart, in the New project window.
- **Projects** say which version they were last opened with. Older ones still open, and a copy of how they were is kept first.
- **Renaming:** `[DataWas("Old")]` on a field or a script keeps what scenes and saved games have under the old name.
- **Faster:** things that walk among many walls, scenes with thousands of scripts, and saving big scenes.
- **When something breaks,** a game, a server and the editor leave a report and a log on that computer. Changes that were not saved survive a crash
  of the editor.
