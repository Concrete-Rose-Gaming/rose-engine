using System.Numerics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Rose.Data;
using Rose.Formats;
using Rose.Forge;
using Rose.Generators;

namespace Rose.Tests.DataSamples
{
    public enum Rank { Private, Sergeant, Captain = 10 }

    [Flags]
    public enum Traits { None = 0, Fast = 1, Armored = 2, Flying = 4 }

    [DataStruct]
    public partial struct Bonus
    {
        public Rank Against;
        public float Percent;
        public List<string> Notes;
    }

    [DataAsset]
    public partial class TestUnit : DataAsset
    {
        public string DisplayName = "";
        [DataTip("Damage per volley")] [DataRange(0, 50)] public float Power = 4;
        public int Cost = 25;
        public long Big;
        public double Precise;
        public bool Elite;
        public byte Small;
        public uint Unsigned;
        public Vector2 Size;
        public Vector3 Offset;
        public Vector4 Tint = Vector4.One;
        public Rank Rank;
        public Traits Traits;
        public AssetId Sprite;
        public TestUnit? UpgradesTo;
        public List<TestUnit> Counters = new();
        public Bonus Main;
        public List<Bonus> Bonuses = new();
        public List<List<int>> Grid = new();
        public int Property { get; set; }
        public int Computed => Cost * 2;
        [DataIgnore] public object? Cache;
    }

    [DataAsset]
    public sealed partial class TestHero : TestUnit
    {
        public string Title = "";
    }

    [DataAsset]
    public sealed partial class TestSettings : DataAsset
    {
        public float Gravity = 9.8f;
        public TestUnit? Starter;
    }
}

namespace Rose.Tests
{
    using Rose.Tests.DataSamples;

    public sealed class DataAssetTests : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("data-test-").FullName;
        private string Content => Path.Combine(_dir, "Content");
        private string Out => Path.Combine(_dir, "Built");

        public DataAssetTests() => Directory.CreateDirectory(Path.Combine(Content, "Units"));
        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private void Write(string rel, string text)
        {
            var path = Path.Combine(Content, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private BuildResult Build() =>
            new ContentBuilder([new FakeImporter()]).Build(new BuildOptions { Roots = [new ContentRoot("Game", Content)], OutputDirectory = Out });

        private DataStore Store() => new(Out);

        private static AssetId IdOf(string sourcePath) => MetaFile.Parse(File.ReadAllText(sourcePath + ".meta"), sourcePath).Id;

        // ---- the generator ----

        private static (IReadOnlyList<Diagnostic> Generator, IReadOnlyList<Diagnostic> Compile) Generate(string source)
        {
            var refs = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                .Select(a => MetadataReference.CreateFromFile(a.Location))
                .Append(MetadataReference.CreateFromFile(typeof(DataAsset).Assembly.Location));
            var parse = new CSharpParseOptions(LanguageVersion.Preview);
            var compilation = CSharpCompilation.Create("DataGenTest", [CSharpSyntaxTree.ParseText(source, parse)], refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            CSharpGeneratorDriver.Create([new DataAssetGenerator().AsSourceGenerator()], parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            return (diagnostics, output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList());
        }

        [Fact]
        public void EveryKindOfFieldCompilesCleanly()
        {
            var (gen, compile) = Generate("""
                using System.Collections.Generic;
                using System.Numerics;
                using Rose;
                using Rose.Data;
                namespace Game;
                public enum Kind : short { A = -1, B = 300 }
                [System.Flags] public enum Bits : ulong { None = 0, Top = 1UL << 63 }
                [DataStruct] public partial struct Pair { public int A; public string? B; public List<Kind> Kinds; }
                [DataStruct] public partial record struct Rec(int X, float Y);
                [DataAsset] public partial class Unit : DataAsset
                {
                    public int value; public int visitor; public string? @class; public byte B; public sbyte Sb; public short S; public ushort Us; public char C;
                    public uint U; public ulong Ul; public long L; public float F; public double D; public bool Ok;
                    public Vector2 V2; public Vector3 V3; public Vector4 V4; public AssetId Id2; public Kind K; public Bits Flags;
                    public Unit? Next; public DataAsset? Anything; public Pair P; public Rec R; public List<Pair> Pairs = new(); public List<List<Unit?>> Nested = new();
                    public int Prop { get; set; } public int Get => 1; public int Init { get; init; } [DataIgnore] public object? O;
                    public static int Static; public const int Const = 1; private int _private = 1; internal int Internal = 2; public int Hidden() => _private + Internal;
                    [DataRange(0, 10)] [DataTip("a \"tip\"")] public float Ranged;
                }
                [DataAsset] public sealed partial class Hero : Unit { public string Title = ""; }
                [DataAsset] public abstract partial class Base : DataAsset { public int X; }
                [DataAsset] public sealed partial class Derived : Base { public int Y; }
                """);
            Assert.Empty(gen);
            Assert.Empty(compile);
        }

        [Theory]
        [InlineData("[DataAsset] public class A : DataAsset { }", "RSG020")]
        [InlineData("public partial class Outer { [DataAsset] public partial class A : DataAsset { } }", "RSG021")]
        [InlineData("[DataAsset] public partial class A<T> : DataAsset { }", "RSG021")]
        [InlineData("[DataAsset] public partial class A { }", "RSG022")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public A(int x) { } }", "RSG023")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public Dictionary<string, int> Map = new(); }", "RSG024")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public int[] Array = []; }", "RSG024")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public int? Maybe; }", "RSG024")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public object? O; }", "RSG024")]
        [InlineData("[DataAsset] public partial class A : DataAsset { public readonly int R; }", "RSG025")]
        [InlineData("[DataStruct] public readonly partial struct S { public readonly int X; }", "RSG026")]
        public void MistakesAreReportedWhereTheyAre(string declaration, string id)
        {
            var (gen, _) = Generate($$"""
                using System.Collections.Generic;
                using Rose.Data;
                namespace Game;
                {{declaration}}
                """);
            Assert.Contains(gen, d => d.Id == id);
        }

