using Rose.Editor;

namespace Rose.Tests;

/// <summary>What was not saved when the editor ended is there again the next time.</summary>
public sealed class UnsavedWorkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-unsaved-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Work(string folder, bool goesOn = false) : IUnsavedWork
    {
        public readonly Dictionary<string, string> Texts = new();
        public int Written;
        public string Folder => folder;
        public bool Unsaved => Texts.Count > 0;
        public bool GoesOnWhilePlaying => goesOn;
        public void Save() => Texts.Clear();
        public void Discard() => Texts.Clear();
        public IEnumerable<Unkept> Changes() => Texts.Select(t => new Unkept(t.Key, t.Value, () => { Written++; return t.Value; }));
        public string NameOf(Found found) => found.File;
        public void BringBack(Found found) => Texts[found.File] = File.ReadAllText(found.Path) is "broken" ? throw new InvalidDataException("broken") : File.ReadAllText(found.Path);
    }

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (InvalidDataException) { return false; }
    }

    private string[] Files => Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void AllKindsComeBackAfterACrash()
    {
        var (scene, code) = (new Work("Scenes"), new Work("Code", goesOn: true));
        var keeper = new UnsavedKeeper(_folder, [scene, code]);
        scene.Texts["main.scene"] = "a";
        code.Texts[Path.Combine("Scripts", "Shop.cs")] = "b";
        code.Texts["Other.cs"] = "c";
        keeper.Keep();
        keeper.Keep();
        Assert.Equal((1, 2), (scene.Written, code.Written)); // the second time nothing had changed
        Assert.Equal(["Code/Other.cs", "Code/Scripts/Shop.cs", "Scenes/main.scene"], Files);

        // Here it ends. The next one finds it all, and keeps nothing of its own until somebody has said what to do with it.
        (scene, code) = (new Work("Scenes"), new Work("Code", goesOn: true));
        keeper = new UnsavedKeeper(_folder, [scene, code]);
        keeper.Look();
        Assert.Equal(3, keeper.Found.Count());
        keeper.Keep();
        Assert.Equal(3, Files.Length);
        keeper.BringBack(Try);
        Assert.Empty(keeper.Found);
        Assert.Equal(("a", "b"), (scene.Texts["main.scene"], code.Texts[Path.Combine("Scripts", "Shop.cs")]));

        // Still not saved, so still kept.
        keeper.Keep();
        Assert.Equal(3, Files.Length);
        code.Save();
        keeper.Keep();
        Assert.Equal(["Scenes/main.scene"], Files);
        scene.Discard();
        keeper.Keep(playing: true);
        Assert.Empty(Files);
    }

    [Fact]
    public void WhatCannotComeBackHoldsUpNothingElse()
    {
        var first = new Work("Code");
        first.Texts["a.cs"] = "broken";
        first.Texts["b.cs"] = "fine";
        new UnsavedKeeper(_folder, [first]).Keep();
        var work = new Work("Code");
        var keeper = new UnsavedKeeper(_folder, [work]);
        keeper.Look();
        keeper.BringBack(Try);
        Assert.Equal(["a.cs"], keeper.Found);
        Assert.Equal(["b.cs"], work.Texts.Keys);
        keeper.Forget();
        Assert.Equal(["Code/b.cs"], Files);
    }

    [Fact]
    public void WhilePlayingOnlyWhatTheGameLeavesAloneIsKept()
    {
        var (data, code) = (new Work("Data"), new Work("Code", goesOn: true));
        var keeper = new UnsavedKeeper(_folder, [data, code]);
        data.Texts["gold.json"] = "before";
        keeper.Keep();
        data.Texts["gold.json"] = "changed by the game";
        code.Texts["Shop.cs"] = "b";
        keeper.Keep(playing: true);
        Assert.Equal(["Code/Shop.cs", "Data/gold.json"], Files);
        Assert.Equal("before", File.ReadAllText(Path.Combine(_folder, "Data", "gold.json")));
    }
}
