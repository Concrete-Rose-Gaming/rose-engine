using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Generators;
using Rose.Sim;
using Rose.Tests.Sim;

namespace Rose.Tests.Regression;

public struct BhA { public int V; }
public struct BhB { public int V; }
public struct BhC { public int V; }

public class EcsRegressionTests
{
    // ---- NetId map consistency ----

    [Fact]
    public void AssignNetIdAfterBindNetIdKeepsMapConsistent()
    {
        var w = new World();
        var bound = w.Create();
        w.BindNetId(bound, new NetId(1));
        var fresh = w.Create();
        try { w.AssignNetId(fresh); } catch (Exception) { }
        // Whatever happened, the map must still find 'bound' by its id, and 'fresh' must not claim it.
        Assert.False(w.Has<NetId>(fresh) && w.GetNetId(fresh) == new NetId(1));
        w.Destroy(fresh);
        Assert.True(w.TryGetEntity(new NetId(1), out var e) && e == bound);
    }

    [Fact]
    public void WritingNetIdThroughGetRefDesyncsMap()
    {
        var w = new World();
        var e = w.Create();
        var id = w.AssignNetId(e);
        Assert.Throws<InvalidOperationException>(() => w.Get<NetId>(e));
        w.Destroy(e);
        Assert.False(w.TryGetEntity(id, out _)); // stale entry for a dead entity
    }

    [Fact]
    public void RemovingNetIdThroughPublicStoreDesyncsMap()
    {
        var w = new World();
        var e = w.Create();
        var id = w.AssignNetId(e);
        Assert.Throws<InvalidOperationException>(() => w.Store<NetId>());
        w.Destroy(e);
        Assert.False(w.TryGetEntity(id, out _));
    }

    [Fact]
    public void RecycledIndexDoesNotInheritNetId()
    {
        var w = new World();
        var a = w.Create();
        var id = w.AssignNetId(a);
        w.Destroy(a);
        var b = w.Create();
        Assert.Equal(a.Index, b.Index);
        Assert.False(w.Has<NetId>(b));
        Assert.False(w.TryGetEntity(id, out _));
        Assert.NotEqual(id, w.AssignNetId(b));
    }

    // ---- CommandBuffer ----

    [Fact]
    public void CommandBufferReplaysAlreadyRunCommandsAfterAThrow()
    {
        var w = new World();
        var cb = new CommandBuffer();
        var victim = w.Create();
        cb.Spawn((_, _) => { });
        cb.Set(victim, new NetId(5)); // throws at playback
        Assert.Throws<InvalidOperationException>(() => cb.Playback(w));
        Assert.Equal(2, w.Count);
        try { cb.Playback(w); } catch (InvalidOperationException) { }
        Assert.Equal(2, w.Count); // spawn ran again
    }

    [Fact]
    public void CommandBufferNestedEnqueueRuns()
    {
        var w = new World();
        var cb = new CommandBuffer();
        cb.Spawn((world, e) => cb.Spawn((_, _) => { }));
        cb.Playback(w);
        Assert.Equal(2, w.Count);
        Assert.Equal(0, cb.Count);
    }

    // ---- queries ----

    [Fact]
    public void DestroyVisitedInThreeTypeQuery()
    {
        var w = new World();
        var all = new List<Entity>();
        for (var i = 0; i < 50; i++)
        {
            var e = w.Create();
            w.Set(e, new BhA { V = i });
            if (i % 2 == 0) w.Set(e, new BhB { V = i });
            if (i % 3 == 0) w.Set(e, new BhC { V = i });
            all.Add(e);
        }
        var seen = new HashSet<int>();
        foreach (var it in w.Query<BhA, BhB, BhC>())
        {
            Assert.Equal(it.Item1.V, it.Item2.V);
            Assert.Equal(it.Item1.V, it.Item3.V);
            Assert.True(seen.Add(it.Item1.V));
            w.Destroy(it.Entity);
        }
        Assert.Equal(Enumerable.Range(0, 50).Count(i => i % 6 == 0), seen.Count);
        Assert.Equal(50 - seen.Count, w.Count);
        // Removing the driving component of the visited entity
        var seen2 = new HashSet<int>();
        foreach (var it in w.Query<BhA, BhB>()) { Assert.True(seen2.Add(it.Item1.V)); w.Remove<BhA>(it.Entity); }
        Assert.Equal(Enumerable.Range(0, 50).Count(i => i % 2 == 0 && i % 6 != 0), seen2.Count);
    }

