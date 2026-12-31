using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rose.Sim;

namespace Rose.Net;

/// <summary>
/// The short code friends use to find each other's room: five letters and digits, with vowels and
/// look-alikes (0/O, 1/I) left out. A code only finds a room; the connect token is still what lets a player onto the server.
/// </summary>
public readonly record struct RoomCode(uint Value)
{
    public const int Length = 5;
    private const string Alphabet = "BCDFGHJKLMNPQRSTVWXZ23456789";
    private const uint Count = 28 * 28 * 28 * 28 * 28;

    /// <summary>1 to 28^5. 0 is "no code", so <c>default</c> is never a room.</summary>
    public bool IsValid => Value is >= 1 and <= Count;

    public static RoomCode Random() => new((uint)RandomNumberGenerator.GetInt32((int)Count) + 1);

    /// <summary>Reads what a person typed: any case, with spaces or dashes anywhere.</summary>
    public static bool TryParse(string? text, out RoomCode code)
    {
        code = default;
        if (text is null) return false;
        uint value = 0;
        var length = 0;
        foreach (var c in text)
        {
            if (c == '-' || char.IsWhiteSpace(c)) continue;
            var digit = Alphabet.IndexOf(char.ToUpperInvariant(c));
            if (digit < 0 || ++length > Length) return false;
            value = value * (uint)Alphabet.Length + (uint)digit;
        }
        if (length != Length) return false;
        code = new RoomCode(value + 1);
        return true;
    }

    public override string ToString()
    {
        if (!IsValid) return "(no code)";
        return string.Create(Length, Value - 1, static (chars, v) =>
        {
            for (var i = chars.Length - 1; i >= 0; i--, v /= (uint)Alphabet.Length) chars[i] = Alphabet[(int)(v % (uint)Alphabet.Length)];
        });
    }
}

/// <summary>
/// A display name in 16 bytes of UTF-8, small enough to be two plain fields of an RPC. Making one
/// cuts it to fit and drops control and formatting characters, so it is safe to log and draw.
/// </summary>
public readonly record struct PlayerName
{
    public const int MaxBytes = 16;

    private PlayerName(ulong a, ulong b) => (A, B) = (a, b);

    public ulong A { get; }
    public ulong B { get; }
    public bool IsEmpty => A == 0 && B == 0;

    public static PlayerName From(string? text)
    {
        Span<byte> bytes = stackalloc byte[MaxBytes];
        bytes.Clear();
        var used = 0;
        foreach (var rune in (text ?? "").Trim().EnumerateRunes())
        {
            if (rune == Rune.ReplacementChar || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (used + rune.Utf8SequenceLength > MaxBytes) break;
            used += rune.EncodeToUtf8(bytes[used..]);
        }
        return new PlayerName(BinaryPrimitives.ReadUInt64LittleEndian(bytes), BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]));
    }

    /// <summary>A name off the wire: whatever the bytes are, the result is as clean as <see cref="From"/>'s.</summary>
    public static PlayerName FromWire(ulong a, ulong b) => From(new PlayerName(a, b).ToString());

    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[MaxBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, A);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], B);
        var end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}

public enum RoomPhase : byte
{
    /// <summary>Gathering: no game is running yet.</summary>
    Waiting = 0,
    /// <summary>The game is running. Players with the code can still join.</summary>
    Playing = 1,
}

/// <summary>Why the server did not do what a player asked of the lobby. The connection stays up.</summary>
public enum RoomRefusal : byte
{
    None = 0,
    NoSuchRoom = 1,
    RoomFull = 2,
    /// <summary>The server already has as many rooms as it allows.</summary>
    TooManyRooms = 3,
    /// <summary>Too many wrong codes, or new rooms; wait a minute.</summary>
    TooManyTries = 4,
    AlreadyInRoom = 5,
    /// <summary>Only the leader can start the game, open or close the room, or remove somebody.</summary>
    NotLeader = 6,
    /// <summary>The leader removed you from that room.</summary>
    Removed = 7,
}

// ---- messages. A game that uses rooms gets them with LobbyMessages.Register. ----

[ServerRpc]
public partial struct CreateRoom
{
    public bool Open;
    /// <summary>0 for as many as the server allows.</summary>
    public byte Size;
    public ulong NameA;
    public ulong NameB;
}

[ServerRpc]
public partial struct JoinRoom
{
    public uint Code;
    public ulong NameA;
    public ulong NameB;
}