        // ---- JSON ----

        private static TestUnit Full()
        {
            var other = new TestUnit { DisplayName = "Other" };
            return new TestUnit
            {
                DisplayName = "Regulars", Power = 6.5f, Cost = 30, Big = long.MaxValue, Precise = 0.1, Elite = true, Small = 200, Unsigned = uint.MaxValue,
                Size = new(1, 2), Offset = new(1, 2, 3), Tint = new(0.5f, 0.25f, 1, 1), Rank = Rank.Captain, Traits = Traits.Fast | Traits.Flying,
                Sprite = new AssetId(Guid.Parse("11111111-2222-3333-4444-555555555555")), UpgradesTo = other, Counters = [other, other],
                Main = new Bonus { Against = Rank.Sergeant, Percent = 15, Notes = ["flank", "night"] },
                Bonuses = [new Bonus { Against = Rank.Private, Percent = 5, Notes = [] }, new Bonus { Against = Rank.Captain, Percent = -10, Notes = ["x"] }],
                Grid = [[1, 2], [], [3]], Property = 7, Cache = "not saved",
            };
        }

        [Fact]
        public void EveryFieldSurvivesTheTripThroughJson()
        {
            var unit = Full();
            var json = DataJson.Write(unit);
            using var doc = JsonDocument.Parse(json);
            var back = new TestUnit();
            DataJson.Read(back, doc.RootElement, (_, _) => unit.UpgradesTo);

            Assert.Equal(DataJson.Write(unit), DataJson.Write(back));
            Assert.Equal((unit.Power, unit.Big, unit.Small, unit.Unsigned, unit.Tint, unit.Rank, unit.Traits, unit.Sprite, unit.Property),
                (back.Power, back.Big, back.Small, back.Unsigned, back.Tint, back.Rank, back.Traits, back.Sprite, back.Property));
            Assert.Same(unit.UpgradesTo, back.UpgradesTo);
            Assert.Equal(2, back.Counters.Count);
            Assert.Equal(["flank", "night"], back.Main.Notes);
            Assert.Equal(-10, back.Bonuses[1].Percent);
            Assert.Equal([[1, 2], [], [3]], back.Grid);
            Assert.Null(back.Cache);
            // Readable: enums by name, flags joined, vectors on one line, computed and ignored members left out.
            Assert.Contains("\"Rank\": \"Captain\"", json);
            Assert.Contains("\"Traits\": \"Fast, Flying\"", json);
            Assert.Contains("\"Offset\": [1, 2, 3]", json);
            Assert.DoesNotContain("Computed", json);
            Assert.DoesNotContain("Cache", json);
        }

