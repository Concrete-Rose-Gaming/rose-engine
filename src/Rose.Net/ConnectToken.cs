using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;

namespace Rose.Net;

/// <summary>
/// What a client needs to join a zone server, handed out by the login service (M4) or, until then,
/// by <c>server token</c> on the command line. The client keeps the two session keys and sends
/// <see cref="Sealed"/> to the server, which only the server (holding the same secret key as the
/// issuer) can open. The client never learns the secret key and cannot forge or alter a token.
/// Text form: <c>rose1.</c> + base64url.
/// </summary>
public sealed class ConnectToken
{
    public const int KeySize = 32;
    internal const int NonceSize = 12;
    internal const int TagSize = 16;
    internal const int TokenIdSize = 16;
    /// <summary>accountId, expires, c2s key, s2c key, token id.</summary>
    internal const int PrivateSize = 8 + 8 + KeySize + KeySize + TokenIdSize;
    public const int SealedSize = NonceSize + PrivateSize + TagSize;
    private const string Prefix = "rose1.";
    private const byte Version = 1;

    internal ConnectToken(ulong protocolId, long expiresUnixSeconds, byte[] clientToServerKey, byte[] serverToClientKey, byte[] sealedPart)
    {
        ProtocolId = protocolId;
        ExpiresUnixSeconds = expiresUnixSeconds;
        ClientToServerKey = clientToServerKey;
        ServerToClientKey = serverToClientKey;
        Sealed = sealedPart;
    }

    public ulong ProtocolId { get; }
    /// <summary>The server refuses the token after this time. A session that started before it keeps going.</summary>
    public long ExpiresUnixSeconds { get; }
    internal byte[] ClientToServerKey { get; }
    internal byte[] ServerToClientKey { get; }
    /// <summary>The encrypted private part, opaque to the client.</summary>
    public byte[] Sealed { get; }

    public string Encode()
    {
        var bytes = new byte[1 + 8 + 8 + KeySize * 2 + SealedSize];
        bytes[0] = Version;
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(1), ProtocolId);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(9), ExpiresUnixSeconds);
        ClientToServerKey.CopyTo(bytes, 17);
        ServerToClientKey.CopyTo(bytes, 17 + KeySize);
        Sealed.CopyTo(bytes, 17 + KeySize * 2);
        return Prefix + Base64Url.EncodeToString(bytes);
    }

    public static bool TryParse(string? text, out ConnectToken token)
    {
        token = null!;
        if (text is null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        byte[] bytes;
        try { bytes = Base64Url.DecodeFromChars(text.AsSpan(Prefix.Length).Trim()); }
        catch (FormatException) { return false; }
        if (bytes.Length != 1 + 8 + 8 + KeySize * 2 + SealedSize || bytes[0] != Version) return false;
        token = new ConnectToken(
            BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(1)),
            BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(9)),
            bytes.AsSpan(17, KeySize).ToArray(),
            bytes.AsSpan(17 + KeySize, KeySize).ToArray(),
            bytes.AsSpan(17 + KeySize * 2, SealedSize).ToArray());
        return true;
    }
}

/// <summary>What the server learns from a valid token.</summary>
public readonly record struct ConnectTokenData(ulong AccountId, long ExpiresUnixSeconds, byte[] ClientToServerKey, byte[] ServerToClientKey, Guid TokenId);

/// <summary>
/// Issues and opens connect tokens with one secret key shared by the login service and the zone
/// servers (never by clients). Tokens are AES-256-GCM sealed and bound to the protocol id and
/// expiry, so a token for another game, another build or a tampered expiry is refused.
/// </summary>
public sealed class ConnectTokenAuthority : IDisposable
{
    private readonly AesGcm _aes;

    public ConnectTokenAuthority(ReadOnlySpan<byte> secretKey, ulong protocolId)
    {
        if (secretKey.Length != ConnectToken.KeySize) throw new ArgumentException($"The secret key must be {ConnectToken.KeySize} bytes", nameof(secretKey));
        if (!AesGcm.IsSupported) throw new PlatformNotSupportedException("AES-GCM is not available on this platform");
        _aes = new AesGcm(secretKey, ConnectToken.TagSize);
        ProtocolId = protocolId;
    }

    public ulong ProtocolId { get; }

    public static byte[] NewSecretKey() => RandomNumberGenerator.GetBytes(ConnectToken.KeySize);

