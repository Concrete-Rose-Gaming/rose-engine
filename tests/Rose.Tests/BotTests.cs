using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>Bots that fill a server and say how it held up.</summary>
[Collection("network")]
public sealed class BotTests
{
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();

    private NetServerOptions Options(int most = 100) => new() { Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key, MaxClients = most, TickRate = PlayerMovement.TickRate };

    private BotReport Fill(IZoneHost host, int count)
    {
        using (host)
        {
            using var stop = new CancellationTokenSource();
            var server = Task.Run(() => host.Run(new HeadlessOptions { TickRate = PlayerMovement.TickRate }, cancel: stop.Token));
            while (host.Net.Port == 0 || !host.Net.IsRunning) Thread.Sleep(5);
            try { return SandboxZone.RunBots(new BotOptions { Port = host.Net.Port, Count = count, Seconds = 1.5, JoinPerSecond = 100, ProtocolId = SandboxZone.ProtocolId, TokenKey = _key }, default); }
            finally
            {
                stop.Cancel();
                server.Wait();
            }
        }
    }

    [Fact]
    public void BotsPlayAndReport()
    {
        var report = Fill(SandboxZone.Create(Options(), 4), 20);
        Assert.Equal((20, 0), (report.Joined, report.Dropped));
        Assert.True(report.AverageSnapshots > 0.5, report.ToString()); // a busy test machine may well be slower than a server
        Assert.True(report.InKBPerSecond > report.OutKBPerSecond && report.OutKBPerSecond > 0, report.ToString());
        Assert.True(report.AverageThingsSeen >= 20, report.ToString());
    }

    [Fact]
    public void AFullServerIsNotCalledGood()
    {
        var report = Fill(SandboxZone.Create(Options(most: 3), 4), 5);
        Assert.Equal(3, report.Joined);
        Assert.False(report.Good);
        Assert.Contains("server is full", report.ToString());
    }

    [Fact]
    public void BotsFillRoomsOneAfterAnother()
    {
        var lobby = SandboxZone.CreateLobby(Options(), new LobbyOptions { RoomSize = 4 }, 4);
        var most = 0;
        lobby.Net.Connected += _ => most = Math.Max(most, lobby.RoomCount);
        lobby.Net.Disconnected += (_, _) => most = Math.Max(most, lobby.RoomCount);
        var report = Fill(lobby, 10);
        Assert.Equal((10, 0), (report.Joined, report.Dropped));
        Assert.Equal(3, most);
        // Each sees its own room only: four players at most, the ring of 4, the hero and the wanderers.
        Assert.InRange(report.AverageThingsSeen, 8, 14);
    }
}
