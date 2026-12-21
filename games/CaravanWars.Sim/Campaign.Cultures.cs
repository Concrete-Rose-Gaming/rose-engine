using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>Who the people are, and how happy they are with their lives and their rulers.</summary>
public sealed partial class Campaign
{
    public IReadOnlyList<Culture> Cultures { get; }

    /// <summary>Everyone gets a culture: most are of the county's own, some of the neighbours', and some were driven here by the war.</summary>
    private void SettleCultures()
    {
        var home = _counties.Select(c => Cultures.LastOrDefault(x => x.IsAtHomeIn(c.Province))).ToArray();
        var wanderers = Cultures.Where(x => x.IsEverywhere).ToArray();
        foreach (var c in _counties)
        {
            c.Mix = new float[Cultures.Count];
            c.Moods = new float[Cultures.Count];
            var strangers = wanderers.Length == 0 ? 0 : Infrastructure.InterstatesIn(c.Province).Count > 0 ? 0.18f : 0.08f;
            foreach (var x in wanderers) c.Mix[x.Index] += strangers / wanderers.Length;
            foreach (var n in c.Province.Neighbors) if (home[n] is { } x) c.Mix[x.Index] += 0.2f / c.Province.Neighbors.Count;
            if (home[c.Province.Index] is { } own) c.Mix[own.Index] += 1f - c.Mix.Sum();
            var all = c.Mix.Sum();
            if (all <= 0) (c.Mix[0], all) = (1, 1);
            for (var k = 0; k < c.Mix.Length; k++) c.Mix[k] /= all;
        }
        foreach (var f in Factions) StateOf(f).Culture = MainCultureOf(CountyOf(f.Capital));
        foreach (var c in _counties)
        {
            foreach (var x in Cultures) c.Moods[x.Index] = Math.Clamp(FeelingsOf(c, x).Sum(r => r.Points), 0, 100);
            Average(c);
        }
    }

    public Culture MainCultureOf(County c) => Cultures.MaxBy(x => c.Mix[x.Index])!;

    /// <summary>0 for strangers, a third for the same group, 1 for one's own.</summary>
    private static float Kinship(Culture a, Culture b) => a == b ? 1f : a.Group == b.Group ? 0.34f : 0f;

    /// <summary>The share of a county that is like the rulers of a faction. People of the same group count a little.</summary>
    public float KinIn(County c, Faction f)
    {
        var sum = 0f;
        foreach (var x in Cultures) sum += c.Mix[x.Index] * Kinship(x, StateOf(f).Culture);
        return sum;
    }

    /// <summary>Everything that decides how happy one culture in a county will be in the end. The points add up to that, from 0 to 100.</summary>
    public List<Feeling> FeelingsOf(County c, Culture x)
    {
        var all = new List<Feeling>();
        void Add(string why, float points) { if (MathF.Abs(points) >= 0.5f) all.Add(new(why, points)); }
        all.Add(new("Getting by", Rules.PlainHappiness));
        Add(c.Life >= Rules.PlainLife ? "Living well" : "Living badly", Math.Clamp((c.Life - Rules.PlainLife) * 0.6f, -30, 15));
        if (InDanger(c)) Add("Fighting here", -15);
        Add(Wish(x.Taste, Satisfied(c, x) >= 0.5f), (Satisfied(c, x) - 0.5f) * 2 * Rules.TasteHappiness);
        if (c.Owner is not { } o) return all;

        var state = StateOf(o);
        Add(state.Levy == Levy.High ? "High levy" : "Low levy", state.Levy switch { Levy.Low => 5, Levy.High => -10, _ => 0 });
        var kin = Kinship(x, state.Culture);
        if (c.SelfRule) Add("They rule themselves", Rules.SelfRuleHappiness);
        else if (kin == 1) Add(state.Creed == Creed.OwnFirst ? "Their own rule, and come first" : "Their own rule", state.Creed == Creed.OwnFirst ? 15 : 7);
        else if (state.Creed == Creed.OwnFirst) Add(kin > 0 ? "Second to the rulers' own" : "Treated as strangers", kin > 0 ? -8 : -18);
        else Add("Ruled by strangers", kin > 0 ? -3 : -9);
        if (kin < 1 && !c.SelfRule) Add(o.Doctrine.StrangersSay, o.Doctrine.Strangers);
        Add("Workers come first", o.Doctrine.Workers * c.PeopleIn(Livelihood.Worker) / Math.Max(1, c.People));
        Add("Shops belong to everyone now", o.Doctrine.Traders * c.PeopleIn(Livelihood.Trader) / Math.Max(1, c.People));
        if (state.Capital is { } seat && !c.SelfRule) Add("Far from the capital", -12 * Math.Clamp((Vector2.Distance(seat.Center, c.Province.Center) - 100f) / 300f, 0, 1));
        Add("Used to your rule", Math.Min(Rules.CustomHappiness, c.Ruled * Rules.CustomHappiness / Rules.CustomDays));
        Add("Taken by force", -Rules.GrudgeHappiness * c.Grudge);
        Add("The war dead", -Math.Min(15, state.Grief));
        Add("Taken as soldiers", -Math.Min(12, c.Drafted));
        Add("Help from the government", Rules.ReliefHappiness * c.Relief);
        Add(c.LatelyWhy, c.Lately);
        return all;
    }

