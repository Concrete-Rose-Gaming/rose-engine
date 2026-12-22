namespace CaravanWars.Sim;

/// <summary>A standing formation a faction can raise: so many squads of each kind, which it keeps filled by itself.</summary>
public sealed record BattalionPlan(string Name, IReadOnlyList<(UnitKind Kind, int Squads)> Parts)
{
    public int Men => Parts.Sum(p => p.Squads * Rules.Of(p.Kind).Men);
    public string Describe() => string.Join(", ", Parts.Select(p => $"{p.Squads * Rules.Of(p.Kind).Men / (Rules.Of(p.Kind).Flies ? Rules.Of(p.Kind).Crew : 1)} {Rules.Of(p.Kind).Name.ToLowerInvariant()}"));
}

/// <summary>
/// Manpower, batches and battalions. A faction has a pool of people of fighting age who trust it; of those, so many are
/// ready to serve at any time, and that number refills a little every day. Every soldier raised, by order, by signing
/// up locals or to fill a battalion, comes out of it, and out of the counties they lived in.
/// </summary>
public sealed partial class Campaign
{
    /// <summary>Everyone of fighting age on a faction's land who trusts it enough to be asked.</summary>
    public float PoolOf(Faction f)
    {
        var pool = 0f;
        foreach (var c in _counties) if (c.Owner == f) pool += c.People * Rules.FightingAge * c.Influence[f.Index] / 100f;
        return pool * f.Doctrine.ManpowerShare;
    }

    /// <summary>Those ready to serve now: what recruiting can draw on.</summary>
    public float ManpowerOf(Faction f)
    {
        var t = StateOf(f);
        if (t.Manpower < 0) t.Manpower = PoolOf(f) * Rules.StartingManpower;
        return t.Manpower;
    }

    private void CountStores()
    {
        foreach (var f in Factions) StateOf(f).Stores = StoresOf(f);
    }

    /// <summary>Once a day the ready refill, a share of the pool at a time; losing land loses its people.</summary>
    private void RefillManpower()
    {
        foreach (var f in Factions)
        {
            if (StateOf(f).IsOut) continue;
            var pool = PoolOf(f);
            StateOf(f).Manpower = Math.Min(pool, ManpowerOf(f) + pool * Rules.ManpowerRefill * f.Doctrine.Volunteers);
        }
    }

    /// <summary>Soldiers come out of the ready, and out of the counties they lived in, most from the biggest.</summary>
    private void DrawMen(Faction f, float men)
    {
        StateOf(f).Manpower = Math.Max(0, ManpowerOf(f) - men);
        var mine = _counties.Where(c => c.Owner == f).ToArray();
        var weight = mine.Sum(c => c.People * c.Influence[f.Index]);
        if (weight <= 0) return;
        foreach (var c in mine)
        {
            var share = men * c.People * c.Influence[f.Index] / weight;
            if (share < 0.01f) continue;
            Draft(c, share);
            Leave(c, share);
        }
    }

    /// <summary>How many squads a recruit order trains at once.</summary>
    public int BatchOf(Faction f) => StateOf(f).Batch;

    /// <summary>One squad, two or four at a time: a bigger batch costs as much per squad and takes a little longer.</summary>
    public void SetBatch(Faction f, int squads) => StateOf(f).Batch = Rules.Batches.Contains(squads) ? squads : 1;

    public static float BatchDays(UnitKind kind, int squads, Doctrine? d = null) => Rules.Of(kind).Days * (d?.TrainingDays ?? 1) * (1 + Rules.BatchTime * (squads - 1));

    // ---- Battalions ----

    /// <summary>The battalions a faction can raise, from its own kinds of unit.</summary>
    public static IReadOnlyList<BattalionPlan> PlansFor(Doctrine d)
    {
        var line = d.Roster.FirstOrDefault(k => Rules.Of(k).Role == Role.Line);
        var rifles = d.Roster.Where(k => Rules.Of(k).Role == Role.Rifles).Cast<UnitKind?>().FirstOrDefault();
        var vehicles = d.Roster.Where(k => Rules.Of(k).Role == Role.Vehicles).OrderBy(k => Rules.Of(k).Power).ToArray();
        var plans = new List<BattalionPlan>
        {
            new("Rifle battalion", rifles is { } r ? [(line, 3), (r, 2)] : [(line, 5)]),
        };
        if (vehicles.Length > 0) plans.Add(new("Motor battalion", [(line, 3), (vehicles[0], 2)]));
        if (vehicles.Length > 1) plans.Add(new("Armored battalion", [(rifles ?? line, 2), (vehicles[0], 2), (vehicles[^1], 2)]));
        return plans;
    }

    /// <summary>Why this battalion cannot be raised here now, or null. It starts as one squad, paid for at once.</summary>
    public string? CannotForm(Faction f, Province p, BattalionPlan plan)
    {
        var c = CountyOf(p);
        if (c.Owner != f) return "Not your county";
        if (HeldShare(c) == 0) return "Enemies hold all of it";
        if (!c.Has(BuildingKind.Barracks)) return "Needs a barracks";
        if (IsBattlefield(c)) return "There is a battle here";
        if (plan.Parts.Count == 0 || plan.Parts.All(p => p.Squads <= 0)) return "Add some squads first";
        foreach (var (kind, _) in plan.Parts)
        {
            if (!f.Doctrine.CanRaise(kind)) return $"{Rules.Of(kind).Name} are not one of your units";
            if (!HasWorkshop(f, kind)) return $"{Rules.Of(kind).Name} need {Article(Rules.Of(Rules.Of(kind).Workshop).Name)} somewhere on your land";
        }
        var first = Rules.Of(plan.Parts[0].Kind);
        if (ManpowerOf(f) < first.Men * first.Operators) return "Not enough manpower";
        return StateOf(f).Stock.Covers(first.Cost) ? null : "Cannot afford it";
    }

