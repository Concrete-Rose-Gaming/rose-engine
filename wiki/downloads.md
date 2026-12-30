# Get Rose Engine

Download it from the [Releases page](https://github.com/Concrete-Rose-Gaming/rose-engine/releases). Take the newest numbered version. **Latest build** has what was added since, and changes often.

| File | For |
| --- | --- |
| `RoseEngine-Windows.zip` | Windows 10 or 11, 64-bit |
| `RoseEngine-Linux.tar.gz` | 64-bit PCs with Linux Mint 22, Ubuntu 24.04, Debian 13, Fedora 39 or newer, and Vulkan |
| `RoseEngine-Mac.zip` | macOS 14 or newer. The editor needs an Apple chip. It is not built with every version |

1. Unpack all of it, and keep the folder together.
2. Start `RoseEditor`. Nothing else has to be installed, .NET included.
3. Choose **New project**, pick a starter, and press **Play**.

Then make [your first 2D game](../docs/first-2d-game.md).

## The first start gives a warning

The programs are not signed with a paid certificate, so the system asks once.

- **Windows:** choose **More info**, then **Run anyway**.
- **Mac:** open it once and close the message. Then choose **System Settings > Privacy & Security > Open Anyway**.
- **Linux:** if it does not start by a double-click, run `./RoseEditor` in a terminal in that folder, and read what it says.

## What else is in the folder

- `Sandbox` is the online sample, and `sandbox-server` is [its server](servers/index.md).
- `ModelViewer` shows glTF models.

To write a game in C# without the editor, you don't need the download: see [the engine in C#](engine/index.md).
