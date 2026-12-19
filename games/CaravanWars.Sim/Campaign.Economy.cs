namespace CaravanWars.Sim;

public enum Good { Food, Fuel, Scrap, Wares }

/// <summary>What people live off. Counts include their families.</summary>
public enum Livelihood { Farmer, Worker, Trader, Jobless }

/// <summary>How much of everything made the government takes.</summary>
public enum Levy { Low, Normal, High }

/// <summary>The trade between two neighbouring counties.</summary>
public sealed class TradeRoute(Province a, Province b, bool road)
{
    /// <summary>Goods a day by kind: positive goes from A to B.</summary>
    internal readonly float[] Flow = new float[4];

    public Province A => a;
    public Province B => b;
    public bool Road => road;
    public float FlowOf(Good good) => Flow[(int)good];
    public float Volume => Flow.Sum(MathF.Abs);
    /// <summary>The most that can pass in a day. Zero means the border is closed.</summary>
    public float Capacity { get; internal set; }
    /// <summary>Enemy soldiers are in the way.</summary>
    public bool Blocked { get; internal set; }
}

/// <summary>A faction's people in figures.</summary>
public readonly record struct Census(float People, float Jobless, float Wealth, float Life, float Trade)
{
    public float WealthEach => People < 1 ? 0 : Wealth / People * 100f;
}

/// <summary>
/// The people's own economy, worked out once a day. Every county has households in four kinds of work, a
/// market with a price for each good, and traders who carry goods to whichever neighbour pays more. The
/// government's stores are separate: they are filled by the levy on what people make.
/// </summary>
public sealed partial class Campaign
{
    private const int GoodKinds = 4, WorkKinds = 4, Jobless = (int)Livelihood.Jobless;

    private TradeRoute[] Edges { get; }
    /// <summary>One for every pair of neighbouring counties, always the same ones in the same order.</summary>
    public IReadOnlyList<TradeRoute> TradeRoutes => Edges;

    public Census CensusOf(Faction f)
    {
        float people = 0, jobless = 0, wealth = 0, life = 0;
        foreach (var c in _counties)
        {
            if (c.Owner != f) continue;
            people += c.People;
            jobless += c.Folk[Jobless];
            wealth += c.Wealth;
            life += c.Life * c.People;
        }
        var trade = Edges.Where(e => OwnerOf(e.A) == f || OwnerOf(e.B) == f).Sum(e => e.Volume);
        return new Census(people, jobless, wealth, people < 1 ? 0 : life / people, trade);
    }

    private float LifeIn(Faction f) => CensusOf(f).Life;

    public void SetLevy(Faction f, Levy levy) => StateOf(f).Levy = levy;

    /// <summary>Put the survivors in place and let the markets find their feet before day one.</summary>
    private void Settle()
    {
        foreach (var c in _counties)
        {
            c.Folk[Jobless] = Rules.Survivors(c.Province.PeopleBefore);
            CountJobs(c);
            for (var j = 0; j < Jobless; j++) Move(c, Jobless, j, Math.Min(c.Jobs[j], c.Folk[Jobless]));
            for (var j = 0; j < WorkKinds; j++)
            {
                c.Savings[j] = c.Folk[j] * 0.04f;
                c.Lives[j] = c.Life;
            }
            for (var g = 0; g < GoodKinds; g++) c.Price[g] = Rules.BasePrice((Good)g);
        }
        for (var day = 0; day < 20; day++) RunMarkets();
    }

    private void CountJobs(County c)
    {
        c.Jobs[(int)Livelihood.Farmer] = Rules.LandJobs + (c.Has(BuildingKind.Farm) ? Rules.FarmJobs : 0);
        c.Jobs[(int)Livelihood.Worker] = 200 + c.People * 0.2f + (IsCapital(c) ? Rules.CityJobs : 0) + c.Buildings.Sum(Rules.WorkerJobs) + c.RestoredSites.Sum(s => Rules.WorkerJobs(s.Kind));
        c.Jobs[(int)Livelihood.Trader] = 60 + c.People * 0.04f + c.TradeVolume * 25f + (c.Has(BuildingKind.TradingPost) ? 600 : 0);
    }

