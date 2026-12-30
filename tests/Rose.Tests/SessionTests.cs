namespace Rose.Tests;

/// <summary>What a program leaves behind when something goes wrong. In one collection with nobody, because the log is everybody's.</summary>
[Collection("log")]
public sealed class SessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Directory.CreateTempSubdirectory("rose-session-").FullName, "Logs");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_folder)!, recursive: true);

    [Fact]
    public void AReportHasTheErrorAndWhatWasLoggedBefore()
    {
        using var session = new Session(_folder, "A game");
        Assert.False(session.EndedBadly);
        for (var i = 0; i < 500; i++) Log.Warn($"message {i}.");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string text;
        try { throw new InvalidOperationException($"{home}/game is broken"); }
        catch (InvalidOperationException ex) { text = File.ReadAllText(session.Report(ex)!); }
        Assert.Contains("A game had to stop", text);
        Assert.Contains($"Rose Engine {EngineVersion.Number}", text);
        Assert.Contains("InvalidOperationException: ~/game is broken", text);
        Assert.Contains(nameof(AReportHasTheErrorAndWhatWasLoggedBefore), text); // where it happened
        Assert.Contains("message 0.", text);
        Assert.Contains("message 499.", text);
        Assert.DoesNotContain("message 200.", text);
        if (home.Length > 3) Assert.DoesNotContain(home, text);
    }

    [Fact]
    public void ItKnowsWhetherTheLastTimeEndedWell()
    {
        using (new Session(_folder, "A game")) Log.Warn("the first time");
        // As if it was killed: nobody says that it is the end.
        using (var second = new Session(_folder, "A game"))
        {
            Assert.False(second.EndedBadly);
            Assert.Contains("the first time", File.ReadAllText(Path.Combine(_folder, "log before.txt")));
            // Another one beside it leaves its log alone.
            using (var beside = new Session(_folder, "A game")) Assert.False(beside.EndedBadly);
            Log.Warn("still there");
            Assert.Contains("still there", File.ReadAllText(Path.Combine(_folder, "log.txt")));
        }
        var log = Path.Combine(_folder, "log.txt");
        File.WriteAllLines(log, File.ReadAllLines(log)[..^1]);
        using var third = new Session(_folder, "A game");
        Assert.True(third.EndedBadly);
    }

    [Fact]
    public void OnlyTheNewestReportsStay()
    {
        using var session = new Session(_folder, "A game");
        for (var i = 10; i < 25; i++) File.WriteAllText(Path.Combine(_folder, $"crash 2020-01-{i} 00-00-00.txt"), "");
        var newest = session.Report(new InvalidOperationException("now"));
        var left = Directory.GetFiles(_folder, "crash *.txt");
        Assert.Equal(10, left.Length);
        Assert.Contains(newest, left);
        Assert.DoesNotContain(left, f => f.Contains("2020-01-10", StringComparison.Ordinal));
    }
}
