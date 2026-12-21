using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>What a household can be short of. The worst one is what it leaves for.</summary>
public enum Need { Food, Work, Safety, Fuel, Wares, Respect }

/// <summary>People on the road to a county where they hope to find what they lack.</summary>
public sealed class Migrants
{
    internal readonly List<Province> Path = new();

    public required Province From { get; init; }
    public required Need Reason { get; init; }
    public float Count { get; internal set; }
    internal float Savings { get; set; }
    /// <summary>Their cultures, as shares.</summary>
    internal float[] Mix { get; init; } = [];
    public float ShareOf(Culture culture) => Mix[culture.Index];
    /// <summary>The county they have reached, or are walking out of.</summary>
    public required Province Province { get; set; }
    /// <summary>Counties still ahead, next first.</summary>
    public IReadOnlyList<Province> Route => Path;
    public float Progress { get; internal set; }
    public Province Destination => Path.Count > 0 ? Path[^1] : Province;
    public Vector2 Position => Path.Count == 0 ? Province.Center : Vector2.Lerp(Province.Center, Path[0].Center, Progress);
}

/// <summary>People on the move: households that leave for a better place, and those that join an army.</summary>
public sealed partial class Campaign
{
    private readonly List<Migrants> _migrants = new();
    public IReadOnlyList<Migrants> Migrants => _migrants;

    /// <summary>Remember how badly off a kind of household is, 0 to 1, and what it lacks most.</summary>
    private void Judge(County c, int j, float fed, float warm, float supplied)
    {
        Span<float> lack = stackalloc float[6];
        lack[(int)Need.Food] = 1f - fed;
        lack[(int)Need.Work] = j == Jobless ? 0.5f : 0;
        lack[(int)Need.Safety] = InDanger(c) ? 0.8f : 0;
        lack[(int)Need.Fuel] = 0.35f * (1f - warm);
        lack[(int)Need.Wares] = 0.28f * (1f - supplied);
        lack[(int)Need.Respect] = Math.Clamp((Rules.RestlessHappiness + 5 - c.Happiness) / 40f, 0, 0.8f);
        var worst = 0;
        for (var n = 1; n < lack.Length; n++) if (lack[n] > lack[worst]) worst = n;
        c.Lacks[j] = (Need)worst;
        // One bad day is not enough to pack up for, but soldiers at the door are.
        c.Unmet[j] += (lack[worst] - c.Unmet[j]) * ((Need)worst == Need.Safety ? 1f : 0.25f);
    }

    /// <summary>A battle, or troops taking the county from its owner.</summary>
    private bool InDanger(County c) => (c.Owner is not null && c.Capturer is not null) || _armies.Any(a => a.Province == c.Province && a.IsFighting);

    private void SetOut()
    {
        foreach (var c in _counties)
        {
            c.Left *= 0.8f;
            c.Arrived *= 0.8f;
        }
        var day = (int)Math.Round(Days);
        var heading = new float[_counties.Length];
        foreach (var m in _migrants) heading[m.Destination.Index] += m.Count;
        var going = new float[WorkKinds];
        foreach (var c in _counties)
        {
            // Families gather for a few days and leave together.
            if ((day + c.Province.Index) % Rules.GatherDays != 0) continue;
            List<(Province To, List<Province> Way, float Days)>? reach = null;
            foreach (var need in Enum.GetValues<Need>())
            {
                var count = 0f;
                for (var j = 0; j < WorkKinds; j++)
                {
                    going[j] = c.Lacks[j] == need ? c.Folk[j] * Rules.Leaving(c.Unmet[j]) * Rules.GatherDays : 0;
                    count += going[j];
                }
                if (count < Rules.SmallestGroup || c.People - count < 500) continue;
                reach ??= WithinWalk(c.Province);
                var stay = Draw(c, need, count, 0);
                var best = reach.Select(r => (r.Way, Score: Draw(_counties[r.To.Index], need, count, heading[r.To.Index]) - r.Days * 2f, r.To.Index))
                    .Where(r => r.Score > stay + 8).OrderByDescending(r => r.Score).ThenBy(r => r.Index).FirstOrDefault();
                if (best.Way is null) continue;
                var savings = 0f;
                var mix = Depart(c, count);
                for (var j = 0; j < WorkKinds; j++)
                {
                    if (going[j] <= 0) continue;
                    var taken = c.Savings[j] * going[j] / c.Folk[j];
                    c.Folk[j] -= going[j];
                    c.Savings[j] -= taken;
                    savings += taken;
                }
                var group = new Migrants { From = c.Province, Province = c.Province, Reason = need, Count = count, Savings = savings, Mix = mix };
                group.Path.AddRange(best.Way);
                _migrants.Add(group);
                heading[best.Index] += count;
                c.Left += count * 0.2f;
                c.LeftFor = need;
                if (c.Owner == Player && count > c.People * 0.05f) Say($"{count:0} people leave {c.Province.Name} {Why(need)}", Player!);
            }
        }
    }

