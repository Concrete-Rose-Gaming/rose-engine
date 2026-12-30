using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Rose.Net;

namespace Rose.Server;

public sealed record LoginOptions
{
    /// <summary>TCP port. Usually the same number as the game's UDP port. 0 picks a free one (see <see cref="LoginServer.Port"/>).</summary>
    public int Port { get; init; } = 7777;
    public string BindAddress { get; init; } = "0.0.0.0";
    public ulong ProtocolId { get; init; }
    /// <summary>The 32-byte secret shared with the zone servers that take this server's tokens.</summary>
    public byte[] TokenKey { get; init; } = [];
    /// <summary>Whether players can make accounts themselves.</summary>
    public bool NewAccounts { get; init; } = true;
    /// <summary>How long a player has to join with the token that signing in gave.</summary>
    public TimeSpan TokenLifetime { get; init; } = TimeSpan.FromMinutes(5);
    /// <summary>How long a remembered sign-in lasts, counted from the last time it was used.</summary>
    public TimeSpan SessionLifetime { get; init; } = TimeSpan.FromDays(30);
    /// <summary>Wrong passwords an account takes per minute, from anywhere, before it says to wait.</summary>
    public int WrongPasswordsPerMinute { get; init; } = 10;
    /// <summary>Requests one address may make per minute.</summary>
    public int RequestsPerMinute { get; init; } = 30;
    /// <summary>New accounts one address may make per hour.</summary>
    public int NewAccountsPerHour { get; init; } = 10;
}

/// <summary>
/// Makes accounts, checks passwords and hands out connect tokens, over TLS on a TCP port. It runs on threads of its own, so a
/// slow password check never holds up a zone's tick; the zone server only ever sees the token.
/// <para>
/// TLS uses a certificate that the server makes itself, and clients know it by its code (see <see cref="ServerAddress"/>), so a
/// server at home needs no domain name and nothing to renew.
/// </para>
/// </summary>
public sealed class LoginServer : IDisposable
{
    private const int MaxConnections = 200, MaxConnectionsPerAddress = 10, MaxSessions = 10;
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(15);
    /// <summary>What the password of a name that nobody has is checked against, so that the answer takes as long as for one that somebody has.</summary>
    private static readonly Lazy<string> NobodysPassword = new(() => Passwords.Hash(Passwords.Random()));

    private readonly IAccountStore _accounts;
    private readonly LoginOptions _options;
    private readonly X509Certificate2 _certificate;
    private readonly ConnectTokenAuthority _tokens;
    private readonly Lock _tokenGate = new();
    private readonly CancellationTokenSource _stop = new();
    /// <summary>Password checks at once: they are slow on purpose, and the zones need the other cores.</summary>
    private readonly SemaphoreSlim _hashing = new(Math.Max(1, Environment.ProcessorCount / 2));
    private readonly Limiter _requests, _newAccounts, _wrongPasswords;
    private readonly Dictionary<IPAddress, int> _open = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, string> _names = new();
    private int _openTotal, _waitingToHash;
    private TcpListener? _listener;

