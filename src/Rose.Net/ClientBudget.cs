namespace Rose.Net;

/// <summary>How many messages one client may still send: what it does not use saves up, to a limit.</summary>
internal sealed class ClientBudget(NetServerOptions options, long now)
{
    // Acks and inputs arrive about once per tick each; allow plenty of headroom for bursts.
    private readonly double _unreliableBurst = Math.Max(240, options.TickRate * 12);
    private double _reliable = options.MessagesPerSecond * 2, _unreliable = Math.Max(240, options.TickRate * 12);
    private long _refilled = now;

    public bool TakeReliable(long now) => Take(ref _reliable, now);

    /// <summary>Unreliable packets (acks, inputs) get their own, larger budget, checked before decrypting.</summary>
    public bool TakeUnreliable(long now) => Take(ref _unreliable, now);

    private bool Take(ref double left, long now)
    {
        var seconds = (now - _refilled) / 1000.0;
        _refilled = now;
        _reliable = Math.Min(options.MessagesPerSecond * 2, _reliable + seconds * options.MessagesPerSecond);
        _unreliable = Math.Min(_unreliableBurst, _unreliable + seconds * _unreliableBurst / 2);
        if (left < 1) return false;
        left -= 1;
        return true;
    }
}
