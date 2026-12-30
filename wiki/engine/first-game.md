# A first game in C#

A square that catches petals, in about sixty lines. You need Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

## 1. The folder

The engine goes into your own repository as a submodule, so each game stays with the version that it was made for.

```sh
mkdir MyGame && cd MyGame
git init
git submodule add https://github.com/Concrete-Rose-Gaming/rose-engine engine
mkdir Content
```

## 2. The project

`MyGame.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- The engine's own projects are in here too, and are not this one's code. -->
    <DefaultItemExcludes>$(DefaultItemExcludes);engine/**;Built/**</DefaultItemExcludes>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="engine/src/Rose.Engine/Rose.Engine.csproj" />
    <None Include="Built/*" CopyToOutputDirectory="PreserveNewest" LinkBase="Built" />
  </ItemGroup>
</Project>
```

## 3. The game

`Program.cs`:

```csharp
using System.Numerics;
using Rose;
using Rose.Render;

var options = EngineOptions.Parse(args, new EngineOptions
{
    Title = "Catch the petals",
    ContentDirectory = Path.Combine(AppContext.BaseDirectory, "Built"),
});
return Engine.Run(new PetalGame(), options);

public sealed class PetalGame : IGame
{
    private const float Speed = 320, Reach = 40;

    private GameContext _context = null!;
    private InputAxis2D _move = null!;
    private Vector2 _player, _before;
    private Vector2 _petal = new(200, 80);
    private int _caught;

    public void Init(GameContext context)
    {
        _context = context;
        context.Renderer.ClearColor = new Vector4(0.10f, 0.08f, 0.14f, 1);
        _move = context.Input.Axis2D("Move").Bind(Key.A, Key.D, Key.S, Key.W).Bind(PadStick.Left);
    }

    // The rules of the game, always in steps of the same length.
    public void FixedUpdate(in Time time)
    {
        _before = _player;
        _player += _move.Value * Speed * time.Fixed;
        if (Vector2.Distance(_player, _petal) > Reach) return;
        _caught++;
        _petal = new Vector2(Random.Shared.Next(-500, 500), Random.Shared.Next(-280, 280));
    }

    // What is only to look at goes here, once for each picture.
    public void Update(in Time time) { }

    public void Render(in Time time, Renderer renderer)
    {
        // Between the last two steps, so it looks smooth at every frame rate.
        var place = Vector2.Lerp(_before, _player, time.Alpha);
        var white = _context.Assets.White;
        renderer.Sprites.Draw(white, _petal, new Vector2(24), new Vector4(1, 0.55f, 0.7f, 1), rotation: (float)time.Total);
        renderer.Sprites.Draw(white, place, new Vector2(48), new Vector4(0.95f, 0.9f, 1, 1), layer: 1);

        // The screen's own things count from the bottom left, in pixels.
        var (_, height) = renderer.Viewport;
        renderer.Text.Draw(renderer.Ui, $"Petals: {_caught}", new Vector2(24, height - 24), new TextStyle(32), anchor: new Vector2(0, 1));
    }

    public void Shutdown() { }
}
```

- `Init` is called once. Name what the player can do there, and bind keys to it.
- `FixedUpdate` has the rules, 60 times a second however fast pictures are drawn. `time.Fixed` is always the same.
- `Render` draws. `time.Alpha` says how far it is between the last step and the next.

## 4. Its content

The engine's shaders and its font have to be compiled once, and your own files each time they change. [Forge](content.md) does both. As `build-content.sh`:

```sh
#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet run --project engine/tools/Forge -- build \
  --content Engine=engine/src/Rose.Engine/Content \
  --content Game=Content \
  --out Built --codegen Assets.g.cs --codegen-mount Game --namespace MyGame
```

It is checked on Linux only. Add `Built/`, `bin/` and `obj/` to `.gitignore`. `Assets.g.cs` and the
`.meta` files that appear in `Content` belong in Git.

## 5. Run it

```sh
bash build-content.sh
dotnet run
```

WASD or the left stick moves, Escape ends it. `dotnet run -- --frames 30 --capture shot.png` draws thirty pictures, saves the last and ends: good for a
test on a build machine. [`EngineOptions.Parse`](xref:Rose.EngineOptions.Parse*) reads these.

## 6. A picture of your own

Put `petal.png` into `Content/Sprites` and build the content again. Forge writes its name into `Assets.g.cs`, so a wrong one is an error when you compile. Load it
in `Init` with `_context.Assets.LoadTexture(Assets.Sprites.Petal)`, and draw that in place of `Assets.White`.

## A native executable

`dotnet publish -c Release -r linux-x64 -p:PublishAot=true` makes a program that needs no .NET on the player's computer. It has to be made on the system that it is
for. The two samples in the engine's repository go one step further: in development `Rose.Host` loads them, and for a release they are linked into
one file. Look at `games/ModelViewer` for a small one and at `games/Sandbox` for one with a server.
