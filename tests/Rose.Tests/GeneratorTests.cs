using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Generators;
using Rose.Sim;

namespace Rose.Tests;

public class GeneratorTests
{
    private static (IReadOnlyList<Diagnostic> Generator, IReadOnlyList<Diagnostic> Compile) Run(string source)
    {
        var refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Append(MetadataReference.CreateFromFile(typeof(World).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(Rose.Serialization.BitWriter).Assembly.Location));
        var compilation = CSharpCompilation.Create("GenTest",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        var driver = CSharpGeneratorDriver.Create([new ReplicationGenerator().AsSourceGenerator()], parseOptions: parse).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        // Warnings count too: the repo builds with TreatWarningsAsErrors.
        return (diagnostics, output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList());
    }

    [Fact]
    public void ValidComponentCompilesCleanly()
    {
        var (gen, compile) = Run("""
            using Rose.Sim;
            namespace Game;
            public enum Kind : short { A = -1, B = 300 }
            [Replicated(Scope = ReplicationScope.OwnerOnly)]
            public partial struct Stats { public int Hp; public Kind Kind; [Quantize(0.1f)] public double X; public System.Numerics.Vector3 V; public NetId Other; }
            [Replicated] partial struct Empty { }
            """);
        Assert.Empty(gen);
        Assert.Empty(compile);
    }

    [Fact]
    public void InspectOnlyComponentsCompileWithAnyFields()
    {
        var (gen, compile) = Run("""
            using Rose.Sim;
            namespace Game;
            public enum Big : ulong { Max = ulong.MaxValue, @class = 1 }
            [Inspect] public partial struct A { public int value; public int visitor; public string? S; public readonly int R; public Big B; public object? O; public int P { get; set; } public static int Ignored; }
            [Inspect] public readonly partial struct Ro { public readonly int X; }
            [Inspect] public partial record struct Rec(int X, float Y);
            [Inspect] public partial struct Empty;
            [Inspect, Replicated] public partial struct Both { public int X; }
            public interface IHas { int P { get; set; } }
            [Inspect] public unsafe partial struct Odd : IHas { public int* Ptr; public delegate*<void> Fn; public fixed int Buf[4]; int IHas.P { get; set; } public volatile int V; [System.Obsolete] public int Old; public int a; public int __RoseEnum_a; public Big B2; }
            [Replicated] public partial struct Vol { public volatile int V; public static string InspectName => "mine"; public static void VisitFields() { } }
            """);
        Assert.Empty(gen);
        Assert.Empty(compile);
    }

    [Fact]
    public void RpcMessagesCompileCleanlyAndCanAlsoBeComponents()
    {
        var (gen, compile) = Run("""
            using Rose.Sim;
            namespace Game;
            public enum Emote : byte { Wave, Bow }
            [ServerRpc(Delivery = RpcDelivery.Unreliable)] public partial struct Move { [Quantize(1f / 64)] public System.Numerics.Vector2 Dir; public bool Run; }
            [ServerRpc] public partial struct Say { public Emote Emote; public NetId Target; public long @event; }
            [ClientRpc(Id = 77)] public partial record struct Hit { public int Damage; public float Crit; }
            [ClientRpc] public partial struct Empty;
            [Replicated, ClientRpc] public partial struct Both { public int X; }
            public static class Use
            {
                public static void Run(RpcSchema s) => GenTest.RpcMessages.Register(s);
            }
            """);
        Assert.Empty(gen);
        Assert.Empty(compile);
    }

    [Fact]
    public void ExistingTypeNamedLikeTheInspectorRegistryIsLeftAlone()
    {
        var (gen, compile) = Run("namespace GenTest { public static class InspectableComponents { } [Rose.Sim.Replicated] public partial struct S { public int X; } }");
        Assert.Empty(gen);
        Assert.Empty(compile);
    }

    [Theory]
    [InlineData("[Replicated] public struct S { public int A; }", "RSG001")]
    [InlineData("public partial class Outer { [Replicated] public partial struct S { public int A; } }", "RSG002")]
    [InlineData("[Replicated] public partial struct S { public string Name; }", "RSG003")]
    [InlineData("[Replicated] public partial struct S { public decimal D; }", "RSG003")]
    [InlineData("[Replicated] public partial struct S { public readonly int A; }", "RSG004")]
    [InlineData("[Replicated] public readonly partial struct S { public readonly int A; }", "RSG004")]
    [InlineData("[Replicated] public partial struct S { [Quantize(0.5f)] public int A; }", "RSG005")]
    [InlineData("[Replicated] public partial struct S { [Quantize(-1f)] public float A; }", "RSG005")]
    [InlineData("[Replicated] public partial struct S { public int A { get; set; } }", "RSG006")]
    [InlineData("[Replicated(Id = 9)] public partial struct S { } [Replicated(Id = 9)] public partial struct T { }", "RSG007")]
    [InlineData("[Inspect] public struct S { public int A; }", "RSG009")]
    [InlineData("public partial class Outer { [Inspect] public partial struct S { public int A; } }", "RSG010")]
    [InlineData("[Inspect] public partial struct S<T> { public int A; }", "RSG010")]
    [InlineData("[Inspect] public ref partial struct S { public int A; }", "RSG010")]
    [InlineData("[ServerRpc] public struct S { public int A; }", "RSG001")]
    [InlineData("[ClientRpc] public partial struct S { public string Text; }", "RSG003")]
    [InlineData("[ServerRpc(Id = 4)] public partial struct S { } [ClientRpc(Id = 4)] public partial struct T { }", "RSG011")]
    [InlineData("[ServerRpc, ClientRpc] public partial struct S { public int A; }", "RSG012")]
    public void InvalidComponentsGetADiagnostic(string body, string id)
    {
        var (gen, _) = Run("using Rose.Sim; namespace Game; " + body);
        Assert.Contains(gen, d => d.Id == id);
    }
}

public class HeadlessLoopTests
{
    private sealed class Counter : ISimulation
    {
        public World World { get; } = new();
        public long Ticks, LastTick;
        public bool Initialized, ShutDown;
        public void Init() => Initialized = true;
        public void Tick(in Time time) { Ticks++; LastTick = time.Tick; }
        public void Shutdown() => ShutDown = true;
    }

