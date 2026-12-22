namespace CaravanWars.Sim;

public enum Stance { War, Peace, Alliance }

/// <summary>How two factions stand with each other.</summary>
public sealed class Relation
{
    public Stance Stance { get; internal set; } = Stance.Peace;
    public bool Trade { get; internal set; }
    /// <summary>Neither side may declare war before this day.</summary>
    public float TruceUntil { get; internal set; }
    public float Since { get; internal set; }
}

/// <summary>Join: a faction that rose wants to become part of yours.</summary>
public enum OfferKind { Peace, Trade, Alliance, Join }

/// <summary>A proposal from a computer faction waiting for the player's answer.</summary>
public sealed record Offer(Faction From, OfferKind Kind, float Expires);

public sealed partial class Campaign
{
    private Relation[,] _relations;
    /// <summary>[who, about whom]: opinion can differ in each direction.</summary>
    private float[,] _opinions;
    private readonly List<Offer> _offers = new();

    public IReadOnlyList<Offer> Offers => _offers;

    public Relation Between(Faction a, Faction b) => _relations[Math.Min(a.Index, b.Index), Math.Max(a.Index, b.Index)];
    public float Opinion(Faction of, Faction about) => _opinions[of.Index, about.Index];
    /// <summary>A war ends with the faction: one that has fallen is nobody's enemy.</summary>
    public bool AtWar(Faction a, Faction b) => a != b && Between(a, b).Stance == Stance.War && !StateOf(a).IsOut && !StateOf(b).IsOut;

    private void Feel(Faction who, Faction about, float change)
    {
        if (who != about) _opinions[who.Index, about.Index] = Math.Clamp(_opinions[who.Index, about.Index] + change, -100, 100);
    }

    /// <summary>Why war cannot be declared now, or null if it can.</summary>
    public string? CannotDeclareWar(Faction by, Faction on)
    {
        var r = Between(by, on);
        if (StateOf(by).IsOut || StateOf(on).IsOut) return "They are beaten";
        if (r.Stance == Stance.War) return "Already at war";
        if (r.TruceUntil > Days) return $"Truce for {Math.Ceiling(r.TruceUntil - Days):0} more days";
        return null;
    }

    public bool DeclareWar(Faction by, Faction on)
    {
        if (CannotDeclareWar(by, on) is not null) return false;
        var broken = Between(by, on).Stance == Stance.Alliance;
        GoToWar(by, on);
        Announce($"{by.Name} declares war on {on.Name}", by, on);
        // Everyone else watches. Betraying an ally is remembered by all.
        foreach (var f in Factions) if (f != on) Feel(f, by, broken ? -30 : AtWar(f, on) ? 6 : -8);
        Feel(on, by, -50);
        // Computer allies of the attacked side answer the call.
        foreach (var f in Factions)
            if (f != by && f != on && !IsHuman(f) && !StateOf(f).IsOut && Between(f, on).Stance == Stance.Alliance && Between(f, by).Stance == Stance.Peace)
            {
                GoToWar(f, by);
                Announce($"{f.Name} joins the war to defend {on.Name}", f, by);
            }
        return true;
    }

    private void GoToWar(Faction a, Faction b)
    {
        var r = Between(a, b);
        (r.Stance, r.Trade, r.TruceUntil, r.Since) = (Stance.War, false, 0, (float)Days);
        _offers.RemoveAll(o => (o.From == a && b == Player) || (o.From == b && a == Player));
    }

    /// <summary>Would <paramref name="to"/> say yes? Null for yes, otherwise the reason it gives.</summary>
    public string? WhyRefuse(Faction from, Faction to, OfferKind kind)
    {
        var r = Between(from, to);
        if (StateOf(from).IsOut || StateOf(to).IsOut) return "They are beaten";
        if (kind == OfferKind.Join) return from.IsRebel && r.Stance != Stance.War ? null : "They are no rebels";
        var opinion = Opinion(to, from);
        switch (kind)
        {
            case OfferKind.Peace:
                if (r.Stance != Stance.War) return "Not at war";
                if (!IsHuman(to) && WantsItAll(to, from)) return "They want the whole state";
                // Tired of it, losing, or both. Days count from the declaration.
                // Hatred makes a war last: deep enough and it takes months more.
                var mood = ((float)Days - r.Since) * 0.7f + (PowerOf(from) / Math.Max(1f, PowerOf(to)) - 1f) * 40f + Math.Min(0, opinion + 30) * 0.6f;
                return mood >= 25f ? null : "They still think they can win";
            case OfferKind.Trade:
                if (r.Stance == Stance.War) return "You are at war";
                if (r.Trade) return "Already trading";
                return opinion >= Rules.TradeOpinion ? null : $"Opinion too low (needs {Rules.TradeOpinion:0})";
            default:
                if (r.Stance != Stance.Peace) return r.Stance == Stance.War ? "You are at war" : "Already allied";
                return opinion >= Rules.AllianceOpinion ? null : $"Opinion too low (needs {Rules.AllianceOpinion:0})";
        }
    }