    /// <param name="accounts">Not disposed with the server.</param>
    /// <param name="certificate">From <see cref="LoadCertificate"/>.</param>
    public LoginServer(IAccountStore accounts, X509Certificate2 certificate, LoginOptions options)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(options);
        _accounts = accounts;
        _certificate = certificate;
        _options = options;
        _tokens = new ConnectTokenAuthority(options.TokenKey, options.ProtocolId);
        _requests = new Limiter(options.RequestsPerMinute, TimeSpan.FromMinutes(1));
        _newAccounts = new Limiter(options.NewAccountsPerHour, TimeSpan.FromHours(1));
        _wrongPasswords = new Limiter(options.WrongPasswordsPerMinute, TimeSpan.FromMinutes(1));
        Code = ServerAddress.CodeOf(certificate);
    }

    /// <summary>What clients know this server by.</summary>
    public string Code { get; }
    /// <summary>A player deleted their account, by its number. Raised on one of the login server's own threads.</summary>
    public event Action<ulong>? Deleted;
    /// <summary>Whose account that is, if they signed in since the server started.</summary>
    public string? NameOf(ulong account) => _names.GetValueOrDefault(account);
    public int Port => _listener is { } l ? ((IPEndPoint)l.LocalEndpoint).Port : 0;

    /// <summary>
    /// The server's certificate and its key, from a file; made the first time. Keep the file: a new one has a new code, and
    /// games that hold the old code won't talk to the server.
    /// </summary>
    public static X509Certificate2 LoadCertificate(string path)
    {
        if (!File.Exists(path))
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest($"CN={LoginWire.HostName}", key, HashAlgorithmName.SHA256);
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(100));
            ServerFiles.Replace(path, made.Export(X509ContentType.Pkcs12));
        }
        try { return X509CertificateLoader.LoadPkcs12(ServerFiles.ReadAll(path), null); }
        catch (CryptographicException ex) { throw new InvalidDataException($"{path} does not hold a server's certificate: {ex.Message}", ex); }
    }

    public void Start()
    {
        if (_listener is not null) return;
        if (!IPAddress.TryParse(_options.BindAddress, out var address)) throw new ArgumentException($"BindAddress '{_options.BindAddress}' is not an IP address");
        var listener = new TcpListener(address, _options.Port);
        try { listener.Start(); }
        catch (SocketException ex) { throw new InvalidOperationException($"Could not listen for sign-ins on TCP {_options.BindAddress}:{_options.Port} ({ex.Message})", ex); }
        _listener = listener;
        _ = Accept(listener);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        lock (_tokenGate) _tokens.Dispose();
    }

    private async Task Accept(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { continue; } // that one client went away while connecting
            _ = Serve(client);
        }
    }

    private async Task Serve(TcpClient client)
    {
        using var closing = client;
        if (client.Client.RemoteEndPoint is not IPEndPoint { Address: var from } || !Enter(from)) return;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(ConnectionTimeout);
            await using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, timeout.Token).ConfigureAwait(false);
            var request = await LoginWire.Read(tls, LoginJson.Default.LoginRequest, timeout.Token).ConfigureAwait(false);
            LoginReply reply;
            try { reply = await Answer(request, from, timeout.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error($"Sign-in failed on the server's side: {ex.GetType().Name}: {ex.Message}");
                reply = No(LoginResult.ServerError);
            }
            await LoginWire.Write(tls, reply, LoginJson.Default.LoginReply, timeout.Token).ConfigureAwait(false);
            await tls.ShutdownAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            // A client that went away, or something that is no client: port scanners knock on every open port all day.
            Log.Trace($"Sign-in from {from} came to nothing: {ex.Message}");
        }
        finally { Leave(from); }
    }

    private bool Enter(IPAddress from)
    {
        lock (_open)
        {
            var mine = _open.GetValueOrDefault(from);
            if (_openTotal >= MaxConnections || mine >= MaxConnectionsPerAddress) return false;
            _open[from] = mine + 1;
            _openTotal++;
            return true;
        }
    }

    private void Leave(IPAddress from)
    {
        lock (_open)
        {
            _openTotal--;
            if (--_open[from] == 0) _open.Remove(from);
        }
    }

    private static LoginReply No(LoginResult why, string? reason = null) => new() { Result = why, Reason = reason };

    private async Task<LoginReply> Answer(LoginRequest request, IPAddress from, CancellationToken cancel)
    {
        if (request.Version != LoginWire.Version || request.Protocol != _options.ProtocolId) return No(LoginResult.WrongGame);
        if (!_requests.Take(from)) return No(LoginResult.TooManyTries);
        return request.Action switch
        {
            LoginAction.Create => await Create(request, from, cancel).ConfigureAwait(false),
            LoginAction.SignIn => await WithPassword(request, cancel, SignIn).ConfigureAwait(false),
            LoginAction.Resume => Resume(request),
            LoginAction.SignOut => SignOut(request),
            LoginAction.ChangePassword => await ChangePassword(request, cancel).ConfigureAwait(false),
            LoginAction.Delete => await WithPassword(request, cancel, Delete).ConfigureAwait(false),
            _ => No(LoginResult.WrongGame),
        };
    }

    private async Task<LoginReply> Create(LoginRequest request, IPAddress from, CancellationToken cancel)
    {
        if (!_options.NewAccounts) return No(LoginResult.NoNewAccounts);
        if (!LoginRules.IsName(request.Name)) return No(LoginResult.BadName);
        if (!LoginRules.IsPassword(request.Password, request.Name)) return No(LoginResult.BadPassword);
        if (_accounts.Find(request.Name!) is not null) return No(LoginResult.NameTaken);
        if (!_newAccounts.Take(from)) return No(LoginResult.TooManyTries);
        if (await Slowly(() => Passwords.Hash(request.Password!), cancel).ConfigureAwait(false) is not { } hash) return No(LoginResult.Busy);
        var account = NewAccount(request.Name!, hash);
        if (!_accounts.Add(account)) return No(LoginResult.NameTaken);
        Log.Info($"New account {account.Name} ({account.Id})");
        return SignIn(account);
    }

    /// <summary>An account ready to be added, with an id of its own. Ids are random, so they say nothing about how many there are.</summary>
    public static Account NewAccount(string name, string passwordHash)
    {
        Span<byte> bytes = stackalloc byte[8];
        ulong id;
        do
        {
            RandomNumberGenerator.Fill(bytes);
            id = BitConverter.ToUInt64(bytes) >> 1;
        } while (id == 0);
        return new Account { Id = id, Name = name, Password = passwordHash, Created = DateTimeOffset.UtcNow };
    }

    private async Task<LoginReply> WithPassword(LoginRequest request, CancellationToken cancel, Func<Account, LoginReply> then)
    {
        if (!LoginRules.IsName(request.Name) || request.Password is not { Length: > 0 and <= LoginRules.MaxPassword }) return No(LoginResult.WrongNameOrPassword);
        var name = request.Name!.ToLowerInvariant();
        // Counted before the check, so that many tries at once can't all slip in under the limit.
        if (!_wrongPasswords.Take(name)) return No(LoginResult.TooManyTries);
        var account = _accounts.Find(name);
        var stored = account?.Password ?? NobodysPassword.Value;
        if (await Slowly(() => Passwords.Matches(request.Password, stored) ? "yes" : "no", cancel).ConfigureAwait(false) is not { } matches) return No(LoginResult.Busy);
        if (account is null || matches != "yes") return No(LoginResult.WrongNameOrPassword);
        _wrongPasswords.Forget(name);
        // Only someone with the password hears that the account is banned.
        return account.Banned is { } why ? No(LoginResult.Banned, why) : then(account);
    }

    /// <summary>Run a password check when a core is free for it. Null if too many others are waiting already.</summary>
    private async Task<string?> Slowly(Func<string> work, CancellationToken cancel)
    {
        if (Interlocked.Increment(ref _waitingToHash) > 50)
        {
            Interlocked.Decrement(ref _waitingToHash);
            return null;
        }
        try
        {
            await _hashing.WaitAsync(cancel).ConfigureAwait(false);
            try { return work(); }
            finally { _hashing.Release(); }
        }
        finally { Interlocked.Decrement(ref _waitingToHash); }
    }

    private LoginReply SignIn(Account account)
    {
        var now = DateTimeOffset.UtcNow;
        var (session, hash) = SessionText.New(account.Name);
        // Oldest first out: a player with more machines than this signs in again on one of them.
        var signedIn = _accounts.Change(account.Name, a => a with
        {
            LastSignIn = now,
            Sessions = [.. a.Sessions.Where(s => s.Expires > now).TakeLast(MaxSessions - 1), new AccountSession(hash, now + _options.SessionLifetime)],
        });
        return signedIn ? Welcome(account, session) : No(LoginResult.WrongNameOrPassword);
    }

    private LoginReply Welcome(Account account, string session)
    {
        string token;
        _names[account.Id] = account.Name;
        lock (_tokenGate) token = _tokens.Issue(account.Id, _options.TokenLifetime).Encode();
        return new LoginReply { Token = token, Session = session, Name = account.Name };
    }

    private LoginReply Resume(LoginRequest request)
    {
        var now = DateTimeOffset.UtcNow;
        if (!SessionText.TryRead(request.Session, out var name, out var hash) || _accounts.Find(name) is not { } account
            || !account.Sessions.Any(s => s.Hash == hash && s.Expires > now)) return No(LoginResult.SessionEnded);
        if (account.Banned is { } why) return No(LoginResult.Banned, why);
        var kept = _accounts.Change(name, a => a with
        {
            LastSignIn = now,
            Sessions = [.. a.Sessions.Where(s => s.Expires > now).Select(s => s.Hash == hash ? s with { Expires = now + _options.SessionLifetime } : s)],
        });
        return kept ? Welcome(account, request.Session!) : No(LoginResult.SessionEnded);
    }

    private LoginReply SignOut(LoginRequest request)
    {
        if (SessionText.TryRead(request.Session, out var name, out var hash))
            _accounts.Change(name, a => a with { Sessions = [.. a.Sessions.Where(s => s.Hash != hash)] });
        return new LoginReply();
    }

    private async Task<LoginReply> ChangePassword(LoginRequest request, CancellationToken cancel)
    {
        if (!LoginRules.IsPassword(request.NewPassword, request.Name)) return No(LoginResult.BadPassword);
        Account? account = null;
        var reply = await WithPassword(request, cancel, a => { account = a; return new LoginReply(); }).ConfigureAwait(false);
        if (account is null) return reply;
        if (await Slowly(() => Passwords.Hash(request.NewPassword!), cancel).ConfigureAwait(false) is not { } hash) return No(LoginResult.Busy);
        _accounts.Change(account.Name, a => a with { Password = hash, Sessions = [] });
        Log.Info($"{account.Name} changed their password");
        return SignIn(account);
    }

    private LoginReply Delete(Account account)
    {
        _accounts.Remove(account.Name);
        Log.Info($"{account.Name} ({account.Id}) deleted their account");
        _names.TryRemove(account.Id, out _);
        Deleted?.Invoke(account.Id);
        return new LoginReply();
    }

    /// <summary>Counts per address or name over a stretch of time. Safe from several threads.</summary>
    private sealed class Limiter(int most, TimeSpan per)
    {
        private readonly Dictionary<object, (long Since, int Count)> _counts = new();
        private long _tidied = Environment.TickCount64;

        /// <summary>Count one more. False if that is too many.</summary>
        public bool Take(object who)
        {
            var now = Environment.TickCount64;
            lock (_counts)
            {
                if (now - _tidied > per.TotalMilliseconds)
                {
                    _tidied = now;
                    foreach (var (key, c) in _counts)
                        if (now - c.Since >= per.TotalMilliseconds) _counts.Remove(key);
                }
                var mine = _counts.TryGetValue(who, out var old) && now - old.Since < per.TotalMilliseconds ? old : (Since: now, Count: 0);
                _counts[who] = (mine.Since, mine.Count + 1);
                return mine.Count < most;
            }
        }

        public void Forget(object who)
        {
            lock (_counts) _counts.Remove(who);
        }
    }
}