    [Fact]
    public void UnpacedRunsExactlyMaxTicks()
    {
        var sim = new Counter();
        var stats = HeadlessLoop.Run(sim, new HeadlessOptions { MaxTicks = 500, Unpaced = true });
        Assert.Equal(500, sim.Ticks);
        Assert.Equal(500, sim.LastTick);
        Assert.Equal(500, stats.Ticks);
        Assert.True(sim.Initialized && sim.ShutDown);
    }

    [Fact]
    public void PacedRunKeepsRealTime()
    {
        var sim = new Counter();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        HeadlessLoop.Run(sim, new HeadlessOptions { TickRate = 50, MaxTicks = 10 });
        // 10 ticks at 50 Hz is 200 ms; allow scheduler slop either way.
        Assert.InRange(watch.Elapsed.TotalMilliseconds, 150, 1500);
    }

    [Fact]
    public void CancellationStopsTheLoop()
    {
        using var cts = new CancellationTokenSource();
        var sim = new Counter();
        HeadlessLoop.Run(sim, new HeadlessOptions { Unpaced = true }, t => { if (t.Tick == 42) cts.Cancel(); }, cts.Token);
        Assert.Equal(42, sim.Ticks);
    }

    [Fact]
    public void ClockReportsDroppedSteps()
    {
        var clock = new FixedClock(0.05, maxStepsPerFrame: 5);
        Assert.Equal(5, clock.Advance(1.0));
        Assert.Equal(15, clock.LastDroppedSteps);
        Assert.Equal(15, clock.DroppedSteps);
        clock.Advance(0.05);
        Assert.Equal(0, clock.LastDroppedSteps);
    }
}
