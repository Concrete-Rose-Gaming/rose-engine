# Plugins

A plugin is a folder that brings something into more than one project: components, tools for the editor, pictures and models, prefabs. **Tools > Plugins** lists those of
the project.

## Adding one

Drop its folder or its zip file on the editor, or choose **Add from a folder** in the window. The editor says what it is and who made it, and copies it into the
project's `Plugins` folder. From then on:

- its components are in **Add component**, and its tools in the **Tools** menu,
- its prefabs, pictures and models are in **Content**, beside your own,
- what the game needs of it goes into the game that you export.

A newer version is added in the same way, and takes the place of the old one. That one goes to `Backups`, and so does a plugin that you remove.

**A plugin is a program.** Its scripts can do whatever you can do on your computer: read your files, delete them, send them away. The same is true of a whole project that
somebody gives you. Add only what comes from people you trust.

## Making one

**Tools > Plugins > New plugin** makes the folder, in the project you are in. That is where you work on it:

- `plugin.rose` says what it is called, its version, who made it, and what it is for. The editor shows that before it is added.
- `Scripts` has components, as in a project. Put them in a namespace of your own, such as `namespace Forest;`, so that they never have the name of a script that is already there.
- `Tools` has [tools for the editor](tools.md).
- `Content` has pictures, models, sounds and so on. Keep the `.meta` file beside each of them: it has the number by which scenes know it.
- `Prefabs` has prefabs. If the project has one of the same name, that one is used.

Leave out what you don't need. To give it to others, zip the folder, with a text that says what may be done with it.

A script finds content of a plugin by the plugin's folder: `"Forest/oak"`, where the project's own is `"Game/oak"`.

`engine` in `plugin.rose` is the version of Rose Engine that you made it with. An older editor refuses it; a newer one takes it, as it does with [projects](versions.md).
