# Working on the engine itself

```sh
git clone https://github.com/Concrete-Rose-Gaming/rose-engine
cd rose-engine
scripts/run-editor.sh             # build and open Rose Editor
scripts/run-sandbox.sh            # the online sample, with a server inside
dotnet test tests/Rose.Tests      # all tests
```

You need the .NET 10 SDK and a graphics card with Vulkan, Direct3D 12 or Metal. For native executables you also need `clang`, and on Ubuntu `dotnet-sdk-aot-10.0`. The content
scripts are checked on Linux only. The [README](https://github.com/Concrete-Rose-Gaming/rose-engine#readme) lists every script and option.

## Where to find what

| Folder | What is in it |
| --- | --- |
| `src` | The engine, one folder for each of [its parts](index.md), and Rose Editor |
| `tools/Forge` | The [content pipeline](content.md) |
| `tools/Rose.Generators` | The source generators behind `[Replicated]`, `[DataAsset]` and components |
| `games/Sandbox` | The online sample: rules, server and game. `games/ModelViewer` shows glTF models |
| `tests/Rose.Tests` | Tests. They need no graphics card |
| `docs` | The help of Rose Editor, which is also a part of this wiki |
| `wiki` | The rest of this wiki |

## Rules of the house

- `Rose.Core`, `Rose.Sim`, `Rose.Net` and `Rose.Server` never refer to SDL. A server runs without it.
- Everything that ends up in a game works in a native executable: no reflection at run time.
- Warnings are errors.
- A new component needs its lines in `docs/components.md`, or a test fails.

## Changing this wiki

Each page has **Edit this page** at its side. On your own computer:

```sh
scripts/build-wiki.sh --serve     # then open http://localhost:8080
```

- `docs/*.md` are also shown inside Rose Editor, which knows only headings, paragraphs, lists, bold, links and code. Keep to those there: no tables and no pictures. `wiki/` can
  have both.
- The [reference](../reference.md) is made from the `///` comments in the code. Its examples for scripts are in `wiki/api/examples.md`.
- Tests compile the C# in these pages, and play the samples and recipes for scripts, and the build fails on a link that leads nowhere.
- What comes to `main` is on the web a few minutes later.
