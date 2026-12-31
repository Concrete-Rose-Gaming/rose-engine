using System.Buffers.Binary;
using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rose.Net;

/// <summary>
/// Where a server is, and the code that proves it is the right one: <c>play.example.com:7777#0A1B2C...</c>. The server
/// prints its code when it starts. Put the whole address in the game: a client given the code talks only to the server
/// that holds the matching key, so nobody in between can pose as it and read a password.
/// </summary>
public sealed record ServerAddress(string Host, int Port, string Code)
{
    /// <summary>Characters in a code: 130 bits.</summary>
    public const int CodeLength = 26;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static bool TryParse(string? text, out ServerAddress address)
    {
        address = null!;
        if (text is null) return false;
        text = text.Trim();
        var hash = text.IndexOf('#');
        if (hash < 0) return false;
        var colon = text.LastIndexOf(':', hash);
        if (colon <= 0 || !int.TryParse(text.AsSpan(colon + 1, hash - colon - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535) return false;
        var code = text[(hash + 1)..].ToUpperInvariant();
        if (code.Length != CodeLength || code.Any(c => !Alphabet.Contains(c))) return false;
        address = new ServerAddress(text[..colon].Trim('[', ']'), port, code);
        return true;
    }

    /// <summary>The code of a server's certificate: a hash of its public key.</summary>
    public static string CodeOf(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var hash = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        return string.Create(CodeLength, hash, static (chars, h) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                var bit = i * 5;
                var pair = h[bit / 8] << 8 | h[bit / 8 + 1];
                chars[i] = Alphabet[pair >> (11 - bit % 8) & 31];
            }
        });
    }

    public override string ToString() => $"{Host}:{Port}#{Code}";
}

/// <summary>What came of asking the login server for something.</summary>
public enum LoginResult
{
    Ok = 0,
    WrongNameOrPassword = 1,
    NameTaken = 2,
    /// <summary>Not a name an account can have. See <see cref="LoginRules"/>.</summary>
    BadName = 3,
    /// <summary>Not a password an account can have. See <see cref="LoginRules"/>.</summary>
    BadPassword = 4,
    Banned = 5,
    /// <summary>Too many wrong passwords, or too much asked from one address: wait a minute.</summary>
    TooManyTries = 6,
    /// <summary>The server has more to do than it can right now: try again soon.</summary>
    Busy = 7,
    /// <summary>The remembered sign-in is too old, or was ended: ask for the password.</summary>
    SessionEnded = 8,
    /// <summary>The server is for another game, or another version of this one.</summary>
    WrongGame = 9,
    /// <summary>The server takes no new accounts.</summary>
    NoNewAccounts = 10,
    /// <summary>Something went wrong on the server. Its log says what.</summary>
    ServerError = 11,
    /// <summary>No answer: the address is wrong, the server is down, or its code does not match.</summary>
    Unreachable = 12,
}

/// <summary>What names and passwords may be. The server decides; a game can use these to say so before asking it.</summary>
public static class LoginRules
{
    public const int MinName = 3, MaxName = 20, MinPassword = 8, MaxPassword = 200;