    /// <summary>Households change work and take their savings along.</summary>
    private static void Move(County c, int from, int to, float count)
    {
        count = Math.Min(count, c.Folk[from]);
        if (count <= 0) return;
        var savings = c.Savings[from] * count / c.Folk[from];
        c.Folk[from] -= count;
        c.Savings[from] -= savings;
        c.Folk[to] += count;
        c.Savings[to] += savings;
    }

    /// <summary>People go: the jobless first, then everyone alike.</summary>
    private static float Leave(County c, float count)
    {
        var idle = Math.Min(count, c.Folk[Jobless] * 0.8f);
        var rest = Math.Min(1f, (count - idle) / Math.Max(1f, c.People - idle));
        var savings = 0f;
        for (var j = 0; j < WorkKinds; j++)
        {
            var go = j == Jobless ? idle + (c.Folk[j] - idle) * rest : c.Folk[j] * rest;
            if (c.Folk[j] <= 0) continue;
            var taken = c.Savings[j] * go / c.Folk[j];
            c.Folk[j] -= go;
            c.Savings[j] -= taken;
            savings += taken;
        }
        return savings;
    }

    private void RunEconomy()
    {
        RunMarkets();
        Hire();
        GrowAndMigrate();
        Unrest();
    }

    private void RunMarkets()
    {
        foreach (var c in _counties)
        {
            CountJobs(c);
            var share = c.Owner is { } o ? 1f - Rules.ShareOf(StateOf(o).Levy) : 1f;
            var output = OutputOf(c) * Rules.OutputPerYield;
            (c.Made[0], c.Made[1], c.Made[2]) = (output.Food, output.Fuel, output.Scrap);
            for (var g = 0; g < 3; g++) c.Store[g] += c.Made[g] * share;

            // A workshop buys its scrap like anyone else, and stands idle without it.
            var need = c.Has(BuildingKind.Workshop) ? Rules.WorkshopScrap * c.Staffing(Livelihood.Worker) : 0;
            var used = Math.Min(need, c.Store[2] * 0.7f);
            c.Store[2] -= used;
            c.Made[3] = (need > 0 ? Rules.WorkshopWares * used / Rules.WorkshopScrap : 0) + c.Folk[(int)Livelihood.Worker] / 1000f * Rules.HandmadeWares;
            c.Store[3] += c.Made[3];
            for (var j = 0; j < GoodKinds; j++) c.Wanted[j] = c.People / 1000f * Rules.Want((Good)j);
            // Comforts follow money; bread does not.
            c.Wanted[3] *= Math.Clamp(0.4f + c.WealthEach / 20f, 0.4f, 2.5f);
            // And when something other than food is dear, people make do with less of it.
            for (var j = 1; j < GoodKinds; j++) c.Wanted[j] *= Math.Clamp(1f / MathF.Max(0.1f, c.PriceLevel((Good)j)), 0.45f, 1.4f);
            c.Wanted[2] += need;
            Array.Clear(c.In);
            Array.Clear(c.Out);
        }

        CarryGoods();

        foreach (var c in _counties)
        {
            var income = new float[WorkKinds];
            var enough = new float[GoodKinds];
            for (var g = 0; g < GoodKinds; g++)
            {
                var basePrice = Rules.BasePrice((Good)g);
                var wanted = c.Wanted[g] - (g == 2 && c.Has(BuildingKind.Workshop) ? Rules.WorkshopScrap * c.Staffing(Livelihood.Worker) : 0);
                var got = Math.Min(wanted, c.Store[g]);
                c.Got[g] = got;
                enough[g] = wanted <= 0.001f ? 1 : got / wanted;
                // Dear when there is little beyond today's wants, cheap when the shelves are full.
                var level = Math.Clamp(1f + 0.75f * (c.Wanted[g] * 2f - c.Store[g]) / Math.Max(0.2f, Math.Min(c.Wanted[g] * 2f, c.Store[g])), 0.3f, 2.5f);
                c.Price[g] += (level * basePrice - c.Price[g]) * 0.2f;
                c.Store[g] -= got;
                c.Store[g] = Math.Min(c.Store[g], c.Wanted[g] * 6f + 4f) * 0.97f;
            }
            // What was sold pays the people who made it.
            var sold = 1f - (c.Owner is { } o ? Rules.ShareOf(StateOf(o).Levy) : 0f);
            income[0] = Math.Min(c.Made[0] * sold, c.Got[0] + c.Out[0]) * c.Price[0];
            for (var g = 1; g < GoodKinds; g++) income[1] += Math.Min(c.Made[g] * (g == 3 ? 1f : sold), c.Got[g] + c.Out[g] + (g == 2 ? 3f : 0f)) * c.Price[g];
            // The levy is spent in the county that houses it: soldiers, builders and clerks.
            income[1] += IsCapital(c) ? c.Folk[1] * 0.002f : c.Folk[1] * 0.001f;
            income[2] = _margins[c.Province.Index] + c.Got.Select((x, g) => x * c.Price[g]).Sum() * 0.15f;
            income[3] = c.Folk[Jobless] * 0.0012f;

            var life = 0f;
            var keep = 1f - Rules.SavingsLost(c.Owner is { } taker ? StateOf(taker).Levy : null);
            for (var j = 0; j < WorkKinds; j++)
            {
                if (c.Folk[j] < 1) { c.Lives[j] = c.Life; continue; }
                var thousands = c.Folk[j] / 1000f;
                float Cost(int g) => thousands * Rules.Want((Good)g) * c.Price[g];
                var purse = c.Savings[j] + income[j];
                // Food first, then fuel, then the rest. Neighbours and kitchens keep the penniless half fed.
                var food = purse <= 0 ? 0 : Math.Min(1f, purse / Math.Max(0.01f, Cost(0)));
                purse = Math.Max(0, purse - Cost(0) * enough[0]);
                var fuel = Math.Min(1f, purse / Math.Max(0.01f, Cost(1)));
                purse = Math.Max(0, purse - Cost(1) * enough[1]);
                var wares = Math.Min(1f, purse * 0.5f / Math.Max(0.01f, Cost(3)));
                purse = Math.Max(0, purse - Cost(3) * enough[3] * wares - Cost(2) * enough[2]);
                c.Savings[j] = purse * keep;
                var each = c.Savings[j] / c.Folk[j] * 100f;
                var target = 45f * enough[0] * (0.5f + 0.5f * food) + 12f * enough[1] * fuel + 18f * enough[3] * wares + 25f * each / (each + 12f);
                c.Lives[j] += (target - c.Lives[j]) * 0.12f;
                life += c.Lives[j] * c.Folk[j];
            }
            if (c.People >= 1) c.Life = life / c.People;
        }
    }

