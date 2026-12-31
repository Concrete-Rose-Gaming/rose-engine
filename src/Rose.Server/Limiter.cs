namespace Rose.Server;

/// <summary>Counts how often somebody does something over a stretch of time: per address, name or account. Safe from several threads.</summary>
internal sealed class Limiter<TWho>(int most, TimeSpan per) where TWho : notnull
{
    private readonly Dictionary<TWho, (long Since, int Count)> _counts = new();
    private long _tidied = Environment.TickCount64;

    /// <summary>Count one more. False if that is too many.</summary>
    public bool Take(TWho who)
    {
        lock (_counts)
        {
            var mine = Of(who);
            _counts[who] = (mine.Since, mine.Count + 1);
            return mine.Count < most;
        }
    }

    /// <summary>Whether the next one would be too many. Counts nothing.</summary>
    public bool IsUsedUp(TWho who)
    {
        lock (_counts) return Of(who).Count >= most;
    }

    public void Forget(TWho who)
    {
        lock (_counts) _counts.Remove(who);
    }

    private (long Since, int Count) Of(TWho who)
    {
        var now = Environment.TickCount64;
        if (now - _tidied > per.TotalMilliseconds)
        {
            _tidied = now;
            foreach (var (key, c) in _counts)
                if (now - c.Since >= per.TotalMilliseconds) _counts.Remove(key);
        }
        return _counts.TryGetValue(who, out var old) && now - old.Since < per.TotalMilliseconds ? old : (now, 0);
    }
}