    [Fact]
    public void ManyEntitiesStoreGrowth()
    {
        var w = new World();
        var list = new List<Entity>();
        for (var i = 0; i < 5000; i++) { var e = w.Create(); list.Add(e); if (i % 7 == 0) w.Set(e, new BhA { V = i }); }
        foreach (var e in list) if (e.Index % 7 == 0) Assert.Equal((int)e.Index, w.Get<BhA>(e).V);
        Assert.Equal(list.Count(e => e.Index % 7 == 0), w.Query<BhA>().Count());
    }

    // ---- clock / loop ----

    [Fact]
    public void ClockSurvivesInfiniteElapsed()
    {
        var clock = new FixedClock(0.05, 5);
        clock.Advance(double.PositiveInfinity);
        Assert.Equal(1, clock.Advance(0.05)); // clock must keep ticking
    }

    [Fact]
    public void ClockNeverReturnsNegativeSteps()
    {
        var rng = new Random(1);
        for (var trial = 0; trial < 2000; trial++)
        {
            var clock = new FixedClock(1.0 / (1 + rng.Next(120)), 8);
            for (var i = 0; i < 200; i++)
            {
                var steps = clock.Advance(rng.NextDouble() * 0.05);
                Assert.True(steps >= 0, $"negative steps {steps}");
                Assert.True(clock.Advance(0) >= 0, "Advance(0) returned negative");
                Assert.InRange(clock.Alpha, 0f, 1f);
            }
        }
    }

    private sealed class SlowInit : ISimulation
    {
        public World World { get; } = new();
        public void Init() => Thread.Sleep(600);
        public void Tick(in Time time) { }
        public void Shutdown() { }
    }

    [Fact]
    public void SlowInitIsNotCountedAsBacklog()
    {
        var stats = HeadlessLoop.Run(new SlowInit(), new HeadlessOptions { TickRate = 20, MaxTicks = 3 });
        Assert.Equal(0, stats.DroppedTicks);
    }
}

