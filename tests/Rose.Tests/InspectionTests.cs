using System.Numerics;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests;

[Inspect]
public partial struct InspectMe
{
    public int Count;
    public Facing Facing;
    public Vector3 Where;
    public string? Label;          // not editable: shown as text
    public readonly int Fixed;     // readonly: shown as text
    public Entity Target;          // other struct: shown as text
    public double Speed { get; set; } // auto-property: shown as text
    public InspectMe(int fixedValue) { Fixed = fixedValue; Label = null; Count = 0; Facing = default; Where = default; Target = default; }
}

/// <summary>Records every field it is shown and rewrites a few, like an editor would.</summary>
internal sealed class RecordingVisitor : IFieldVisitor
{
    public readonly List<string> Seen = new();
    public void Field(string name, ref bool value) { Seen.Add($"{name}:bool={value}"); value = !value; }
    public void Field(string name, ref byte value) => Seen.Add($"{name}:byte={value}");
    public void Field(string name, ref sbyte value) => Seen.Add($"{name}:sbyte={value}");
    public void Field(string name, ref short value) => Seen.Add($"{name}:short={value}");
    public void Field(string name, ref ushort value) => Seen.Add($"{name}:ushort={value}");
    public void Field(string name, ref int value) { Seen.Add($"{name}:int={value}"); value += 1; }
    public void Field(string name, ref uint value) => Seen.Add($"{name}:uint={value}");
    public void Field(string name, ref long value) => Seen.Add($"{name}:long={value}");
    public void Field(string name, ref ulong value) => Seen.Add($"{name}:ulong={value}");
    public void Field(string name, ref float value) => Seen.Add($"{name}:float={value}");
    public void Field(string name, ref double value) => Seen.Add($"{name}:double={value}");
    public void Field(string name, ref Vector2 value) { Seen.Add($"{name}:v2"); value = new Vector2(7, 8); }
    public void Field(string name, ref Vector3 value) { Seen.Add($"{name}:v3"); value = new Vector3(1, 2, 3); }
    public void Field(string name, ref NetId value) => Seen.Add($"{name}:net={value}");
    public void Enum(string name, ref long value, EnumInfo info) { Seen.Add($"{name}:enum={value}:{string.Join("|", info.Names)}"); value = info.Values[^1]; }
    public void ReadOnly(string name, string text) => Seen.Add($"{name}:text={text}");
}

public class InspectionTests
{
    [Fact]
    public void GeneratedVisitorShowsEveryFieldAndWritesEditsBack()
    {
        var world = new World();
        var e = world.Create();
        world.Set(e, new InspectMe(5) { Count = 3, Facing = Facing.East, Label = "hi", Target = new Entity(4, 2) });
        var inspectors = InspectableComponents.Register(new ComponentInspectors());
        var visitor = new RecordingVisitor();
        Assert.True(inspectors.Find(typeof(InspectMe))!.Visit(world, e, visitor));
        Assert.Contains("Count:int=3", visitor.Seen);
        Assert.Contains("Facing:enum=1:North|East|South|West", visitor.Seen);
        Assert.Contains("Label:text=hi", visitor.Seen);
        Assert.Contains("Fixed:text=5", visitor.Seen);
        Assert.Contains(visitor.Seen, s => s.StartsWith("Target:text=", StringComparison.Ordinal));
        Assert.Contains("Speed:text=0", visitor.Seen);

        ref var after = ref world.Get<InspectMe>(e);
        Assert.Equal(4, after.Count);
        Assert.Equal(Facing.West, after.Facing);
        Assert.Equal(new Vector3(1, 2, 3), after.Where);
    }

    [Fact]
    public void ReplicatedComponentsAreInspectableToo()
    {
        var inspectors = InspectableComponents.Register(new ComponentInspectors());
        Assert.NotNull(inspectors.Find(typeof(Position)));
        Assert.NotNull(inspectors.Find(typeof(Body)));
        var world = new World();
        var e = world.Create();
        world.Set(e, new Position { Value = Vector2.One });
        var v = new RecordingVisitor();
        Assert.True(inspectors.Find(typeof(Position))!.Visit(world, e, v));
        Assert.Equal(new Vector2(7, 8), world.Get<Position>(e).Value);
        // Not on this entity: nothing visited.
        Assert.False(inspectors.Find(typeof(Body))!.Visit(world, e, v));
    }

    [Fact]
    public void EngineComponentsRegisterThemselves()
    {
        var inspectors = Rose.Sim.InspectableComponents.Register(new ComponentInspectors());
        Assert.Equal("Rose.Sim.NetOwner", inspectors.Find(typeof(NetOwner))!.Name);
    }
}