    /// <summary>3 to 20 letters (A to Z), digits, _ and -, starting with a letter. Capitals make no difference between two names.</summary>
    public static bool IsName(string? name) =>
        name is { Length: >= MinName and <= MaxName } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>At least 8 characters, and not the name.</summary>
    public static bool IsPassword(string? password, string? name) =>
        password is { Length: >= MinPassword and <= MaxPassword } && !password.Equals(name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What the server said.</summary>
/// <param name="Result">Whether it worked, or why not.</param>
/// <param name="Token">To play with: give it to <see cref="NetClient.Connect"/>. It lasts a few minutes, so sign in again (or <see cref="LoginClient.ResumeAsync"/>) for the next time.</param>
/// <param name="Session">Keep this instead of the password to sign in without asking for it again. Whoever has it is signed in, so keep it in the player's own folder.</param>
/// <param name="Name">The account's name as it was first typed.</param>
/// <param name="Reason">Why the account is banned, or what went wrong.</param>
public sealed record LoginAnswer(LoginResult Result, ConnectToken? Token = null, string? Session = null, string? Name = null, string? Reason = null)
{
    public bool Ok => Result == LoginResult.Ok;

    /// <summary>A sentence to show the player.</summary>
    public string Text => Result switch
    {
        LoginResult.Ok => Name is null ? "Done" : $"Signed in as {Name}",
        LoginResult.WrongNameOrPassword => "Wrong name or password",
        LoginResult.NameTaken => "That name is taken",
        LoginResult.BadName => $"A name is {LoginRules.MinName} to {LoginRules.MaxName} letters, digits, _ or -, and starts with a letter",
        LoginResult.BadPassword => $"A password is at least {LoginRules.MinPassword} characters, and not your name",
        LoginResult.Banned => string.IsNullOrEmpty(Reason) ? "This account is banned" : $"This account is banned: {Reason}",
        LoginResult.TooManyTries => "Too many tries; wait a minute and try again",
        LoginResult.Busy => "The server is busy; try again in a moment",
        LoginResult.SessionEnded => string.IsNullOrEmpty(Reason) ? "Please sign in again" : $"{Reason} has to sign in again, with a password. Without one, play under another name",
        LoginResult.WrongGame => "This server is for another version of the game",
        LoginResult.NoNewAccounts => "This server takes no new accounts",
        LoginResult.Unreachable => string.IsNullOrEmpty(Reason) ? "Can't reach the server" : $"Can't reach the server: {Reason}",
        _ => "Something went wrong on the server",
    };
}

/// <summary>
/// Makes accounts and signs in, against a server run with <c>--accounts</c>. Each call opens a TLS connection of its own to
/// the server's TCP port, asks one thing and closes it. Nothing here throws for a server that is down or says no: the
/// <see cref="LoginAnswer"/> says what happened. The tasks finish on another thread, so a game looks at them from its update.
/// </summary>
public sealed class LoginClient(ServerAddress address, ulong protocolId)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public ServerAddress Address { get; } = address;

    public Task<LoginAnswer> CreateAccountAsync(string name, string password) => Ask(new LoginRequest { Action = LoginAction.Create, Name = name, Password = password });
    public Task<LoginAnswer> SignInAsync(string name, string password) => Ask(new LoginRequest { Action = LoginAction.SignIn, Name = name, Password = password });
    /// <summary>Sign in with what an earlier answer's <see cref="LoginAnswer.Session"/> held, instead of a password.</summary>
    public Task<LoginAnswer> ResumeAsync(string session) => Ask(new LoginRequest { Action = LoginAction.Resume, Session = session });
    /// <summary>Forget one remembered sign-in, on the server too.</summary>
    public Task<LoginAnswer> SignOutAsync(string session) => Ask(new LoginRequest { Action = LoginAction.SignOut, Session = session });
    /// <summary>Ends every other remembered sign-in, and answers with a new one.</summary>
    public Task<LoginAnswer> ChangePasswordAsync(string name, string password, string newPassword) =>
        Ask(new LoginRequest { Action = LoginAction.ChangePassword, Name = name, Password = password, NewPassword = newPassword });
    /// <summary>Remove the account and everything saved for it. There is no way back.</summary>
    public Task<LoginAnswer> DeleteAccountAsync(string name, string password) => Ask(new LoginRequest { Action = LoginAction.Delete, Name = name, Password = password });

    private async Task<LoginAnswer> Ask(LoginRequest request)
    {
        request.Version = LoginWire.Version;
        request.Protocol = protocolId;
        using var timeout = new CancellationTokenSource(Timeout);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(Address.Host, Address.Port, timeout.Token).ConfigureAwait(false);
            var wrongServer = false;
            await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, (_, certificate, _, _) =>
            {
                // The server's certificate is its own work: what counts is that its key is the one the code was made from.
                if (certificate is null) return false;
                using var own = new X509Certificate2(certificate);
                wrongServer = !ServerAddress.CodeOf(own).Equals(Address.Code, StringComparison.Ordinal);
                return !wrongServer;
            });
            try
            {
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = LoginWire.HostName, CertificateRevocationCheckMode = X509RevocationMode.NoCheck }, timeout.Token).ConfigureAwait(false);
            }
            catch (System.Security.Authentication.AuthenticationException) when (wrongServer)
            {
                return new LoginAnswer(LoginResult.Unreachable, Reason: "another server answered at this address");
            }
            await LoginWire.Write(tls, request, LoginJson.Default.LoginRequest, timeout.Token).ConfigureAwait(false);
            var reply = await LoginWire.Read(tls, LoginJson.Default.LoginReply, timeout.Token).ConfigureAwait(false);
            ConnectToken? token = null;
            if (reply.Token is not null && !ConnectToken.TryParse(reply.Token, out token)) return new LoginAnswer(LoginResult.WrongGame);
            return new LoginAnswer(Enum.IsDefined(reply.Result) ? reply.Result : LoginResult.ServerError, token, reply.Session, reply.Name, reply.Reason);
        }
        catch (OperationCanceledException) { return new LoginAnswer(LoginResult.Unreachable, Reason: "it did not answer in time"); }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or System.Security.Authentication.AuthenticationException)
        {
            return new LoginAnswer(LoginResult.Unreachable, Reason: ex.Message);
        }
    }
}

// ---- the wire: over TLS, one JSON request, one JSON reply, each after its length in 4 bytes ----

internal enum LoginAction { Create = 1, SignIn = 2, Resume = 3, SignOut = 4, ChangePassword = 5, Delete = 6 }

internal sealed class LoginRequest
{
    public int Version { get; set; }
    public ulong Protocol { get; set; }
    public LoginAction Action { get; set; }
    public string? Name { get; set; }
    public string? Password { get; set; }
    public string? NewPassword { get; set; }
    public string? Session { get; set; }
}

internal sealed class LoginReply
{
    public LoginResult Result { get; set; }
    public string? Token { get; set; }
    public string? Session { get; set; }
    public string? Name { get; set; }
    public string? Reason { get; set; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(LoginReply))]
internal sealed partial class LoginJson : JsonSerializerContext;

internal static class LoginWire
{
    public const int Version = 1;
    public const string HostName = "rose-login";
    private const int MaxBytes = 4096;

    public static async Task Write<T>(Stream stream, T message, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancel)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, type);
        if (json.Length > MaxBytes) throw new InvalidDataException("The request is too long");
        var bytes = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, json.Length);
        json.CopyTo(bytes, 4);
        await stream.WriteAsync(bytes, cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
    }

    public static async Task<T> Read<T>(Stream stream, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancel)
    {
        var length = new byte[4];
        await stream.ReadExactlyAsync(length, cancel).ConfigureAwait(false);
        var count = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (count is < 2 or > MaxBytes) throw new InvalidDataException("Not a login message");
        var json = new byte[count];
        await stream.ReadExactlyAsync(json, cancel).ConfigureAwait(false);
        try { return JsonSerializer.Deserialize(json, type) ?? throw new InvalidDataException("Not a login message"); }
        catch (JsonException) { throw new InvalidDataException("Not a login message"); }
    }
}