    /// <summary>Read a key file written by <see cref="WriteKeyFile"/> (base64 text, one line).</summary>
    public static byte[] ReadKeyFile(string path)
    {
        var text = File.ReadAllText(path).Trim();
        byte[] key;
        try { key = Convert.FromBase64String(text); }
        catch (FormatException) { throw new InvalidDataException($"{path} is not a Rose key file (expected one line of base64)"); }
        return key.Length == ConnectToken.KeySize ? key : throw new InvalidDataException($"{path} holds a {key.Length}-byte key; expected {ConnectToken.KeySize}");
    }

    public static void WriteKeyFile(string path, ReadOnlySpan<byte> key)
    {
        if (key.Length != ConnectToken.KeySize) throw new ArgumentException($"The key must be {ConnectToken.KeySize} bytes", nameof(key));
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(path, options);
        using var writer = new StreamWriter(stream);
        writer.WriteLine(Convert.ToBase64String(key));
    }

    public ConnectToken Issue(ulong accountId, TimeSpan lifetime, DateTimeOffset? now = null)
    {
        if (lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime));
        var expires = (now ?? DateTimeOffset.UtcNow).Add(lifetime).ToUnixTimeSeconds();
        var c2s = RandomNumberGenerator.GetBytes(ConnectToken.KeySize);
        var s2c = RandomNumberGenerator.GetBytes(ConnectToken.KeySize);

        Span<byte> plain = stackalloc byte[ConnectToken.PrivateSize];
        BinaryPrimitives.WriteUInt64LittleEndian(plain, accountId);
        BinaryPrimitives.WriteInt64LittleEndian(plain[8..], expires);
        c2s.CopyTo(plain[16..]);
        s2c.CopyTo(plain[(16 + ConnectToken.KeySize)..]);
        RandomNumberGenerator.Fill(plain[(16 + ConnectToken.KeySize * 2)..]);

        var sealedPart = new byte[ConnectToken.SealedSize];
        var nonce = sealedPart.AsSpan(0, ConnectToken.NonceSize);
        RandomNumberGenerator.Fill(nonce);
        Span<byte> ad = stackalloc byte[AssociatedSize];
        WriteAssociated(ad, expires);
        _aes.Encrypt(nonce, plain, sealedPart.AsSpan(ConnectToken.NonceSize, ConnectToken.PrivateSize),
            sealedPart.AsSpan(ConnectToken.NonceSize + ConnectToken.PrivateSize, ConnectToken.TagSize), ad);
        CryptographicOperations.ZeroMemory(plain);
        return new ConnectToken(ProtocolId, expires, c2s, s2c, sealedPart);
    }

    /// <summary>
    /// Open a sealed token from a connect request. False (with a reason safe to log) if it was not
    /// made with this key and protocol, was altered, or has expired.
    /// </summary>
    public bool TryOpen(ReadOnlySpan<byte> sealedPart, long claimedExpires, DateTimeOffset now, out ConnectTokenData data, out string reason)
    {
        data = default;
        if (sealedPart.Length != ConnectToken.SealedSize) { reason = "malformed token"; return false; }
        Span<byte> plain = stackalloc byte[ConnectToken.PrivateSize];
        Span<byte> ad = stackalloc byte[AssociatedSize];
        WriteAssociated(ad, claimedExpires);
        try
        {
            _aes.Decrypt(sealedPart[..ConnectToken.NonceSize], sealedPart.Slice(ConnectToken.NonceSize, ConnectToken.PrivateSize),
                sealedPart.Slice(ConnectToken.NonceSize + ConnectToken.PrivateSize, ConnectToken.TagSize), plain, ad);
        }
        catch (AuthenticationTagMismatchException)
        {
            reason = "invalid token";
            return false;
        }
        var expires = BinaryPrimitives.ReadInt64LittleEndian(plain[8..]);
        if (expires != claimedExpires) { reason = "invalid token"; return false; }
        if (now.ToUnixTimeSeconds() >= expires) { reason = "token expired"; return false; }
        data = new ConnectTokenData(
            BinaryPrimitives.ReadUInt64LittleEndian(plain),
            expires,
            plain.Slice(16, ConnectToken.KeySize).ToArray(),
            plain.Slice(16 + ConnectToken.KeySize, ConnectToken.KeySize).ToArray(),
            new Guid(plain.Slice(16 + ConnectToken.KeySize * 2, ConnectToken.TokenIdSize)));
        CryptographicOperations.ZeroMemory(plain);
        reason = "";
        return true;
    }

    private const int AssociatedSize = 8 + 8 + 8;

    private void WriteAssociated(Span<byte> ad, long expires)
    {
        "ROSETOK1"u8.CopyTo(ad);
        BinaryPrimitives.WriteUInt64LittleEndian(ad[8..], ProtocolId);
        BinaryPrimitives.WriteInt64LittleEndian(ad[16..], expires);
    }

    public void Dispose() => _aes.Dispose();
}