    private float[] _margins = [];

    /// <summary>Who may trade across a county line, from 0 to 1.</summary>
    private float Openness(County a, County b)
    {
        if (a.Owner is null || b.Owner is null) return 0.35f;
        if (a.Owner == b.Owner) return 1f;
        var r = Between(a.Owner, b.Owner);
        return r.Stance == Stance.War ? 0f : r.Trade || r.Stance == Stance.Alliance ? 0.7f : 0f;
    }

    /// <summary>Is an army in this county in the way of its owner's trade?</summary>
    private bool IsCutOff(County c) => _armies.Any(a => a.Province == c.Province && a.IsPresent && c.Owner is { } o && AtWar(a.Faction, o));

    private void CarryGoods()
    {
        if (_margins.Length == 0) _margins = new float[_counties.Length];
        Array.Clear(_margins);
        var cut = _counties.Select(IsCutOff).ToArray();
        var leaving = new float[_counties.Length, GoodKinds];
        foreach (var e in Edges)
        {
            var a = _counties[e.A.Index];
            var b = _counties[e.B.Index];
            e.Blocked = cut[e.A.Index] || cut[e.B.Index];
            var road = !e.Road ? Rules.TrackTrade : a.RoadRepaired && b.RoadRepaired ? Rules.RoadTrade : Rules.BrokenRoadTrade;
            e.Capacity = e.Blocked ? 0 : (road + (a.Has(BuildingKind.TradingPost) ? Rules.PostTrade : 0) + (b.Has(BuildingKind.TradingPost) ? Rules.PostTrade : 0)) * Openness(a, b);
            if (e.Capacity <= 0)
            {
                Array.Clear(e.Flow);
                continue;
            }
            for (var g = 0; g < GoodKinds; g++)
            {
                // Routes grow while they pay, wither when they stop, and end quickly once they lose money.
                var gap = (b.Price[g] - a.Price[g]) / Rules.BasePrice((Good)g);
                var pays = MathF.Abs(gap) < 0.1f ? 0 : gap - MathF.Sign(gap) * 0.1f;
                e.Flow[g] = e.Flow[g] * (e.Flow[g] * gap < 0 ? 0.5f : 0.94f) + pays * e.Capacity * 0.14f;
            }
            var over = e.Volume / e.Capacity;
            if (over > 1) for (var g = 0; g < GoodKinds; g++) e.Flow[g] /= over;
            for (var g = 0; g < GoodKinds; g++) leaving[(e.Flow[g] > 0 ? e.A : e.B).Index, g] += MathF.Abs(e.Flow[g]);
        }
        // Nobody ships more than half of what is on the shelves.
        var had = _counties.Select(c => (float[])c.Store.Clone()).ToArray();
        foreach (var e in Edges)
            for (var g = 0; g < GoodKinds; g++)
            {
                if (e.Flow[g] == 0) continue;
                var (from, to) = e.Flow[g] > 0 ? (_counties[e.A.Index], _counties[e.B.Index]) : (_counties[e.B.Index], _counties[e.A.Index]);
                var all = leaving[from.Province.Index, g];
                var part = Math.Min(1f, had[from.Province.Index][g] * 0.5f / Math.Max(0.001f, all));
                e.Flow[g] *= part;
                var amount = MathF.Abs(e.Flow[g]);
                from.Store[g] -= amount;
                to.Store[g] += amount;
                from.Out[g] += amount;
                to.In[g] += amount;
                var margin = amount * Math.Max(0, to.Price[g] - from.Price[g]) * 0.5f;
                _margins[from.Province.Index] += margin;
                _margins[to.Province.Index] += margin;
            }
    }