    public static string Why(Need need) => need switch
    {
        Need.Food => "to find food", Need.Work => "to find work", Need.Safety => "to get away from the fighting", Need.Fuel => "to find fuel", Need.Respect => "to get away from their rulers", _ => "to find a better life",
    };

    /// <summary>How good a county looks to people who lack something.</summary>
    /// <param name="coming">People already on their way there: they will want the same jobs and bread.</param>
    private float Draw(County c, Need need, float count, float coming)
    {
        var open = -c.Folk[Jobless] - coming;
        for (var j = 0; j < Jobless; j++) open += Math.Max(0, c.Jobs[j] - c.Folk[j]);
        var work = Math.Clamp(open / (count + 200f), -1f, 1f);
        var score = c.Life + (c.Happiness - 50f) * 0.15f + work * (need == Need.Work ? 30f : 12f) - coming / Math.Max(500f, c.People) * 60f;
        score += need switch
        {
            Need.Food => 18f * (1.3f - c.PriceLevel(Good.Food)), Need.Fuel => 8f * (1.3f - c.PriceLevel(Good.Fuel)), Need.Wares => 8f * (1.3f - c.PriceLevel(Good.Wares)), Need.Respect => (c.Happiness - 50f) * 0.6f, _ => 0,
        };
        return InDanger(c) ? score - 50f : score;
    }

    /// <summary>Every county people can walk to in reasonable time without crossing a battlefield. Borders do not stop them.</summary>
    private List<(Province To, List<Province> Way, float Days)> WithinWalk(Province from)
    {
        var days = new float[_counties.Length];
        Array.Fill(days, float.MaxValue);
        var cameFrom = new int[days.Length];
        days[from.Index] = 0;
        var open = new PriorityQueue<int, (float, int)>();
        open.Enqueue(from.Index, (0, from.Index));
        var found = new List<(Province, List<Province>, float)>();
        while (open.TryDequeue(out var i, out var at))
        {
            if (at.Item1 > days[i]) continue;
            if (i != from.Index)
            {
                var way = new List<Province>();
                for (var k = i; k != from.Index; k = cameFrom[k]) way.Add(Map.Provinces[k]);
                way.Reverse();
                found.Add((Map.Provinces[i], way, days[i]));
            }
            foreach (var n in Map.Provinces[i].Neighbors)
            {
                var d = days[i] + MarchDays(Map.Provinces[i], Map.Provinces[n], Rules.FamilySpeed);
                if (d >= days[n] || d > Rules.FarthestWalk || InDanger(_counties[n])) continue;
                (days[n], cameFrom[n]) = (d, i);
                open.Enqueue(n, (d, n));
            }
        }
        return found;
    }

    private void Walk(float days)
    {
        for (var i = 0; i < _migrants.Count; i++)
        {
            var m = _migrants[i];
            m.Progress += days / MarchDays(m.Province, m.Path[0], Rules.FamilySpeed);
            if (m.Progress < 1) continue;
            m.Province = m.Path[0];
            m.Path.RemoveAt(0);
            m.Progress = 0;
            // Fighting on the road ahead: they stay where they are for now.
            if (m.Path.Count > 0 && !InDanger(_counties[m.Path[0].Index])) continue;
            m.Path.Clear();
            var c = CountyOf(m.Province);
            Mingle(c, m.Count, m.Mix);
            Settle(c, m.Count, m.Savings);
            c.Arrived += m.Count * 0.2f;
            _migrants.RemoveAt(i--);
        }
    }

    /// <summary>People who come to a county start without work there.</summary>
    private static void Settle(County c, float count, float savings)
    {
        c.Folk[Jobless] += count;
        c.Savings[Jobless] += savings;
    }

    // --- Armies and the people around them.