        [Fact]
        public void LeftOutFieldsKeepTheirDefaultsAndMistakesSayWhere()
        {
            var unit = new TestUnit();
            using (var doc = JsonDocument.Parse("""{ "$type": "TestUnit", "Cost": 40 }"""))
                DataJson.Read(unit, doc.RootElement, (_, _) => null);
            Assert.Equal((40, 4f, Vector4.One), (unit.Cost, unit.Power, unit.Tint));

            DataException Fails(string json)
            {
                using var doc = JsonDocument.Parse(json);
                return Assert.Throws<DataException>(() => DataJson.Read(new TestUnit(), doc.RootElement, (_, _) => null));
            }
            Assert.Contains("Bonuses[1].Percent: expected a number", Fails("""{ "Bonuses": [ { "Percent": 1 }, { "Percent": "lots" } ] }""").Message);
            Assert.Contains("'General' is not one of Private, Sergeant, Captain", Fails("""{ "Rank": "General" }""").Message);
            Assert.Contains("Size: expected a list of 2 numbers", Fails("""{ "Size": [1, 2, 3] }""").Message);
            Assert.Contains("UpgradesTo: no data asset 'Game/Nope'", Fails("""{ "UpgradesTo": { "asset": "Game/Nope" } }""").Message);
            // A misspelt or renamed field is an error, not a value quietly dropped.
            Assert.Contains("Powr: TestUnit has no field called 'Powr'", Fails("""{ "Powr": 9 }""").Message);
            Assert.Contains("Upgrades: TestUnit has no field called 'Upgrades' (did you mean 'UpgradesTo'?)", Fails("""{ "Upgrades": null }""").Message);
            Assert.Contains("Bonuses[0].Percentage: Bonus has no field called 'Percentage' (did you mean 'Percent'?)", Fails("""{ "Bonuses": [ { "Percentage": 5 } ] }""").Message);
        }

        [Fact]
        public void NumbersThatJsonCannotHoldAreRefusedNotLost()
        {
            Assert.Throws<DataException>(() => DataJson.Write(new TestUnit { Power = float.NaN }));
        }

        // ---- Forge and the store ----

        private void WriteArmy()
        {
            Write("Sprites/regular.txt", "pixels");
            Write("Units/regulars.asset", """
                // Comments and trailing commas are fine in a source file.
                {
                  "$type": "Rose.Tests.DataSamples.TestUnit",
                  "DisplayName": "Regulars",
                  "Power": 4,
                  "Sprite": { "asset": "Game/Sprites/regular" },
                  "UpgradesTo": { "asset": "Game/Units/veterans" },
                  "Counters": [ { "asset": "Game/Units/regulars" } ],
                }
                """);
            Write("Units/veterans.asset", """
                { "$type": "TestUnit", "DisplayName": "Veterans", "Power": 7, "UpgradesTo": { "asset": "Game/Units/regulars" } }
                """);
            Write("Units/hero.asset", """{ "$type": "TestHero", "DisplayName": "The Colonel", "Title": "Colonel" }""");
            Write("settings.asset", """{ "$type": "TestSettings", "Starter": { "asset": "Game/Units/regulars" } }""");
        }

        [Fact]
        public void ForgeBuildsDataAndTheStoreSharesOneObjectPerAsset()
        {
            WriteArmy();
            var result = Build();
            Assert.True(result.Succeeded, string.Join("\n", result.Errors));
            var manifest = Manifest.Read(File.ReadAllBytes(Path.Combine(Out, Manifest.FileName)));
            Assert.Equal(4, manifest.Entries.Count(e => e.Kind == AssetKind.Data));
            // The built file has the guids a source written by hand left out, and where the source is.
            var built = File.ReadAllText(Path.Combine(Out, IdOf(Path.Combine(Content, "Units/regulars.asset")) + ".rdata"));
            Assert.Contains(IdOf(Path.Combine(Content, "Units/veterans.asset")).ToString(), built);
            Assert.Contains("\"$source\": \"../Content/Units/regulars.asset\"", built);

            var store = Store();
            var regulars = store.Load<TestUnit>("Game/Units/regulars");
            var settings = store.Load<TestSettings>("Game/settings");
            Assert.Same(regulars, settings.Starter);
            Assert.Same(regulars, regulars.UpgradesTo!.UpgradesTo); // a cycle
            Assert.Same(regulars, regulars.Counters[0]);              // and a reference to itself
            Assert.Equal(IdOf(Path.Combine(Content, "Sprites/regular.txt")), regulars.Sprite);
            Assert.Equal("Game/Sprites/regular", store.NameOf(regulars.Sprite));
            Assert.Equal(["Game/Units/hero", "Game/Units/regulars", "Game/Units/veterans"], store.All<TestUnit>().Select(u => u.AssetName));
            Assert.True(store.Load<TestUnit>("Game/Units/hero") is TestHero { Title: "Colonel" });
            Assert.Contains("is a Rose.Tests.DataSamples.TestSettings, not a TestUnit", Assert.Throws<DataException>(() => store.Load<TestUnit>("Game/settings")).Message);

            var again = Build();
            Assert.Equal(0, again.Imported);
        }

