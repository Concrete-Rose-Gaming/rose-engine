using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;

namespace Rose.Server;

/// <summary>One player's account, as the server keeps it. The password itself is never stored, only a slow hash of it.</summary>
public sealed record Account
{
    /// <summary>Never 0, never used twice, and small enough for a signed 64-bit database column. What <c>NetConnection.AccountId</c> says.</summary>
    public required ulong Id { get; init; }
    /// <summary>As first typed. Two accounts can't differ only in capitals.</summary>
    public required string Name { get; init; }
    /// <summary>See <see cref="Passwords"/>.</summary>
    public required string Password { get; init; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset LastSignIn { get; init; }
    /// <summary>Null, or why the account may not sign in.</summary>
    public string? Banned { get; init; }
    /// <summary>The remembered sign-ins of this account, by the hash of their secret.</summary>
    public IReadOnlyList<AccountSession> Sessions { get; init; } = [];
}

public sealed record AccountSession(string Hash, DateTimeOffset Expires);

/// <summary>
/// Where accounts are kept. The login server calls it from several threads, and <c>sandbox-server accounts</c> from another
/// process, so each call must be whole on its own.
/// </summary>
public interface IAccountStore : IDisposable
{
    /// <summary>Capitals make no difference. Null if there is none.</summary>
    Account? Find(string name);
    /// <summary>False if the name is taken.</summary>
    bool Add(Account account);
    /// <summary>Replace an account by what <paramref name="change"/> makes of it, with nothing else changing it in between. False if there is none.</summary>
    bool Change(string name, Func<Account, Account> change);
    bool Remove(string name);
    /// <summary>All of them, by name.</summary>
    IEnumerable<Account> All();
}

/// <summary>Turns passwords into hashes that are slow to guess from (PBKDF2, SHA-512, a salt for each), and checks them.</summary>
public static class Passwords
{
    /// <summary>What OWASP advises for PBKDF2 with SHA-512. Kept with each hash, so it can go up later without locking anyone out.</summary>
    private const int Rounds = 210_000;
    private const int SaltSize = 16, HashSize = 32;
    private const string Kind = "pbkdf2-sha512";

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Rounds, HashAlgorithmName.SHA512, HashSize);
        return string.Create(CultureInfo.InvariantCulture, $"{Kind}${Rounds}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    public static bool Matches(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Kind || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) || rounds < 1)
            throw new InvalidDataException("Not a password hash this server knows");
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[2]), rounds, HashAlgorithmName.SHA512, expected.Length);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>A password for an operator to give to someone who forgot theirs: 16 letters and digits, about 78 bits.</summary>
    public static string Random() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 16);
}

/// <summary>The text a client keeps to sign in again: the account's name, then a secret of which the server keeps only the hash.</summary>
internal static class SessionText
{
    public static (string Text, string Hash) New(string name)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        return ($"{name}.{Base64Url.EncodeToString(secret)}", HashOf(secret));
    }

    public static bool TryRead(string? text, out string name, out string hash)
    {
        name = hash = "";
        var dot = text?.IndexOf('.') ?? -1;
        if (dot <= 0) return false;
        name = text![..dot];
        try
        {
            var secret = Base64Url.DecodeFromChars(text.AsSpan(dot + 1));
            if (secret.Length != 32) return false;
            hash = HashOf(secret);
            return true;
        }
        catch (FormatException) { return false; }
    }

    private static string HashOf(byte[] secret) => Convert.ToHexStringLower(SHA256.HashData(secret));
}