    private void Hire()
    {
        foreach (var c in _counties)
            for (var j = 0; j < Jobless; j++)
            {
                var open = c.Jobs[j] - c.Folk[j];
                if (open < 0) Move(c, j, Jobless, -open * 0.2f);
                else
                {
                    Move(c, Jobless, j, Math.Min(open, c.Folk[Jobless] * 0.2f));
                    // Nobody idle to take the job: draw a few from whoever lives worst.
                    if (c.Folk[Jobless] > c.People * 0.03f) continue;
                    var worst = Enumerable.Range(0, Jobless).Where(k => k != j).MinBy(k => c.Lives[k]);
                    if (c.Lives[worst] < c.Lives[j] - 4) Move(c, worst, j, Math.Min(c.Jobs[j] - c.Folk[j], c.Folk[worst] * 0.03f));
                }
            }
    }

    private void GrowAndMigrate()
    {
        foreach (var c in _counties)
        {
            // Good years bring children and newcomers from the wilds; hunger kills.
            var rate = c.Life >= 35 ? (c.Life - 35) / 65f * 0.002f : (c.Life - 35) / 35f * 0.006f;
            for (var j = 0; j < WorkKinds; j++) c.Folk[j] *= 1 + rate;
        }
        foreach (var e in Edges)
        {
            if (e.Capacity <= 0) continue;
            var (a, b) = (_counties[e.A.Index], _counties[e.B.Index]);
            var pull = Appeal(b) - Appeal(a);
            if (MathF.Abs(pull) < 4) continue;
            var (from, to) = pull > 0 ? (a, b) : (b, a);
            var count = from.People * Math.Min(0.004f, (MathF.Abs(pull) - 4) * 0.00012f);
            if (from.People - count < 300) continue;
            var savings = Leave(from, count);
            to.Folk[Jobless] += count;
            to.Savings[Jobless] += savings;
        }

        static float Appeal(County c) => c.Life + 30f * Math.Clamp((c.Jobs.Sum() - c.People) / Math.Max(1, c.People), -0.5f, 0.5f);
    }

    private void Unrest()
    {
        foreach (var c in _counties)
        {
            if (c.Owner is not { } o || IsCapital(c) || c.Life >= Rules.UnrestLife || c.Influence[o.Index] >= Rules.RevoltInfluence) continue;
            if (_armies.Any(a => a.Faction == o && a.IsPresent && a.Province == c.Province)) continue;
            Take(c, null);
            Say($"{c.Province.Name} County throws out {o.Name}", o);
        }
    }
}