    /// <summary>How much of what it cares about a culture finds here, 0 to 1.</summary>
    private float Satisfied(County c, Culture x) => x.Taste switch
    {
        Taste.Plenty => Math.Clamp(1.5f - c.PriceLevel(Good.Food), 0, 1),
        Taste.Trade => Math.Clamp(c.TradeVolume / 16f, 0, 1),
        Taste.Roads => Infrastructure.InterstatesIn(c.Province).Count == 0 ? 0.5f : c.RoadRepaired ? 1 : 0,
        Taste.LowLevy => c.Owner is null ? 0.6f : StateOf(c.Owner).Levy switch { Levy.Low => 1, Levy.High => 0, _ => 0.4f },
        Taste.Order => c.Has(BuildingKind.Fort) || c.Has(BuildingKind.Barracks) || c.Zones.Sum(z => z.Watch) >= 10 || (c.Owner is { } o && _armies.Any(a => a.Faction == o && a.Province == c.Province && a.IsPresent)) ? 1 : 0.2f,
        Taste.Work => Math.Clamp(1.1f - c.Folk[Jobless] / Math.Max(1, c.People) * 3f, 0, 1),
        Taste.OwnWays => c.Owner is null || c.SelfRule || StateOf(c.Owner).Culture == x ? 1 : StateOf(c.Owner).Culture.Group == x.Group ? 0.5f : 0,
        Taste.Machines => c.RestoredSites.Count > 0 ? 1 : Infrastructure.SitesIn(c.Province).Any() ? 0 : 0.5f,
        _ => c.Owner is { } ruler && Factions.Any(f => AtWar(f, ruler)) ? 0 : 1,
    };

    private static string Wish(Taste taste, bool has) => taste switch
    {
        Taste.Plenty => has ? "Food is cheap" : "Food is dear",
        Taste.Trade => has ? "Trade is lively" : "Too little trade",
        Taste.Roads => has ? "The interstate works" : "The interstate is in ruins",
        Taste.LowLevy => has ? "Left alone by the levy" : "The levy takes too much",
        Taste.Order => has ? "Soldiers keep order" : "Nobody keeps order",
        Taste.Work => has ? "There is work" : "Too many without work",
        Taste.OwnWays => has ? "Free to be themselves" : "Not ruled by their own",
        Taste.Machines => has ? "The old machines run" : "The old machines stand still",
        _ => has ? "Peace at last" : "Another war",
    };

    /// <summary>What a taste asks for, for the interface.</summary>
    public static string Wants(Taste taste) => taste switch
    {
        Taste.Plenty => "cheap food", Taste.Trade => "lively trade", Taste.Roads => "working interstates", Taste.LowLevy => "a low levy", Taste.Order => "soldiers nearby",
        Taste.Work => "work for everyone", Taste.OwnWays => "rulers of their own kind", Taste.Machines => "restored sites", _ => "peace",
    };

