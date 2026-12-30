using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Rose.Net;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>Real TLS over loopback: making accounts, signing in, and joining a zone with what that gives.</summary>
[Collection("network")]
public sealed class AccountTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rose-accounts").FullName;
    private readonly byte[] _key = ConnectTokenAuthority.NewSecretKey();
    private readonly AccountFolder _accounts;
    private readonly List<IDisposable> _open = new();
    private LoginServer _server;

    public AccountTests()
    {
        _accounts = new AccountFolder(_folder);
        _server = Serve(new LoginOptions());
    }

    public void Dispose()
    {
        for (var i = _open.Count - 1; i >= 0; i--) _open[i].Dispose();
        Directory.Delete(_folder, true);
    }

    private LoginServer Serve(LoginOptions options)
    {
        var server = new LoginServer(_accounts, LoginServer.LoadCertificate(Path.Combine(_folder, "login.pfx")), options with
        {
            Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key,
        });
        _open.Add(server);
        server.Start();
        return _server = server;
    }

    private ServerAddress Address => new("127.0.0.1", _server.Port, _server.Code);
    private LoginClient Client => new(Address, SandboxZone.ProtocolId);

    [Fact]
    public async Task APlayerMakesAnAccountAndComesBack()
    {
        var made = await Client.CreateAccountAsync("Eddie", "correct horse");
        Assert.True(made.Ok, made.Text);
        Assert.Equal("Eddie", made.Name);
        Assert.NotNull(made.Token);

        // The name works however it is typed, and the token names the account.
        var back = await Client.SignInAsync("eDDIE", "correct horse");
        Assert.True(back.Ok, back.Text);
        Assert.Equal("Signed in as Eddie", back.Text);
        using var authority = new ConnectTokenAuthority(_key, SandboxZone.ProtocolId);
        Assert.True(authority.TryOpen(back.Token!.Sealed, back.Token.ExpiresUnixSeconds, DateTimeOffset.UtcNow, out var data, out _));
        Assert.Equal(_accounts.Find("eddie")!.Id, data.AccountId);

        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.SignInAsync("Eddie", "correct hors")).Result);
        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.SignInAsync("Nobody", "correct horse")).Result);
        Assert.Equal(LoginResult.NameTaken, (await Client.CreateAccountAsync("EDDIE", "something else")).Result);

        // Nothing on the disk gives the password away.
        var file = File.ReadAllText(Path.Combine(_folder, "player-eddie.json"));
        Assert.DoesNotContain("horse", file);
        Assert.DoesNotContain(made.Session!.Split('.')[1], file);
    }

    [Fact]
    public async Task ARememberedSignInWorksUntilItIsEnded()
    {
        var made = await Client.CreateAccountAsync("Eddie", "correct horse");
        var other = await Client.SignInAsync("Eddie", "correct horse");
        Assert.True((await Client.ResumeAsync(made.Session!)).Ok);

        Assert.True((await Client.SignOutAsync(made.Session!)).Ok);
        Assert.Equal(LoginResult.SessionEnded, (await Client.ResumeAsync(made.Session!)).Result);
        Assert.True((await Client.ResumeAsync(other.Session!)).Ok);

        var changed = await Client.ChangePasswordAsync("Eddie", "correct horse", "battery staple");
        Assert.True(changed.Ok, changed.Text);
        Assert.Equal(LoginResult.SessionEnded, (await Client.ResumeAsync(other.Session!)).Result);
        Assert.True((await Client.ResumeAsync(changed.Session!)).Ok);
        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.SignInAsync("Eddie", "correct horse")).Result);
        Assert.True((await Client.SignInAsync("Eddie", "battery staple")).Ok);

        foreach (var nonsense in new[] { "", "Eddie", "Eddie.", "Eddie.abc", "../eddie." + new string('A', 43), "Eddie." + new string('A', 43) })
            Assert.Equal(LoginResult.SessionEnded, (await Client.ResumeAsync(nonsense)).Result);

        Serve(new LoginOptions { SessionLifetime = TimeSpan.FromMilliseconds(1) });
        var brief = await Client.SignInAsync("Eddie", "battery staple");
        await Task.Delay(20);
        Assert.Equal(LoginResult.SessionEnded, (await Client.ResumeAsync(brief.Session!)).Result);
    }

    [Fact]
    public async Task OnlySoManyRememberedSignInsAreKept()
    {
        var first = await Client.CreateAccountAsync("Eddie", "correct horse");
        LoginAnswer last = first;
        for (var i = 0; i < 10; i++) last = await Client.SignInAsync("Eddie", "correct horse");
        Assert.Equal(10, _accounts.Find("Eddie")!.Sessions.Count);
        Assert.Equal(LoginResult.SessionEnded, (await Client.ResumeAsync(first.Session!)).Result);
        Assert.True((await Client.ResumeAsync(last.Session!)).Ok);
    }

    [Theory]
    [InlineData("ab", "good password", LoginResult.BadName)]
    [InlineData("1abc", "good password", LoginResult.BadName)]
    [InlineData("a/../b", "good password", LoginResult.BadName)]
    [InlineData("naïve", "good password", LoginResult.BadName)]
    [InlineData("abcdefghijklmnopqrstu", "good password", LoginResult.BadName)]
    [InlineData("Eddie", "short", LoginResult.BadPassword)]
    [InlineData("EddieEddie", "eddieeddie", LoginResult.BadPassword)]
    public async Task BadNamesAndPasswordsAreTurnedDown(string name, string password, LoginResult expected) =>
        Assert.Equal(expected, (await Client.CreateAccountAsync(name, password)).Result);

    [Fact]
    public async Task ABannedPlayerHearsWhyAndAnotherDoesNot()
    {
        var made = await Client.CreateAccountAsync("Eddie", "correct horse");
        Assert.True(_accounts.Change("eddie", a => a with { Banned = "stole a horse" }));
        var refused = await Client.SignInAsync("Eddie", "correct horse");
        Assert.Equal(LoginResult.Banned, refused.Result);
        Assert.Equal("This account is banned: stole a horse", refused.Text);
        Assert.Equal(LoginResult.Banned, (await Client.ResumeAsync(made.Session!)).Result);
        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.SignInAsync("Eddie", "a guess")).Result);
    }

    [Fact]
    public async Task ADeletedAccountIsGone()
    {
        await Client.CreateAccountAsync("Eddie", "correct horse");
        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.DeleteAccountAsync("Eddie", "a guess")).Result);
        Assert.True((await Client.DeleteAccountAsync("Eddie", "correct horse")).Ok);
        Assert.Null(_accounts.Find("Eddie"));
        Assert.Equal(LoginResult.WrongNameOrPassword, (await Client.SignInAsync("Eddie", "correct horse")).Result);
    }

    [Fact]
    public async Task GuessingStopsBeingAnswered()
    {
        await Client.CreateAccountAsync("Eddie", "correct horse");
        Serve(new LoginOptions { WrongPasswordsPerMinute = 3 });
        // All at once, so that none can slip in before the others are counted.
        var guesses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Client.SignInAsync("Eddie", $"guess {i}")));
        Assert.Equal(3, guesses.Count(g => g.Result == LoginResult.WrongNameOrPassword));
        Assert.Equal(3, guesses.Count(g => g.Result == LoginResult.TooManyTries));

        Serve(new LoginOptions { RequestsPerMinute = 2 });
        await Client.ResumeAsync("x");
        await Client.ResumeAsync("x");
        Assert.Equal(LoginResult.TooManyTries, (await Client.ResumeAsync("x")).Result);

        Serve(new LoginOptions { NewAccountsPerHour = 1 });
        Assert.True((await Client.CreateAccountAsync("Anna", "correct horse")).Ok);
        Assert.Equal(LoginResult.TooManyTries, (await Client.CreateAccountAsync("Bella", "correct horse")).Result);

        Serve(new LoginOptions { NewAccounts = false });
        Assert.Equal(LoginResult.NoNewAccounts, (await Client.CreateAccountAsync("Clara", "correct horse")).Result);
        Assert.True((await Client.SignInAsync("Anna", "correct horse")).Ok);
    }

    [Fact]
    public async Task AClientTalksOnlyToTheServerItKnows()
    {
        var imposter = new LoginClient(Address with { Code = new string('0', ServerAddress.CodeLength) }, SandboxZone.ProtocolId);
        var answer = await imposter.CreateAccountAsync("Eddie", "correct horse");
        Assert.Equal(LoginResult.Unreachable, answer.Result);
        Assert.Contains("another server", answer.Text);
        Assert.Null(_accounts.Find("Eddie"));

        Assert.Equal(LoginResult.WrongGame, (await new LoginClient(Address, 42).SignInAsync("Eddie", "correct horse")).Result);

        var address = Address;
        _server.Dispose();
        Assert.Equal(LoginResult.Unreachable, (await new LoginClient(address, SandboxZone.ProtocolId).SignInAsync("Eddie", "correct horse")).Result);
    }

    [Fact]
    public async Task NonsenseOnThePortDoesNoHarm()
    {
        using (var plain = new TcpClient())
        {
            await plain.ConnectAsync("127.0.0.1", _server.Port);
            await plain.GetStream().WriteAsync("GET / HTTP/1.1\r\n\r\n"u8.ToArray());
        }
        foreach (var message in new[] { "{}", "[1,2", "{\"Action\":99,\"Version\":1}", "null" })
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync("127.0.0.1", _server.Port);
            await using var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await tls.AuthenticateAsClientAsync("rose-login");
            var json = Encoding.UTF8.GetBytes(message);
            await tls.WriteAsync(BitConverter.GetBytes(json.Length).Concat(json).ToArray());
            await tls.FlushAsync();
        }
        Assert.True((await Client.CreateAccountAsync("Eddie", "correct horse")).Ok);
    }

    [Fact]
    public void AddressesAreReadAsTheServerPrintsThem()
    {
        Assert.Equal(ServerAddress.CodeLength, _server.Code.Length);
        Assert.True(ServerAddress.TryParse($" play.example.com:7777#{_server.Code.ToLowerInvariant()} ", out var address));
        Assert.Equal(new ServerAddress("play.example.com", 7777, _server.Code), address);
        Assert.True(ServerAddress.TryParse(address.ToString(), out var same));
        Assert.Equal(address, same);
        foreach (var bad in new[] { null, "", "host:7777", $"host#{_server.Code}", $"host:0#{_server.Code}", $":7777#{_server.Code}", "host:7777#ABC", "host:7777#" + new string('U', 26) })
            Assert.False(ServerAddress.TryParse(bad, out _), bad);

        // The code stays the same for as long as the file does.
        using var again = LoginServer.LoadCertificate(Path.Combine(_folder, "login.pfx"));
        Assert.Equal(_server.Code, ServerAddress.CodeOf(again));
    }

    [Fact]
    public void ChangesFromSeveralPlacesAreAllKept()
    {
        Assert.True(_accounts.Add(LoginServer.NewAccount("Eddie", "0")));
        Assert.False(_accounts.Add(LoginServer.NewAccount("eddie", "0")));
        using var elsewhere = new AccountFolder(_folder);
        Parallel.For(0, 40, i => Assert.True((i % 2 == 0 ? _accounts : elsewhere).Change("Eddie", a => a with { Password = (int.Parse(a.Password) + 1).ToString() })));
        Assert.Equal("40", _accounts.Find("Eddie")!.Password);
        Assert.Equal(["Eddie"], _accounts.All().Select(a => a.Name));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_folder, "player-eddie.json")));
    }

    [Fact]
    public async Task AnAccountPlaysFromOnePlaceAtATime()
    {
        using var zone = SandboxZone.Create(new NetServerOptions
        {
            Port = 0, BindAddress = "127.0.0.1", ProtocolId = SandboxZone.ProtocolId, TokenKey = _key, OneSessionPerAccount = true,
        }, 4);
        zone.Start();
        var order = new List<string>();
        zone.Net.Connected += c => order.Add($"+{c.ClientId}");
        zone.Net.Disconnected += (c, _) => order.Add($"-{c.ClientId}");

        var made = await Client.CreateAccountAsync("Eddie", "correct horse");
        var again = await Client.ResumeAsync(made.Session!);
        var friend = await Client.CreateAccountAsync("Friend", "correct horse");
        using var first = Join(zone, made.Token!);
        using var other = Join(zone, friend.Token!);
        using var second = Join(zone, again.Token!);
        Assert.True(Until(zone, [first, other, second], () => first.State == NetClientState.Disconnected));
        Assert.Equal(NetRefusal.AccountInUse, first.Refusal);
        Assert.Equal(NetClientState.Connected, second.State);
        Assert.Equal(NetClientState.Connected, other.State);
        Assert.Equal(["+1", "+2", "-1", "+3"], order); // gone before it is back
        Assert.Equal(2, zone.PlayerCount);
    }

    private static NetClient Join(ZoneServer<PlayerInput> zone, ConnectToken token)
    {
        var client = new NetClient(SandboxSimulation.CreateSchema(), SandboxZone.CreateRpcSchema(), new World(), new NetClientOptions { ProtocolId = SandboxZone.ProtocolId });
        client.Connect("127.0.0.1", zone.Net.Port, token);
        Assert.True(Until(zone, [client], () => client.State == NetClientState.Connected), client.DisconnectReason);
        return client;
    }

    private static bool Until(ZoneServer<PlayerInput> zone, NetClient[] clients, Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++)
        {
            zone.Net.Poll();
            foreach (var c in clients) c.Poll();
            Thread.Sleep(2);
        }
        return done();
    }
}
