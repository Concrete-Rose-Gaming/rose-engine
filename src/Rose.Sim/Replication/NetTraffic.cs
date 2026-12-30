using System.Diagnostics;

namespace Rose.Sim;

/// <summary>
/// What a client's traffic is made of: how much each component and each message takes. For finding out why a game sends as
/// much as it does; the developer tools show it. Counts only while <see cref="IsOn"/>.
/// </summary>
public sealed class NetTraffic
{
    /// <summary>What is kept of the messages that came and went.</summary>
    public const int MostRecent = 200;

    /// <summary>One component, or one message in one direction.</summary>
    public readonly record struct Kind(string Name, bool IsMessage, bool IsOut);

    /// <summary>A message that came or went. <paramref name="At"/> is in seconds since counting began.</summary>
    public readonly record struct Message(double At, Kind Kind, int Bytes);

    private readonly Dictionary<Kind, (long Count, long Bits)> _totals = new();
    private readonly Queue<Message> _recent = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public bool IsOn { get; set; }
    /// <summary>Since counting began.</summary>
    public IReadOnlyDictionary<Kind, (long Count, long Bits)> Totals => _totals;
    /// <summary>The newest last.</summary>
    public IReadOnlyCollection<Message> Recent => _recent;

    /// <summary>The name for what a snapshot holds beside components: which things are there, which are gone.</summary>
    public static Kind Ids { get; } = new("(which things)", false, false);
    /// <summary>The name for the input stream.</summary>
    public static Kind Inputs { get; } = new("(input)", false, true);

    public void Add(Kind kind, long bits)
    {
        if (!IsOn) return;
        var (count, sum) = _totals.GetValueOrDefault(kind);
        _totals[kind] = (count + 1, sum + bits);
        if (!kind.IsMessage) return;
        if (_recent.Count == MostRecent) _recent.Dequeue();
        _recent.Enqueue(new Message(_clock.Elapsed.TotalSeconds, kind, (int)((bits + 7) / 8)));
    }
}