    /// <summary>Ask another faction for something. Computer factions answer at once; the player gets an <see cref="Offer"/>.</summary>
    public bool Propose(Faction from, Faction to, OfferKind kind)
    {
        if (to == Player)
        {
            if (_offers.Any(o => o.From == from && o.Kind == kind)) return false;
            _offers.Add(new Offer(from, kind, (float)Days + 8f));
            Say(kind == OfferKind.Join ? $"{from.Name} wants to join {to.Name}" : $"{from.Name} offers {Words(kind)}", from);
            return false;
        }
        if (WhyRefuse(from, to, kind) is not null) return false;
        Agree(from, to, kind);
        return true;
    }

    /// <summary>What the computer would answer if it were the player.</summary>
    public bool WouldAccept(Offer offer) => Player is { } me && WhyRefuse(offer.From, me, offer.Kind) is null;

    public void Answer(Offer offer, bool accept)
    {
        if (!_offers.Remove(offer) || Player is null) return;
        if (accept) Agree(offer.From, Player, offer.Kind);
        else Feel(offer.From, Player, -4);
    }

    private void Agree(Faction a, Faction b, OfferKind kind)
    {
        var r = Between(a, b);
        // The world may have moved on while an offer sat on the table.
        if (StateOf(a).IsOut || StateOf(b).IsOut || (kind == OfferKind.Peace) != (r.Stance == Stance.War)) return;
        if (kind == OfferKind.Join)
        {
            Unite(a, b);
            return;
        }
        switch (kind)
        {
            case OfferKind.Peace:
                (r.Stance, r.TruceUntil, r.Since) = (Stance.Peace, (float)Days + Rules.TruceDays, (float)Days);
                foreach (var c in _counties)
                    if (c.Owner is { } o && c.Capturer is { } x && ((o == a && x == b) || (o == b && x == a))) (c.Capturer, c.CaptureProgress) = (null, 0);
                CallOffBattles();
                Feel(a, b, 15);
                Feel(b, a, 15);
                break;
            case OfferKind.Trade:
                r.Trade = true;
                Feel(a, b, 8);
                Feel(b, a, 8);
                break;
            case OfferKind.Alliance:
                r.Stance = Stance.Alliance;
                r.Since = (float)Days;
                Feel(a, b, 10);
                Feel(b, a, 10);
                break;
        }
        _offers.RemoveAll(o => o.Kind == kind && (o.From == a || o.From == b) && (a == Player || b == Player));
        Announce($"{a.Name} and {b.Name} agree to {Words(kind)}", a, b);
    }

    private static string Words(OfferKind kind) => kind switch { OfferKind.Peace => "peace", OfferKind.Trade => "a trade deal", _ => "an alliance" };

    public bool SendGift(Faction from, Faction to)
    {
        if (StateOf(to).IsOut || AtWar(from, to) || !Pay(from, Rules.GiftCost)) return false;
        StateOf(to).Stock += Rules.GiftCost;
        Feel(to, from, Rules.GiftOpinion);
        Say($"{from.Name} sends a gift to {to.Name}", from, to);
        return true;
    }

    private void DriftOpinions()
    {
        foreach (var a in Factions)
            foreach (var b in Factions)
            {
                if (a == b || StateOf(a).IsOut || StateOf(b).IsOut) continue;
                var r = Between(a, b);
                var resting = (r.Trade ? 25f : 0f) + (r.Stance == Stance.Alliance ? 35f : r.Stance == Stance.War ? -60f : 0f) - Math.Min(40f, SharedBorder(a, b) * 5f);
                // With no free land left to grow into, neighbours start to look like the next step.
                if (SharedBorder(a, b) > 0 && !_counties.Any(c => c.Owner is null && c.Province.Neighbors.Any(n => _counties[n].Owner == a))) resting -= 20f;
                foreach (var f in Factions)
                    if (f != a && f != b && AtWar(a, f)) resting += AtWar(b, f) ? 20f : Between(b, f).Stance == Stance.Alliance ? -20f : 0f;
                var now = _opinions[a.Index, b.Index];
                _opinions[a.Index, b.Index] = now + Math.Clamp(resting - now, -0.8f, 0.8f);
            }
        _offers.RemoveAll(o => o.Expires < Days || StateOf(o.From).IsOut);
    }

    /// <summary>How many of a's counties touch b's.</summary>
    private int SharedBorder(Faction a, Faction b) =>
        _counties.Count(c => c.Owner == a && c.Province.Neighbors.Any(n => _counties[n].Owner == b));
}
