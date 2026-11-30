using Rose.Serialization;
using Rose.Sim;

namespace Rose.Net;

/// <summary>
/// Client end of the input stream. Each client tick the game pushes one input; every send carries
/// every input the server has not yet confirmed (up to <see cref="MaxPerPacket"/>), newest first,
/// so a lost packet costs nothing. The same history drives prediction: after a snapshot, reset to
/// the server's state and re-run every input newer than the one it says it processed.
/// Wire: <c>varuint newestSequence, u8 count, count x input (newest first)</c>.
/// </summary>
public sealed class InputSender<T> where T : unmanaged, IRpcMessage<T>
{
    public const int MaxPerPacket = 16;
    private const int Capacity = 128;
    private readonly T[] _inputs = new T[Capacity];
    private uint _newest;
    private uint _acked;

    /// <summary>Sequence of the newest input (0 before the first).</summary>
    public uint Newest => _newest;
    /// <summary>Newest input the server says it has processed (or skipped).</summary>
    public uint Acknowledged => _acked;

    /// <summary>Record this tick's input. Returns its sequence number.</summary>
    public uint Push(in T input)
    {
        _newest++;
        _inputs[_newest % Capacity] = input;
        // Never hold more unconfirmed history than the ring keeps.
        if (_newest - _acked >= Capacity) _acked = _newest - Capacity + 1;
        return _newest;
    }

    public void Acknowledge(uint sequence)
    {
        if (sequence > _acked && sequence <= _newest) _acked = sequence;
    }

    /// <summary>Inputs after <see cref="Acknowledged"/>, oldest first, with their sequences: what prediction replays.</summary>
    public IEnumerable<(uint Sequence, T Input)> Unacknowledged()
    {
        for (var s = _acked + 1; s <= _newest && s != 0; s++) yield return (s, _inputs[s % Capacity]);
    }

    public bool TryGet(uint sequence, out T input)
    {
        if (sequence == 0 || sequence > _newest || _newest - sequence >= Capacity) { input = default; return false; }
        input = _inputs[sequence % Capacity];
        return true;
    }

    /// <summary>Write the unconfirmed inputs (after the message kind).</summary>
    public void Write(BitWriter writer)
    {
        var count = (int)Math.Min(MaxPerPacket, _newest - _acked);
        writer.WriteVarUInt(_newest);
        writer.WriteByte((byte)count);
        for (var i = 0; i < count; i++) T.RpcWrite(writer, _inputs[(_newest - (uint)i) % Capacity]);
    }
}

/// <summary>
/// Server end of one client's input stream: drops duplicates, keeps order, and hands out at most one
/// input per tick. A client cannot move faster by sending more: past <see cref="MaxBuffered"/> the
/// oldest waiting inputs are skipped, never applied twice in a tick. <see cref="LastProcessed"/>
/// goes back to the client in each snapshot so its prediction knows where to replay from.
/// </summary>
public sealed class InputQueue<T> where T : unmanaged, IRpcMessage<T>
{
    private readonly Queue<(uint Sequence, T Input)> _queue = new();
    private uint _newestQueued;

    public InputQueue(int maxBuffered = 4)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBuffered, 1);
        MaxBuffered = maxBuffered;
    }

    public int MaxBuffered { get; }
    public int Count => _queue.Count;
    /// <summary>The newest sequence applied or skipped. Sent back to the client.</summary>
    public uint LastProcessed { get; private set; }
    /// <summary>Inputs that arrived too late or too many at once and were never applied.</summary>
    public long Skipped { get; private set; }
    /// <summary>Ticks that had no input waiting (the client is behind or its packets were lost).</summary>
    public long Starved { get; private set; }

    /// <summary>Read one input packet (after the message kind). Throws <see cref="InvalidDataException"/> on a malformed one.</summary>
    public void Receive(ref BitReader reader)
    {
        var newest = reader.ReadVarUInt32();
        var count = reader.ReadByte();
        if (count > InputSender<T>.MaxPerPacket || newest < count || (count > 0 && newest == 0))
            throw new InvalidDataException("Bad input packet header");
        Span<T> inputs = stackalloc T[count];
        for (var i = 0; i < count; i++) T.RpcRead(ref reader, out inputs[i]);
        // inputs[i] has sequence newest - i. Queue the new ones oldest first.
        for (var i = count - 1; i >= 0; i--)
        {
            var sequence = newest - (uint)i;
            if (sequence <= _newestQueued || sequence <= LastProcessed) continue;
            _queue.Enqueue((sequence, inputs[i]));
            _newestQueued = sequence;
        }
        while (_queue.Count > MaxBuffered)
        {
            LastProcessed = _queue.Dequeue().Sequence;
            Skipped++;
        }
    }

    /// <summary>The input to apply this tick, if one is waiting.</summary>
    public bool TryDequeue(out T input)
    {
        if (_queue.Count == 0)
        {
            Starved++;
            input = default;
            return false;
        }
        var (sequence, value) = _queue.Dequeue();
        LastProcessed = sequence;
        input = value;
        return true;
    }
}
