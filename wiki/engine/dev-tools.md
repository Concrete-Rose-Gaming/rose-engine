# Developer tools

In a debug build of a game in C#, F1 opens tools over the running game: every entity with its components, how long frames take, the assets, the data, the network.

![The developer tools over the Sandbox, with a list of entities, one of them opened, and the traffic of the connection](../images/dev-tools.webp)

Refer to `Rose.Tools` in debug builds only, and a release has none of it:

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Debug'">
  <DefineConstants>$(DefineConstants);ROSE_DEV</DefineConstants>
</PropertyGroup>
<ItemGroup Condition="'$(Configuration)' == 'Debug'">
  <ProjectReference Include="engine/src/Rose.Tools/Rose.Tools.csproj" />
</ItemGroup>
```

Then, in `Init`:

```csharp
public static class Tools
{
    public static void Attach(GameContext context, World world, NetClient? net)
    {
        var tools = Rose.Tools.DevTools.Attach(context);
        tools.AddWorld("World", world);
        if (net is not null) tools.AddNetwork(net);
        tools.AddPanel("My game", () => Hexa.NET.ImGui.ImGui.Text("Anything you like"));
    }
}
```

- **Entities** lists what is in a world. Every field can be changed. On a server's world, players see the change.
- To see your own components field by field, call `InspectableComponents.Register(tools.Inspectors)`, which the source generator writes
  into the namespace of your project. It knows all that are `[Replicated]`, and those that
  you mark `[Inspect]`.
- **Windows > Data** has the [data assets](data.md), with sliders for `[DataRange]`. Ctrl+S saves them into their files.
- **Network** shows traffic by kind of component and message, and has sliders that make the connection bad while you play.
- `--dev-tools` opens them at the start.

A window of your own is an [`IOverlay`](xref:Rose.IOverlay), or a panel as above, which is easier.