/// <summary>Into an open room that has space, or a new open one.</summary>
[ServerRpc]
public partial struct JoinAnyRoom
{
    public ulong NameA;
    public ulong NameB;
}

[ServerRpc]
public partial struct ListRooms;

/// <summary>By the leader: let anybody join, or only who has the code.</summary>
[ServerRpc]
public partial struct OpenRoom
{
    public bool Open;
}

/// <summary>By the leader.</summary>
[ServerRpc]
public partial struct RemoveFromRoom
{
    public uint ClientId;
}

[ServerRpc]
public partial struct LeaveRoom;

[ServerRpc]
public partial struct StartRoom;

/// <summary>Sent once on joining: this server puts players in rooms.</summary>
[ClientRpc]
public partial struct LobbyOpened
{
    public byte RoomSize;
}

/// <summary>The whole state of your room, sent on every change and followed by <see cref="Members"/> <see cref="RoomMember"/> messages.</summary>
[ClientRpc]
public partial struct RoomState
{
    public uint Code;
    public RoomPhase Phase;
    public uint Leader;
    public byte Members;
    public byte Size;
    public bool Open;
}

[ClientRpc]
public partial struct RoomMember
{
    public uint ClientId;
    public ulong NameA;
    public ulong NameB;
}

/// <summary>The answer to <see cref="ListRooms"/>, followed by so many <see cref="ListedRoom"/>.</summary>
[ClientRpc]
public partial struct RoomList
{
    public byte Count;
}

[ClientRpc]
public partial struct ListedRoom
{
    public uint Code;
    public RoomPhase Phase;
    public byte Members;
    public byte Size;
    public ulong LeaderA;
    public ulong LeaderB;
}

[ClientRpc]
public partial struct RoomLeft;

[ClientRpc]
public partial struct RoomRefused
{
    public RoomRefusal Reason;
}

public static class LobbyMessages
{
    /// <summary>Add the lobby's messages to a game's schema. Do it on both client and server.</summary>
    public static RpcSchema Register(RpcSchema schema) => RpcMessages.Register(schema);
}

public sealed record RoomPlayer(uint ClientId, string Name);

/// <summary>A room as its members see it. Players are in the order they joined.</summary>
/// <param name="Size">Most players it holds.</param>
/// <param name="Open">Anybody can join, without the code.</param>
public sealed record RoomInfo(RoomCode Code, RoomPhase Phase, uint LeaderId, int Size, bool Open, IReadOnlyList<RoomPlayer> Players);

/// <summary>An open room as others see it. Join it with its code.</summary>
public sealed record OpenRoomInfo(RoomCode Code, RoomPhase Phase, string Leader, int Players, int Size);

/// <summary>
/// The client's side of the lobby: ask to create, find, join, start or leave a room, and see who is in it.
/// Make it before connecting. Everything it shows comes from the server; asking changes nothing until
/// the server answers with <see cref="RoomChanged"/>, <see cref="Left"/> or <see cref="Refused"/>.
/// </summary>
public sealed class LobbyClient
{
    private readonly NetClient _net;
    private readonly List<RoomPlayer> _arriving = new();
    private readonly List<OpenRoomInfo> _listing = new();
    private RoomState _state;
    private int _listed = -1;

    public LobbyClient(NetClient net)
    {
        ArgumentNullException.ThrowIfNull(net);
        _net = net;
        net.Disconnected += _ =>
        {
            RoomSize = 0;
            Room = null;
            _state = default;
            _arriving.Clear();
            _listing.Clear();
            _listed = -1;
            Rooms = [];
        };
        net.Rpcs.On<LobbyOpened>((RpcSender _, in LobbyOpened m) =>
        {
            if (m.RoomSize == 0) throw new InvalidDataException("Bad room size");
            RoomSize = m.RoomSize;
            Opened?.Invoke();
        });
        net.Rpcs.On<RoomState>((RpcSender _, in RoomState m) =>
        {
            if (m.Members == 0 || !new RoomCode(m.Code).IsValid) throw new InvalidDataException("Bad room state");
            _state = m;
            _arriving.Clear();
        });
        net.Rpcs.On<RoomMember>((RpcSender _, in RoomMember m) =>
        {
            if (_arriving.Count >= _state.Members) throw new InvalidDataException("Unexpected room member");
            _arriving.Add(new RoomPlayer(m.ClientId, PlayerName.FromWire(m.NameA, m.NameB).ToString()));
            if (_arriving.Count < _state.Members) return;
            Room = new RoomInfo(new RoomCode(_state.Code), _state.Phase, _state.Leader, _state.Size, _state.Open, _arriving.ToArray());
            RoomChanged?.Invoke(Room);
        });
        net.Rpcs.On<RoomList>((RpcSender _, in RoomList m) =>
        {
            _listing.Clear();
            _listed = m.Count;
            ShowListed();
        });
        net.Rpcs.On<ListedRoom>((RpcSender _, in ListedRoom m) =>
        {
            if (_listing.Count >= _listed || !new RoomCode(m.Code).IsValid) throw new InvalidDataException("Unexpected listed room");
            _listing.Add(new OpenRoomInfo(new RoomCode(m.Code), m.Phase, PlayerName.FromWire(m.LeaderA, m.LeaderB).ToString(), m.Members, m.Size));
            ShowListed();
        });
        net.Rpcs.On<RoomLeft>((RpcSender _, in RoomLeft _) =>
        {
            Room = null;
            Left?.Invoke();
        });
        net.Rpcs.On<RoomRefused>((RpcSender _, in RoomRefused m) => Refused?.Invoke(m.Reason));
    }

