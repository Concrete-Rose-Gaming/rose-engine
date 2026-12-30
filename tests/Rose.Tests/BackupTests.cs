using System.Globalization;
using Rose.Server;

namespace Rose.Tests;

/// <summary>Copies of a server's accounts and of what players have.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("rose-backup-").FullName;
    private string Accounts => Path.Combine(_root, "accounts");
    private string Folder => Path.Combine(_root, "backups");

    public BackupTests()
    {
        using var accounts = new AccountFolder(Accounts);
        accounts.Add(new Account { Id = 1, Name = "Alice", Password = "x", Created = DateTimeOffset.UnixEpoch });
        accounts.Add(new Account { Id = 2, Name = "Bob", Password = "y", Created = DateTimeOffset.UnixEpoch });
        LoginServer.LoadCertificate(Path.Combine(Accounts, "login.pfx")).Dispose();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ABackupPutsEverythingBack()
    {
        using (var saves = new PlayerFolder(PlayerFolder.Of(Accounts))) saves.Save(new Dictionary<ulong, string> { [1] = "{\"Gold\": 5}" });
        var backup = new Backups(Accounts, Folder).Make();
        var before = File.ReadAllBytes(Path.Combine(Accounts, "login.pfx"));

        // Never over accounts that are there.
        Assert.Contains("has accounts in it", Assert.Throws<IOException>(() => Backups.Restore(backup, Accounts)).Message);
        var again = Path.Combine(_root, "again");
        Backups.Restore(backup, again);
        using var accounts = new AccountFolder(again);
        Assert.Equal(["Alice", "Bob"], accounts.All().Select(a => a.Name));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(again, "login.pfx"))); // so the server's address stays the same
        using var restored = new PlayerFolder(PlayerFolder.Of(again));
        Assert.Equal("{\"Gold\": 5}", restored.Load(1));
        Assert.Null(restored.Load(2));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(backup));
    }

    [Fact]
    public void WhatChangesHandsIsNeverInABackupTwice()
    {
        using var saves = new PlayerFolder(PlayerFolder.Of(Accounts));
        void Share(int alice) => saves.Save(new Dictionary<ulong, string>
        {
            [1] = alice.ToString(CultureInfo.InvariantCulture), [2] = (100 - alice).ToString(CultureInfo.InvariantCulture),
        });
        Share(50);
        using var stop = new CancellationTokenSource();
        var trading = new Thread(() => { for (var i = 0; !stop.IsCancellationRequested; i++) Share(i % 101); });
        trading.Start();
        try
        {
            var backups = new Backups(Accounts, Folder);
            for (var i = 0; i < 15; i++)
            {
                var to = Path.Combine(_root, "copy" + i);
                Backups.Restore(backups.Make(), to);
                using var copy = new PlayerFolder(PlayerFolder.Of(to));
                Assert.Equal(100, int.Parse(copy.Load(1)!, CultureInfo.InvariantCulture) + int.Parse(copy.Load(2)!, CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            stop.Cancel();
            trading.Join();
        }
    }

    [Fact]
    public void OnlyOldBackupsAreCleanedUp()
    {
        Directory.CreateDirectory(Folder);
        for (var day = 10; day < 30; day++) File.WriteAllText(Path.Combine(Folder, $"rose-2020-01-{day}-120000.zip"), "");
        var mine = Path.Combine(Folder, "rose-before-the-big-update.zip");
        File.WriteAllText(mine, "");
        var backups = new Backups(Accounts, Folder);
        var made = backups.Make();
        var all = backups.All();
        Assert.Equal(Backups.Most, all.Count);
        Assert.Equal(made, all[^1]);
        Assert.EndsWith("rose-2020-01-17-120000.zip", all[0]);
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void ARunningServerMakesOneWhenItIsDue()
    {
        var backups = new Backups(Accounts, Folder);
        using (backups.EveryDay()) Assert.True(SpinWait.SpinUntil(() => backups.All().Count == 1, 15_000));
    }
}