    /// <summary>How many locals would join this army in a day, if its faction can feed them.</summary>
    public float VolunteersFor(Army army)
    {
        var c = CountyOf(army.Province);
        // Those without work come first, then whoever is badly off. They join a side they believe in.
        var willing = 0f;
        for (var j = 0; j < WorkKinds; j++) willing += WillingIn(c, j);
        return Math.Min(Math.Min(willing * 0.2f, 2f + army.Troops * 0.03f), 8f) * c.Influence[army.Faction.Index] / 100f * Math.Clamp(0.25f + c.Happiness / 66f, 0.3f, 1.4f) * army.Faction.Doctrine.Volunteers;
    }

    /// <summary>
    /// Recruits a faction could find on its own land: ready are those who would join an army today (people without
    /// work, or badly off, who trust it); the pool is everyone of fighting age there who trusts it enough to be asked.
    /// </summary>
    public (int Ready, int Pool) RecruitsOf(Faction f)
    {
        float ready = 0, pool = 0;
        foreach (var c in _counties.Where(c => c.Owner == f))
        {
            var trust = c.Influence[f.Index] / 100f;
            for (var j = 0; j < WorkKinds; j++) ready += WillingIn(c, j) * trust;
            pool += c.People * Rules.FightingAge * trust;
        }
        return ((int)MathF.Round(ready * f.Doctrine.Volunteers), (int)MathF.Round(pool));
    }

    private static float WillingIn(County c, int j) => c.Folk[j] * (j == Jobless ? 0.02f : c.Unmet[j] > Rules.InNeed ? 0.01f * c.Unmet[j] : 0f);

    /// <summary>Why nobody is joining this army where it is, or null if they are.</summary>
    public string? CannotSignUp(Army army)
    {
        var f = army.Faction;
        if (army.IsFighting) return "In battle";
        if (!army.IsPresent || army.IsMarching) return "On the march";
        var c = CountyOf(army.Province);
        if (c.Owner is { } o && o != f && !AtWar(o, f)) return $"{o.Name} would not allow it";
        if (c.Influence[f.Index] < Rules.SignUpInfluence) return "They do not trust you";
        if (c.People < 1000) return "Too few people left";
        if (VolunteersFor(army) < 0.2f) return "Nobody wants to join";
        if (StateOf(f).Stock.Food < Rules.SignUpFood || IncomeOf(f).Food < Rules.SignUpSpare) return "You need more food";
        return StateOf(f).Stock.Scrap < Rules.SignUpScrap ? "You need more scrap" : null;
    }

    public void SetSignUp(Army army, bool on) => army.SignsUp = on;

    /// <summary>Armies that stand somewhere take on locals as militia, or what the faction has in its place, at the usual price a head.</summary>
    private void SignUp()
    {
        foreach (var army in _armies)
        {
            army.Joined = 0;
            if (!army.SignsUp || CannotSignUp(army) is not null) continue;
            var c = CountyOf(army.Province);
            var men = VolunteersFor(army);
            var kind = army.Faction.Doctrine.Volunteer;
            var rule = Rules.Of(kind);
            if (!Pay(army.Faction, rule.Cost * (men / rule.Men))) continue;
            var willing = 0f;
            for (var j = 0; j < WorkKinds; j++) willing += WillingIn(c, j);
            Draft(c, men * 0.4f); // they chose it themselves
            var share = men / willing;
            for (var j = 0; j < WorkKinds; j++) c.Folk[j] -= WillingIn(c, j) * share; // their savings stay with the family
            army.Men[(int)kind] += men;
            army.Joined = men;
        }
    }

    public string? CannotSendHome(Army army) =>
        army.IsFighting ? "In battle" : !army.IsPresent || army.IsMarching ? "On the march" : CountyOf(army.Province).Owner != army.Faction ? "Only on your own land" : null;

    /// <summary>Some soldiers go back to being ordinary people of the county they are in, cheapest first.</summary>
    public bool SendHome(Army army)
    {
        if (CannotSendHome(army) is not null) return false;
        float left = Rules.SentHome;
        foreach (var k in Enum.GetValues<UnitKind>())
        {
            var go = Math.Min(left, army.Men[(int)k]);
            army.Men[(int)k] -= go;
            left -= go;
        }
        Settle(CountyOf(army.Province), Rules.SentHome - left, 0);
        army.SignsUp = false; // or they would be back tomorrow
        if (army.Troops < 2) _armies.Remove(army);
        return true;
    }
}
