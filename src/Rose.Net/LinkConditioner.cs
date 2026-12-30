using System.Diagnostics;
using LiteNetLib;

namespace Rose.Net;

/// <summary>
/// Makes a good link bad on purpose, for testing: drops and delays unreliable packets on the way
/// out (snapshots, acks, inputs, unreliable RPCs). Reliable traffic is left alone, since LiteNetLib
/// would only resend what it drops. Give each end its own conditioner to make both directions bad.
/// </summary>
public sealed class LinkConditioner
{
    private readonly Random _random;
    private readonly List<(long Due, LiteNetPeer Peer, byte[] Data)> _queue = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public LinkConditioner(double loss = 0, int delayMs = 0, int jitterMs = 0, int seed = 1)
    {
        if (!(loss is >= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(loss), "Loss is a fraction from 0 to 1");
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        ArgumentOutOfRangeException.ThrowIfNegative(jitterMs);
        Loss = loss;
        DelayMs = delayMs;
        JitterMs = jitterMs;
        _random = new Random(seed);
    }

    // These can change while it runs.
    public double Loss { get; set => field = Math.Clamp(value, 0, 1); }
    public int DelayMs { get; set => field = Math.Max(value, 0); }
    public int JitterMs { get; set => field = Math.Max(value, 0); }
    public long Dropped { get; private set; }

    internal void Send(LiteNetPeer peer, ReadOnlySpan<byte> data)
    {
        if (Loss > 0 && _random.NextDouble() < Loss)
        {
            Dropped++;
            return;
        }
        var delay = DelayMs + (JitterMs > 0 ? _random.Next(JitterMs + 1) : 0);
        if (delay == 0)
        {
            peer.Send(data, DeliveryMethod.Unreliable);
            return;
        }
        _queue.Add((_clock.ElapsedMilliseconds + delay, peer, data.ToArray()));
    }

    /// <summary>Send what is due. Called from the owner's Poll.</summary>
    internal void Flush()
    {
        var now = _clock.ElapsedMilliseconds;
        for (var i = 0; i < _queue.Count; i++)
        {
            var (due, peer, data) = _queue[i];
            if (due > now) continue;
            if (peer.ConnectionState == ConnectionState.Connected) peer.Send(data, DeliveryMethod.Unreliable);
            _queue.RemoveAt(i--);
        }
    }

    internal void Forget(LiteNetPeer peer) => _queue.RemoveAll(q => ReferenceEquals(q.Peer, peer));
}
