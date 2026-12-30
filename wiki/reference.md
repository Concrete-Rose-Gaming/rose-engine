# Reference

Every public class of the engine, made from its code. Search for a name at the top of the page, or start here.

## For scripts in Rose Editor

A script can use these without a `using`.

| Look at | For |
| --- | --- |
| [`Behaviour`](xref:Rose.Scenes.Behaviour) | What your script is made from: when it runs, and what it can reach |
| [`SceneObject`](xref:Rose.Scenes.SceneObject) | Place, turn, size, moving, parents, other components |
| [`Scene`](xref:Rose.Scenes.Scene) | Finding, spawning, looking along a line, menus, saving, other scenes, going online |
| [`Input`](xref:Rose.Input) and [`Audio`](xref:Rose.Audio) | Keys, mouse, gamepads, sounds, music |
| [`Progress`](xref:Rose.Scenes.Progress) and [`Player`](xref:Rose.Scenes.Player) | What is remembered, and who plays |
| [`DebugView`](xref:Rose.Scenes.DebugView) and [`Log`](xref:Rose.Log) | Seeing what a script thinks |
| [`Renderer`](xref:Rose.Render.Renderer) | Drawing something yourself |

The components are in [`Rose.Scenes`](xref:Rose.Scenes) too. [Every component](../docs/components.md) lists them with their settings, in the words of the Inspector.

Each component and class for scripts has a sample under **Examples** on its page. [Scripting by example](scripting/index.md) goes by what you want to do.

For [tools in the editor](../docs/tools.md): [`EditorTool`](xref:Rose.Editing.EditorTool), [`IEditor`](xref:Rose.Editing.IEditor) and [`ISceneView`](xref:Rose.Editing.ISceneView).

## For games in C#

| Namespace | What is in it |
| --- | --- |
| [`Rose`](xref:Rose) | The game loop, input, sound, time, handles, logging |
| [`Rose.Render`](xref:Rose.Render) | Sprites, text, meshes, models, light, cameras |
| [`Rose.Assets`](xref:Rose.Assets) and [`Rose.Data`](xref:Rose.Data) | Loading content, and data assets |
| [`Rose.Sim`](xref:Rose.Sim) | Entities, components, and what is sent of them |
| [`Rose.Net`](xref:Rose.Net) and [`Rose.Server`](xref:Rose.Server) | Connections, messages, rooms, accounts, servers |
| [`Rose.Maps`](xref:Rose.Maps) | Tile maps, walking and finding the way |
| [`Rose.Animation`](xref:Rose.Animation) and [`Rose.Geometry`](xref:Rose.Geometry) | Poses of models, and building meshes |
| [`Rose.Formats`](xref:Rose.Formats) and [`Rose.Serialization`](xref:Rose.Serialization) | Files made by Forge, and packing bits |
| [`Rose.Gpu`](xref:Rose.Gpu) and [`Rose.Platform`](xref:Rose.Platform) | The graphics card and the window |
| [`Rose.Multiplayer`](xref:Rose.Multiplayer) | Scenes from Rose Editor, played online |
| [`Rose.Tools`](xref:Rose.Tools) | The developer tools behind F1 |