        [Fact]
        public void SaveWritesTheSourceAndRevertReadsItBackIntoTheSameObject()
        {
            WriteArmy();
            Assert.True(Build().Succeeded);
            var store = Store();
            var regulars = store.Load<TestUnit>("Game/Units/regulars");
            var changed = new List<DataAsset>();
            store.Changed += changed.Add;

            regulars.Power = 9;
            regulars.Bonuses.Add(new Bonus { Against = Rank.Captain, Percent = 20, Notes = ["held the bridge"] });
            var source = store.Save(regulars);
            Assert.Equal(Path.GetFullPath(Path.Combine(Content, "Units/regulars.asset")), source);
            var text = File.ReadAllText(source);
            Assert.Contains("\"Power\": 9", text);
            Assert.Contains("\"asset\": \"Game/Units/veterans\"", text); // references keep their names, for people
            Assert.DoesNotContain("$source", text);

            regulars.Power = 1;
            regulars.Bonuses.Clear();
            store.Revert(regulars);
            Assert.Equal(9, regulars.Power);
            Assert.Single(regulars.Bonuses);
            Assert.Same(regulars, store.Load<TestUnit>("Game/Units/regulars"));
            Assert.Equal([regulars], changed);

            // A fresh store (the next run) and the next build both see the saved values.
            Assert.Equal(9, Store().Load<TestUnit>("Game/Units/regulars").Power);
            Assert.True(Build().Succeeded);
            Assert.Equal(9, Store().Load<TestUnit>("Game/Units/regulars").Power);
        }

        [Fact]
        public void ReferencesFollowARenamedAsset()
        {
            WriteArmy();
            Assert.True(Build().Succeeded);
            var store = Store();
            store.Save(store.Load<TestUnit>("Game/Units/regulars")); // the source now holds the guid as well as the name

            var from = Path.Combine(Content, "Units/veterans.asset");
            var to = Path.Combine(Content, "Units/old-guard.asset");
            File.Move(from, to);
            File.Move(from + ".meta", to + ".meta");
            // veterans.asset is gone, so settings and hero are fine, but the cycle back to regulars still resolves.
            var result = Build();
            Assert.True(result.Succeeded, string.Join("\n", result.Errors));
            var regulars = Store().Load<TestUnit>("Game/Units/regulars");
            Assert.Equal("Game/Units/old-guard", regulars.UpgradesTo!.AssetName);
        }

        [Fact]
        public void ForgeRefusesBrokenDataWithReasons()
        {
            Write("Units/a.asset", """{ "$type": "TestUnit", "UpgradesTo": { "asset": "Game/Units/nobody" } }""");
            Write("Units/b.asset", """{ "Power": 3 }""");
            Write("Units/c.asset", """{ "$type": "TestUnit", "Power": }""");
            var result = Build();
            Assert.False(result.Succeeded);
            Assert.Contains(result.Errors, e => e.Contains("a.asset") && e.Contains("UpgradesTo: no asset named 'Game/Units/nobody'"));
            Assert.Contains(result.Errors, e => e.Contains("b.asset") && e.Contains("needs \"$type\""));
            Assert.Contains(result.Errors, e => e.Contains("c.asset") && e.Contains("not valid JSON"));
        }

        [Fact]
        public void AnInspectorStyleVisitorCanChangeAnyField()
        {
            // The inspector is an IDataVisitor that writes through the refs; any visitor can.
            var unit = Full();
            unit.VisitData(new Doubler());
            Assert.Equal((13f, 60, 30f, new Vector2(2, 4)), (unit.Power, unit.Cost, unit.Main.Percent, unit.Size));
            Assert.Equal(-20, unit.Bonuses[1].Percent);
            Assert.Equal([[2, 4], [], [6]], unit.Grid);
            Assert.Equal(14, unit.Property);
        }

        private sealed class Doubler : IDataVisitor
        {
            public void Field(string label, ref bool value) { }
            public void Field(string label, ref int value) => value *= 2;
            public void Field(string label, ref long value) { }
            public void Field(string label, ref float value) => value *= 2;
            public void Field(string label, ref double value) => value *= 2;
            public void Field(string label, ref string value) { }
            public void Field(string label, ref Vector2 value) => value *= 2;
            public void Field(string label, ref Vector3 value) { }
            public void Field(string label, ref Vector4 value) { }
            public void Field(string label, ref AssetId value) { }
            public void Enum(string label, ref long value, DataEnum info) { }
            public void Reference<T>(string label, ref T? value) where T : DataAsset { }
            public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T> => T.VisitData(ref value, this);
            public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
            {
                var items = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);
                for (var i = 0; i < items.Length; i++) item(this, $"[{i}]", ref items[i]);
            }
        }
    }
}

