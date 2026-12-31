namespace Rose.Net;

/// <summary>
/// Who may open a connection, once their token is known to be good. A connection counts as pending until the client proves that it
/// holds the keys. Those get few places of their own, so nobody can keep players out by knocking without ever coming in.
/// </summary>
internal sealed class ConnectionAdmission(NetServerOptions options)
{
    /// <summary>Of one token, or of one account where tokens name real ones. More than one, because a client whose answer got lost knocks again.</summary>
    public const int MostPendingEach = 3;

    // Salts already used with each token, so a recorded connect request cannot be replayed into a session.
    private readonly Dictionary<Guid, (long Expires, HashSet<Guid> Salts)> _used = new();

    /// <summary>Null if they may.</summary>
    /// <param name="open">Every connection, the pending ones too.</param>
    /// <param name="joined">How many of those have joined.</param>
    public (NetRefusal Reason, string Message)? WhyNot(Guid token, ulong account, Guid salt, IReadOnlyList<NetConnection> open, int joined)
    {
        if (_used.TryGetValue(token, out var used) && used.Salts.Contains(salt)) return (NetRefusal.InvalidToken, "replayed connect request");
        // As many may knock at once as there are places, for when everybody comes back after a restart.
        if (joined >= options.MaxClients || open.Count - joined >= options.MaxClients) return (NetRefusal.ServerFull, "server is full");
        var theirs = 0;
        foreach (var c in open)
            if (!c.IsConnected && !c.Closing && (c.TokenId == token || (options.OneSessionPerAccount && c.AccountId == account))) theirs++;
        return theirs >= MostPendingEach ? (NetRefusal.TokenInUse, "too many connections are waiting to join with this token or account") : null;
    }

    /// <summary>A client joins. False if this very request already did once.</summary>
    public bool Use(NetConnection c)
    {
        if (!_used.TryGetValue(c.TokenId, out var used)) _used[c.TokenId] = used = (c.TokenExpires, new HashSet<Guid>());
        return used.Salts.Add(c.Salt);
    }

    /// <summary>Forget tokens that no longer open anything.</summary>
    public void Tidy()
    {
        if (_used.Count == 0) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var (id, t) in _used)
            if (t.Expires <= now) _used.Remove(id);
    }
}
