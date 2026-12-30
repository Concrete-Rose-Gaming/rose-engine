using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>The page that shows how a server is doing.</summary>
[Collection("network")]
public sealed class StatusTests
{
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();

    /// <summary>Ask the page for something as a browser does, and give the whole answer.</summary>
    private static string Ask(IPEndPoint at, string path, string host = "localhost", string method = "GET")
    {
        using var client = new TcpClient();
        client.Connect(at);
        client.ReceiveTimeout = 5000;
        var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes($"{method} {path} HTTP/1.1\r\nHost: {host}:{at.Port}\r\n\r\n"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static StatusServer Open(StatusBoard board)
    {
        var page = new StatusServer(board, new IPEndPoint(IPAddress.Loopback, 0));
        page.Start();
        return page;
    }

    private IZoneHost Lobby() => SandboxZone.CreateLobby(
        new NetServerOptions { Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key, MaxClients = 50, TickRate = PlayerMovement.TickRate },
        new LobbyOptions { RoomSize = 4 }, 4);

    [Fact]
    public async Task ThePageTellsWhoIsOnAndHowItGoes()
    {
        using var host = Lobby();
        var board = new StatusBoard(host, "test server", 50, PlayerMovement.TickRate, account => "Player of " + account);
        using var page = Open(board);
        using var stop = new CancellationTokenSource();
        // On threads of their own, as in a real server: the page answers on the shared ones, and with few of those it would wait for these to end.
        var server = Task.Factory.StartNew(() => host.Run(new HeadlessOptions { TickRate = PlayerMovement.TickRate }, _ => board.Update(), stop.Token), TaskCreationOptions.LongRunning);
        while (host.Net.Port == 0 || !host.Net.IsRunning) Thread.Sleep(5);
        // They play until everything is asked, however slow this machine is.
        using var leave = new CancellationTokenSource();
        var bots = Task.Factory.StartNew(() => SandboxZone.RunBots(new BotOptions { Port = host.Net.Port, Count = 6, Seconds = 300, JoinPerSecond = 100, ProtocolId = SandboxZone.ProtocolId, TokenKey = _key }, leave.Token), TaskCreationOptions.LongRunning);
        try
        {
            // The first look at somebody has no traffic to compare with yet, and a room has nothing in it until its game starts, so wait for one with both.
            Assert.True(SpinWait.SpinUntil(() => board.Now is { Players: 6, RoomsPlaying: 2 } s && s.Who.All(p => p is { OutKB: > 0, Room: not null }), 10_000));
            var answer = Ask(page.EndPoint, "/status.json");
            Assert.StartsWith("HTTP/1.1 200 OK", answer);
            using var json = JsonDocument.Parse(answer[(answer.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
            var now = json.RootElement.GetProperty("now");
            Assert.Equal("test server", now.GetProperty("server").GetString());
            Assert.Equal((6, 50, 2), (now.GetProperty("players").GetInt32(), now.GetProperty("maxPlayers").GetInt32(), now.GetProperty("rooms").GetInt32()));
            Assert.True(now.GetProperty("things").GetInt32() > 6);
            Assert.True(now.GetProperty("tickMs").GetDouble() > 0);
            Assert.True(json.RootElement.GetProperty("history").GetArrayLength() > 0);
            var who = now.GetProperty("who")[0];
            Assert.Equal("Player of " + who.GetProperty("account").GetString(), who.GetProperty("name").GetString());
            Assert.DoesNotContain("127.0.0.1", answer); // players' addresses are nobody's business
            Assert.Contains("\nrose_players 6\n", Ask(page.EndPoint, "/metrics"));
        }
        finally
        {
            leave.Cancel();
            await bots;
            Assert.True(SpinWait.SpinUntil(() => board.Now.Players == 0, 5000));
            stop.Cancel();
            await server;
        }
    }

    [Fact]
    public void ThePageOnlyShows()
    {
        using var host = Lobby();
        using var page = Open(new StatusBoard(host, "test server", 50, 20));
        Assert.Contains("<!DOCTYPE html>", Ask(page.EndPoint, "/"));
        Assert.StartsWith("HTTP/1.1 200", Ask(page.EndPoint, "/", "127.0.0.1"));
        Assert.StartsWith("HTTP/1.1 200", Ask(page.EndPoint, "/", "[::1]"));
        Assert.StartsWith("HTTP/1.1 404", Ask(page.EndPoint, "/server.key"));
        Assert.StartsWith("HTTP/1.1 405", Ask(page.EndPoint, "/", method: "POST"));
        Assert.StartsWith("HTTP/1.1 403", Ask(page.EndPoint, "/status.json", "somewhere.example"));
        using var other = new StatusServer(new StatusBoard(host, "another", 50, 20), page.EndPoint);
        Assert.Contains("Could not open the status page", Assert.Throws<InvalidOperationException>(other.Start).Message);
    }

    [Fact]
    public void ItSaysWhatNeedsALook()
    {
        var fine = new ServerStatus { Players = 3, MaxPlayers = 10, TickBudgetMs = 50, TickMs = 2, SlowestTickMs = 9 };
        Assert.Null(fine.Trouble);
        Assert.Equal("the server is full", (fine with { Players = 10 }).Trouble);
        Assert.Equal("a tick took 80 ms of the 50 there are", (fine with { SlowestTickMs = 80 }).Trouble);
        Assert.Equal("what players have can't be saved", (fine with { SavesFailing = true, SlowestTickMs = 80 }).Trouble);
    }
}