namespace Rose.Tests
{
    using CaravanWars.Sim;
    using Rose.Tests.DataSamples;

    public sealed class DataSourceTests : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("data-source-").FullName;
        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private static string Repo()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "games", "CaravanWars.Sim", "Data"))) return d.FullName;
            throw new DirectoryNotFoundException("repository root");
        }

        private string CopyOfCaravanData()
        {
            var from = Path.Combine(Repo(), "games", "CaravanWars.Sim", "Data");
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(_dir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            return _dir;
        }

        [Fact]
        public void AFolderOfSourcesLoadsWithoutABuildAndSavesStraightBack()
        {
            File.WriteAllText(Path.Combine(_dir, "a.asset"), """{ "$type": "TestUnit", "Power": 3, "UpgradesTo": { "asset": "Game/b" } }""");
            File.WriteAllText(Path.Combine(_dir, "b.asset"), """{ "$type": "TestUnit", "Power": 5, "UpgradesTo": { "asset": "Game/a" } }""");
            var store = DataStore.FromDirectory(_dir);
            var a = store.Load<TestUnit>("Game/a");
            Assert.Equal(5, a.UpgradesTo!.Power);
            Assert.Same(a, a.UpgradesTo.UpgradesTo);
            // No .meta yet: the id comes from the name, the same every time.
            Assert.Equal(a.Id, DataStore.FromDirectory(_dir).Load<TestUnit>("Game/a").Id);

            a.Power = 8;
            Assert.Equal(Path.Combine(_dir, "a.asset"), store.Save(a));
            Assert.Equal(8, DataStore.FromDirectory(_dir).Load<TestUnit>("Game/a").Power);
        }

        [Fact]
        public void EmbeddedDataIsReadOnlyButComplete()
        {
            var store = CaravanData.Embedded();
            Assert.Equal(23 + 6, store.Entries.Count);
            var regulars = store.Load<UnitDef>("Game/Units/regulars");
            Assert.Equal(UnitKind.Regulars, regulars.Kind);
            Assert.Null(store.SourceOf(regulars));
            Assert.Throws<DataException>(() => store.Save(regulars));
            // Embedded with their .meta files, so the ids are the ones Forge gives them.
            Assert.Equal(DataStore.FromDirectory(Path.Combine(Repo(), "games", "CaravanWars.Sim", "Data")).Load<UnitDef>("Game/Units/regulars").Id, regulars.Id);
        }

        [Fact]
        public void TheGamePlaysWithTheStoreItIsGivenSoTheInspectorEditsWhatItUses()
        {
            var store = DataStore.FromDirectory(CopyOfCaravanData());
            try
            {
                CaravanData.Use(store);
                Assert.Same(store.Load<UnitDef>("Game/Units/regulars"), Rules.Of(UnitKind.Regulars));
                Assert.Same(store.Load<Doctrine>("Game/Doctrines/nashville"), Doctrine.Of("nashville"));
                Assert.Same(store.Load<Doctrine>("Game/Doctrines/rebels"), Doctrine.Rebels);
                var c = Campaign.StartTennessee();
                Assert.Same(Doctrine.Of("nashville"), c.Factions.First(f => f.Id == "nashville").Doctrine);
            }
            finally { CaravanData.Use(CaravanData.Embedded()); }
        }

        [Fact]
        public void BrokenDataIsRefusedWithReasonsAndChangesNothing()
        {
            var dir = CopyOfCaravanData();
            var before = Rules.Of(UnitKind.Tanks);
            File.Delete(Path.Combine(dir, "Units", "tanks.asset"));
            Assert.Contains("No data for Tanks units", Assert.Throws<DataException>(() => CaravanData.Use(DataStore.FromDirectory(dir))).Message);
            File.WriteAllText(Path.Combine(dir, "Units", "tanks.asset"), """{ "$type": "UnitDef", "Kind": "Tanks", "Powr": 95 }""");
            Assert.Contains("UnitDef has no field called 'Powr' (did you mean 'Power'?)", Assert.Throws<DataException>(() => CaravanData.Use(DataStore.FromDirectory(dir))).Message);
            File.WriteAllText(Path.Combine(dir, "Units", "tanks.asset"), """{ "$type": "UnitDef", "Kind": "Regulars" }""");
            Assert.Contains("are both Regulars", Assert.Throws<DataException>(() => CaravanData.Use(DataStore.FromDirectory(dir))).Message);
            Assert.Same(before, Rules.Of(UnitKind.Tanks));
        }
    }
}