    /// <summary>Once a day: moods follow what is going on, old grief fades, and neighbours grow alike.</summary>
    private void FeelDay()
    {
        foreach (var f in Factions) StateOf(f).Grief *= 0.97f;
        foreach (var c in _counties)
        {
            if (c.Owner is not null) c.Ruled++;
            c.Grudge *= 0.975f;
            c.Drafted *= 0.96f;
            c.Relief *= 0.95f;
            c.Lately *= 0.97f;
            foreach (var x in Cultures)
            {
                var target = 0f;
                foreach (var r in FeelingsOf(c, x)) target += r.Points;
                c.Moods[x.Index] += (Math.Clamp(target, 0, 100) - c.Moods[x.Index]) * 0.1f;
            }
            // Children take after the people around them, as long as life is good; those without a home of their own soonest.
            var main = MainCultureOf(c);
            foreach (var x in Cultures)
            {
                if (x == main || c.Moods[x.Index] < 45) continue;
                var change = c.Mix[x.Index] * (x.IsEverywhere ? 0.0012f : x.Group == main.Group ? 0.0008f : 0.0004f);
                c.Mix[x.Index] -= change;
                c.Mix[main.Index] += change;
            }
            var before = IsRestless(c);
            Average(c);
            if (!before && IsRestless(c) && c.Owner is { } o) Say($"{c.Province.Name} County is restless", o);
        }
    }

    private void Average(County c)
    {
        var sum = 0f;
        foreach (var x in Cultures) sum += c.Moods[x.Index] * c.Mix[x.Index];
        c.Happiness = sum;
    }

    /// <summary>People turn against whoever runs the county.</summary>
    private static bool IsRestless(County c) => c.Happiness < Rules.RestlessHappiness;

    /// <summary>Unhappy people work less, happy ones a little more.</summary>
    private static float Effort(County c) => Math.Clamp(1f + (c.Happiness - 50f) * (c.Happiness < 50 ? 0.006f : 0.003f), 0.75f, 1.12f);

    /// <summary>Soldiers who do not come back are mourned all over the land.</summary>
    private void Mourn(Faction f, float dead)
    {
        if (StateOf(f).IsOut || dead <= 0) return;
        StateOf(f).Grief = Math.Min(30, StateOf(f).Grief + dead / Math.Max(3000, CensusOf(f).People) * Rules.GriefPerDead);
    }

    private static void Draft(County c, float men) => c.Drafted = Math.Min(20, c.Drafted + men / Math.Max(500, c.People) * Rules.DraftPerMan);

    /// <summary>Who goes when people leave: the unhappy more than the others. Returns their cultures as shares.</summary>
    private static float[] Depart(County c, float count)
    {
        var all = c.People;
        var going = new float[c.Mix.Length];
        var weight = 0f;
        for (var k = 0; k < going.Length; k++) weight += going[k] = c.Mix[k] * (1.6f - c.Moods[k] / 100f);
        if (weight <= 0 || all <= count) return (float[])c.Mix.Clone();
        var rest = 0f;
        for (var k = 0; k < going.Length; k++)
        {
            going[k] /= weight;
            rest += c.Mix[k] = Math.Max(0, c.Mix[k] * all - going[k] * count);
        }
        for (var k = 0; k < going.Length; k++) c.Mix[k] /= rest;
        return going;
    }

    /// <summary>Newcomers bring their ways along. Call it before they are counted.</summary>
    private static void Mingle(County c, float count, float[] mix)
    {
        var all = c.People;
        if (all + count <= 0) return;
        for (var k = 0; k < mix.Length; k++) c.Mix[k] = (c.Mix[k] * all + mix[k] * count) / (all + count);
    }

    // --- What a government can do about it.

    public void SetCreed(Faction f, Creed creed) => StateOf(f).Creed = creed;

    public string? CannotSendRelief(Faction f, Province p)
    {
        var c = CountyOf(p);
        if (c.Owner != f) return "Not your county";
        if (IsBattlefield(c)) return "There is a battle here";
        if (c.Relief > 0.6f) return "Help is still arriving";
        return StateOf(f).Stock.Covers(Rules.ReliefCost) ? null : "Cannot afford it";
    }

    /// <summary>Food and building material for a county. It is remembered for a few weeks.</summary>
    public bool SendRelief(Faction f, Province p)
    {
        if (CannotSendRelief(f, p) is not null || !Pay(f, Rules.ReliefCost)) return false;
        var c = CountyOf(p);
        c.Relief = 1;
        c.Grudge *= 0.7f;
        return true;
    }
}