    /// <summary>Whether the faction has, anywhere, the building that makes this kind: battalions fill from any of them.</summary>
    public bool HasWorkshop(Faction f, UnitKind kind) => _counties.Any(c => c.Owner == f && c.Has(Rules.Of(kind).Workshop));

    private static string Article(string name) => ("aeiou".Contains(char.ToLowerInvariant(name[0])) ? "an " : "a ") + name.ToLowerInvariant();

    public Army? Form(Faction f, Province p, BattalionPlan plan)
    {
        if (CannotForm(f, p, plan) is not null) return null;
        var (kind, rule) = (plan.Parts[0].Kind, Rules.Of(plan.Parts[0].Kind));
        if (!Pay(f, rule.Cost)) return null;
        DrawMen(f, rule.Men * rule.Operators);
        var count = _armies.Count(a => a.Faction == f && a.Plan is not null) + 1;
        while (_armies.Any(a => a.Faction == f && a.Name == $"{Ordinal(count)} {f.City} Battalion")) count++;
        var army = new Army(_nextArmy++, f, $"{Ordinal(count)} {f.City} Battalion", p) { Plan = plan, SignsUp = false }; // it fills itself to plan, not with whoever turns up
        army.Men[(int)kind] = rule.Men;
        army.Training = f.Doctrine.RecruitTraining;
        _armies.Add(army);
        if (f == Player) Say($"{army.Name} formed in {p.Name}: it fills itself up to {plan.Men} men", f);
        return army;
    }

    public void SetReinforce(Army army, bool on) => army.Reinforces = on;

    /// <summary>Why a battalion is not filling up now, or null if it is (or is full).</summary>
    public string? CannotReinforce(Army a)
    {
        if (a.Plan is null) return "Not a battalion";
        if (!a.Reinforces) return "Told not to";
        if (a.IsFighting) return "In battle";
        if (!a.IsPresent) return "On the march";
        if (OwnerOf(a.Province) != a.Faction) return "Only on your own land";
        if (a.IsCutOff || a.Supply < 50) return "Cut off from its supplies";
        if (ManpowerOf(a.Faction) < 1) return "No manpower left";
        return null;
    }

    /// <summary>
    /// Battalions fill themselves: on their own land, in supply and out of battle, each kind short of its squads gets
    /// men at the speed one squad trains, paid for as they come.
    /// </summary>
    private void Reinforce(float days)
    {
        foreach (var a in _armies)
        {
            if (CannotReinforce(a) is not null) continue;
            foreach (var (kind, squads) in a.Plan!.Parts)
            {
                var rule = Rules.Of(kind);
                var shortBy = squads * rule.Men - a.Men[(int)kind];
                if (shortBy < 0.01f || !HasWorkshop(a.Faction, kind)) continue;
                var men = Math.Min(Math.Min(shortBy, rule.Men / (rule.Days * a.Faction.Doctrine.TrainingDays) * days), ManpowerOf(a.Faction) / rule.Operators);
                if (men <= 0 || !Pay(a.Faction, rule.Cost * (men / rule.Men))) continue;
                DrawMen(a.Faction, men * rule.Operators);
                a.Add(kind, men, a.Faction.Doctrine.RecruitTraining);
            }
        }
    }

    // ---- Upkeep away from home ----

    /// <summary>
    /// What an army costs to keep, times its upkeep: one on its own land, more the further its supplies have to come
    /// through land that is not its own, and double once cut off and paying smugglers for everything.
    /// </summary>
    private static float UpkeepFactor(Army a, List<Province>? line, Func<Province, bool> ours) =>
        line is null ? Rules.CutOffUpkeep : 1 + Rules.AbroadUpkeep * line.Count(p => !ours(p));

    /// <summary>
    /// How well a faction's stores keep its armies in the field, 0.7 to 1: full with ten days of upkeep put by, less
    /// as they run down, whatever the supply line.
    /// </summary>
    public float StoresOf(Faction f)
    {
        var need = new Goods();
        foreach (var a in _armies) if (a.Faction == f && !a.IsWatch) need += UpkeepOf(a);
        var stock = StateOf(f).Stock;
        var days = Math.Min(need.Food > 0.01f ? stock.Food / need.Food : 99, need.Fuel > 0.01f ? stock.Fuel / need.Fuel : 99);
        return 0.7f + 0.3f * Math.Clamp(days / Rules.StoresDays, 0, 1);
    }

    /// <summary>How much of its strength an army can bring to bear, from its supply line, its side's stores, and hunger.</summary>
    public float EffectivenessOf(Army a) => (0.45f + 0.55f * a.Supply / 100f) * StateOf(a.Faction).Stores * (StateOf(a.Faction).Starving ? 0.8f : 1f);

    /// <summary>How much better trained soldiers fight: veterans by this share.</summary>
    public static float TrainingEdge(Army a) => 1 + Rules.VeteranEdge * a.Training;

    /// <summary>Morale in battle: whole, or broken while a truce the troops never wanted holds.</summary>
    public float SpiritOf(Faction f) => StateOf(f).ShakenUntil > Days ? Rules.TruceSpirit : 1f;
}