    private void ShowListed()
    {
        if (_listing.Count < _listed) return;
        _listed = -1;
        Rooms = _listing.ToArray();
        RoomsListed?.Invoke(Rooms);
    }

    /// <summary>Connected to a server that has rooms.</summary>
    public bool IsOpen => RoomSize > 0;
    /// <summary>Most players a room can hold. 0 until <see cref="Opened"/>.</summary>
    public int RoomSize { get; private set; }
    /// <summary>The room you are in, or null.</summary>
    public RoomInfo? Room { get; private set; }
    /// <summary>The open rooms with space, as of the last <see cref="AskForRooms"/>, the fullest first.</summary>
    public IReadOnlyList<OpenRoomInfo> Rooms { get; private set; } = [];
    public bool IsLeader => Room is { } room && room.LeaderId == _net.ClientId;

    /// <summary>The server has rooms: you can create or join one now.</summary>
    public event Action? Opened;
    /// <summary>You joined, someone came or went, the leader changed, or the game started.</summary>
    public event Action<RoomInfo>? RoomChanged;
    public event Action? Left;
    /// <summary>The answer to <see cref="AskForRooms"/>.</summary>
    public event Action<IReadOnlyList<OpenRoomInfo>>? RoomsListed;
    public event Action<RoomRefusal>? Refused;

    /// <param name="open">Anybody may find and join it. Otherwise only who has the code.</param>
    /// <param name="size">Most players in it. 0, or more than the server allows, is as many as it allows.</param>
    public void Create(PlayerName name, bool open = false, int size = 0) =>
        _net.Send(new CreateRoom { NameA = name.A, NameB = name.B, Open = open, Size = (byte)Math.Clamp(size, 0, 255) });
    public void Join(RoomCode code, PlayerName name) => _net.Send(new JoinRoom { Code = code.Value, NameA = name.A, NameB = name.B });
    /// <summary>Play with whoever is there: join the fullest open room that has space, or make an open one if there is none.</summary>
    public void JoinAny(PlayerName name) => _net.Send(new JoinAnyRoom { NameA = name.A, NameB = name.B });
    /// <summary>Ask for the open <see cref="Rooms"/>. Not more than once a second.</summary>
    public void AskForRooms() => _net.Send(new ListRooms());
    /// <summary>Let anybody join your room, or only who has the code. Leader only.</summary>
    public void SetOpen(bool open) => _net.Send(new OpenRoom { Open = open });
    /// <summary>Remove somebody from your room; they can't come back to it. Leader only.</summary>
    public void Remove(uint clientId) => _net.Send(new RemoveFromRoom { ClientId = clientId });
    /// <summary>Start the game for everyone in the room. Leader only.</summary>
    public void Start() => _net.Send(new StartRoom());
    public void Leave() => _net.Send(new LeaveRoom());

    /// <summary>A sentence to show the player.</summary>
    public static string Describe(RoomRefusal reason) => reason switch
    {
        RoomRefusal.NoSuchRoom => "No room has that code",
        RoomRefusal.RoomFull => "That room is full",
        RoomRefusal.TooManyRooms => "The server has no space for another room",
        RoomRefusal.TooManyTries => "Too many tries; wait a minute and try again",
        RoomRefusal.AlreadyInRoom => "You are already in a room",
        RoomRefusal.NotLeader => "Only the room's leader can do that",
        RoomRefusal.Removed => "The room's leader removed you from it",
        _ => "The server said no",
    };
}
