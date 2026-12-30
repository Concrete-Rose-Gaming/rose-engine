# Content and Forge

Forge turns the files that you make, such as PNG, glTF and WAV, into files that load quickly, and says at once if one is broken. Rose Editor runs it by itself. For a game in
C# you run it:

```sh
dotnet run --project engine/tools/Forge -- build \
  --content Engine=engine/src/Rose.Engine/Content --content Game=Content \
  --out Built --codegen Assets.g.cs --codegen-mount Game --namespace MyGame --budget-mb 200
```

- `--content Name=folder` adds a folder. Its files are called `Name/path/file`, without the ending.
- `--codegen` writes the names of all assets as C#: `Assets.Creatures.Rosebud` is an [`AssetId`](xref:Rose.AssetId), checked when you compile.
- `--budget-mb` makes the build fail when the content grows past that.

Only what changed is done again.

## .meta files

Beside each file Forge puts a `.meta` with a number that never changes, and settings. **Commit them.** Games know an asset by that number, so you can rename and
move files, as long as the `.meta` goes along.

```ini
guid = e0a5aeb636cb4821b570ce49ab6772c3
atlas = creatures
```

## What it reads

| Files | Become | Load with |
| --- | --- | --- |
| `.png` | a picture | `LoadTexture` |
| `.png` with `atlas` or `frame_width`, `.aseprite`, `.ase` | a sprite | `LoadSprite` |
| `.glb`, `.gltf` | a model | `Renderer.Models.Load` |
| `.wav`, `.ogg`, `.mp3`, `.flac` | a sound | `Audio.Play` |
| `.ttf`, `.otf` | a font | `TextStyle.Font` |
| `.ldtk` | a [zone map](zones.md) | `LoadMap` |
| `.asset` | a [data asset](data.md) | `Data.Load` |
| `.vert.hlsl`, `.frag.hlsl` | a shader | `LoadShader` |

## Sprites and atlases

An Aseprite file comes in the way Aseprite would export it: visible layers, blend modes and linked cels. Its tags become animations. The pivot is a slice called
`pivot`, or `pivot = x, y` in the `.meta`.

A PNG becomes a sprite when its `.meta` has `frame_width` or `frame_height` for a strip of frames, with `frame_ms` for how long each lasts.

Sprites with the same `atlas = creatures` are packed together into pages of up to `atlas_size` pixels (2048 if you don't say). A hundred
kinds of creatures are then drawn in a handful of calls.

## Models

Forge reads meshes, vertex colours, whole materials with their pictures (PNG and JPEG), cut-outs, skins of up to 256 bones with 4 to a
vertex, and clips. A mesh whose node ends in `_lod1` or `_lod2` is a simpler version for further away.

- `scale = 0.01` is for a model made in centimetres. `clips = false` leaves the animations out.
- glTF is right-handed and the engine left-handed. Forge mirrors x, so a model that faces +z in its file faces +z in the game.
- **Not read:** morph targets, Draco and meshopt compression, KTX2 pictures, a second set of UVs.