public class GeneratorRegressionTests
{
    private static (IReadOnlyList<Diagnostic> Gen, IReadOnlyList<Diagnostic> Compile, string Generated) Run(string source, string assembly = "GenTest")
    {
        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Append(MetadataReference.CreateFromFile(typeof(World).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(Rose.Serialization.BitWriter).Assembly.Location));
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(assembly, [CSharpSyntaxTree.ParseText(source, parse)], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create([new ReplicationGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var generated = string.Join("\n----\n", output.SyntaxTrees.Skip(1).Select(t => t.ToString()));
        return (diagnostics, output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList(), generated);
    }

    private static void AssertClean(string source, string assembly = "GenTest")
    {
        var (gen, compile, generated) = Run(source, assembly);
        Assert.True(gen.Count == 0 && compile.Count == 0,
            string.Join("\n", gen.Concat(compile).Select(d => d.ToString())) + "\n" + generated);
    }

    [Theory]
    [InlineData("byte")] [InlineData("sbyte")] [InlineData("short")] [InlineData("ushort")]
    [InlineData("int")] [InlineData("uint")] [InlineData("long")] [InlineData("ulong")]
    public void EnumsOfEveryUnderlyingType(string u) => AssertClean($$"""
        using Rose.Sim;
        namespace Other.Ns { public enum E : {{u}} { A, B } }
        namespace Game { [Replicated] public partial struct S { public Other.Ns.E Kind; public Holder.Inner I; }
          public class Holder { public enum Inner : {{u}} { X } } }
        """);

    [Fact] public void GlobalNamespace() => AssertClean("using Rose.Sim; [Replicated] public partial struct S { public int A; }");
    [Fact] public void RecordStruct() => AssertClean("using Rose.Sim; namespace G; [Replicated] public partial record struct R { public int A; public float B; }");
    [Fact] public void VectorsQuantized() => AssertClean("using Rose.Sim; using System.Numerics; namespace G; [Replicated] public partial struct S { [Quantize(0.25f)] public Vector2 P; [Quantize(0.5f)] public Vector3 Q; [Quantize(0.1f)] public double D; public NetId N; public Vector2 Raw; }");
    [Fact] public void StructNamedLikeNamespace() => AssertClean("using Rose.Sim; namespace Foo; [Replicated] public partial struct Foo { public int A; }");
    [Fact] public void NamespaceNamedRose() => AssertClean("using Rose.Sim; namespace Game.Rose.Sim; [Replicated] public partial struct S { public int A; public System.Numerics.Vector2 V; } public class FieldCodec {} public class NetId {}");
    [Fact] public void NamespaceWithSystem() => AssertClean("namespace Game.System { [global::Rose.Sim.Replicated] public partial struct S { public int A; public global::System.Numerics.Vector2 V; public global::Rose.Sim.NetId N; } }");

    [Theory]
    [InlineData("@event")] [InlineData("@base")] [InlineData("@fixed")] [InlineData("@object")]
    public void KeywordFieldNames(string name) => AssertClean($"using Rose.Sim; namespace G; [Replicated] public partial struct S {{ public int {name}; [Quantize(0.5f)] public float @float; }}");

    [Fact] public void KeywordStructName() => AssertClean("using Rose.Sim; namespace G; [Replicated] public partial struct @class { public int A; }");
    [Fact] public void KeywordNamespace() => AssertClean("using Rose.Sim; namespace G.@event; [Replicated] public partial struct S { public int A; }");

    [Theory]
    [InlineData("my-game")] [InlineData("3D.Game")] [InlineData("class")] [InlineData("Game.1st")] [InlineData("a b")] [InlineData("global")]
    public void AssemblyNames(string assembly) => AssertClean("using Rose.Sim; namespace G; [Replicated] public partial struct S { public int A; }", assembly);

    [Fact] public void AssemblyNameMatchesGlobalType() =>
        AssertClash("using Rose.Sim; public class Asteroids { } namespace G { [Replicated] public partial struct S { public int A; } }", "Asteroids");

    [Fact] public void AssemblyNameMatchesTypeInNamespace() =>
        AssertClash("using Rose.Sim; namespace Game { public class Sim { } [Replicated] public partial struct S { public int A; } }", "Game.Sim");

    [Fact] public void ComponentNamedReplicatedComponents() =>
        AssertClash("using Rose.Sim; namespace GenTest; [Replicated] public partial struct ReplicatedComponents { public int A; }");

    private static void AssertClash(string source, string assembly = "GenTest")
    {
        var (gen, _, _) = Run(source, assembly);
        Assert.Contains(gen, d => d.Id == "RSG008");
    }

    [Fact] public void CaseOnlyDifferentNames() =>
        AssertClean("using Rose.Sim; namespace G; [Replicated] public partial struct Foo { public int A; } [Replicated] public partial struct foo { public int A; }");

    [Fact]
    public void FileLocalStructIsReportedNotSilentlyEmptied()
    {
        var (gen, compile, generated) = Run("using Rose.Sim; namespace G; [Replicated] file partial struct S { public int A; }");
        Assert.True(gen.Any(d => d.Severity == DiagnosticSeverity.Error) || compile.Count > 0, "compiled with no error:\n" + generated);
    }

    [Fact]
    public void ExplicitIdCollidingWithDerivedId()
    {
        var derived = ReplicationGenerator.DeriveId("G.A");
        var (gen, _, _) = Run($"using Rose.Sim; namespace G; [Replicated] public partial struct A {{ }} [Replicated(Id = {derived})] public partial struct B {{ }}");
        Assert.Contains(gen, d => d.Id == "RSG007");
    }

    [Fact] public void EmptyRecordAndEmpty() => AssertClean("using Rose.Sim; namespace G; [Replicated] partial struct E { } [Replicated] partial record struct R;");
}
