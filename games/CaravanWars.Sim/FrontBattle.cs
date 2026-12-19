namespace CaravanWars.Sim;

public enum Tactic { Balanced, Assault, Hold }

/// <summary>A hundred or so soldiers in the line or behind it.</summary>
public sealed class Company(Army army, UnitKind kind, float men)
{
    public Army Army => army;
    public UnitKind Kind => kind;
    public float Men { get; internal set; } = men;
    public float StartMen { get; } = men;
    /// <summary>0 to 100: how much fight is left in them.</summary>
    public float Order { get; internal set; } = 100;
    public bool IsDone => Men < 5 || Order <= 5;
}

/// <summary>
/// A battle in numbers: both sides put companies into a front as wide as the land allows and keep the
/// rest in reserve. Twice a day the dice are rolled; the list of bonuses and the chosen tactic do the rest.
/// The dice come from the place and the date, so the same orders still give the same game.
/// </summary>
public sealed class FrontBattle
{
    public const float RoundDays = 0.5f;

    internal FrontBattle(int width, int seed) => (Width, _seed) = (width, seed);

    private readonly int _seed;
    private float _wait = RoundDays * 0.5f;

    /// <summary>Companies that fit in the line.</summary>
    public int Width { get; }
    public int Round { get; private set; }
    /// <summary>Shooting and assaults take turns. Rangers shoot best; trucks are best in an assault.</summary>
    public bool IsAssaultRound => Round % 4 >= 2;
    public List<Company>[] Front { get; } = [new(), new()];
    public List<Company>[] Reserve { get; } = [new(), new()];
    public List<Company>[] Spent { get; } = [new(), new()];
    public Tactic[] Tactics { get; } = new Tactic[2];
    /// <summary>1 to 6.</summary>
    public int[] Dice { get; } = new int[2];
    public List<(string Name, float Value)>[] Bonuses { get; } = [new(), new()];
    public float[] StartMen { get; } = new float[2];
    /// <summary>Men lost in the last round.</summary>
    public float[] LastLosses { get; } = new float[2];
    public int? Winner { get; private set; }

    public float MenOf(int side) => Front[side].Concat(Reserve[side]).Concat(Spent[side]).Sum(c => c.Men);
    public float OrderOf(int side)
    {
        var all = Front[side].Concat(Reserve[side]).Concat(Spent[side]).ToArray();
        var men = all.Sum(c => c.StartMen);
        return men < 1 ? 0 : all.Sum(c => c.Order * c.StartMen) / men;
    }
    public float BonusOf(int side) => 1f + Bonuses[side].Sum(b => b.Value);

    /// <summary>Who is likely to win, from 0 (the attacker) to 1 (the defender).</summary>
    public float Balance
    {
        get
        {
            float Worth(int side) => Front[side].Concat(Reserve[side]).Sum(c => c.Men * Rules.Of(c.Kind).Power * c.Order) * BonusOf(side);
            var (a, b) = (Worth(0), Worth(1));
            return a * a / Math.Max(1f, a * a + b * b);
        }
    }

    internal void Add(int side, Army army)
    {
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var men = army.Men[(int)kind];
            if (men < 1) continue;
            var count = Math.Max(1, (int)MathF.Round(men / Rules.Of(kind).Men));
            for (var i = 0; i < count; i++) Reserve[side].Add(new Company(army, kind, men / count));
        }
        StartMen[side] = MenOf(side);
        Fill(side);
    }

    internal void Match(int side, Army army, float[] known)
    {
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var change = army.Men[(int)kind] - known[(int)kind];
            if (MathF.Abs(change) < 0.01f) continue;
            if (change > 0) { Reserve[side].Add(new Company(army, kind, change)); StartMen[side] += change; }
            else foreach (var c in All(side).Where(c => c.Army == army && c.Kind == kind)) c.Men *= army.Men[(int)kind] / Math.Max(0.01f, known[(int)kind]);
        }
    }

    private IEnumerable<Company> All(int side) => Front[side].Concat(Reserve[side]).Concat(Spent[side]);
    internal float MenIn(Army army, UnitKind kind) => All(0).Concat(All(1)).Where(c => c.Army == army && c.Kind == kind).Sum(c => c.Men);
    internal void Remove(Army army)
    {
        for (var side = 0; side < 2; side++) foreach (var list in new[] { Front[side], Reserve[side], Spent[side] }) list.RemoveAll(c => c.Army == army);
    }

    /// <summary>Tired companies step back and fresh ones take their place, best first.</summary>
    private void Fill(int side)
    {
        foreach (var c in Front[side].Where(c => c.IsDone || (c.Order < 30 && Reserve[side].Any(r => r.Order > 60))).ToArray())
        {
            Front[side].Remove(c);
            (c.IsDone ? Spent[side] : Reserve[side]).Add(c);
        }
        while (Front[side].Count < Width && Reserve[side].Where(c => c.Order > 15).OrderByDescending(c => c.Order * Rules.Of(c.Kind).Power).FirstOrDefault() is { } next)
        {
            Reserve[side].Remove(next);
            Front[side].Add(next);
        }
    }

    internal void Step(float days)
    {
        if (Winner is not null || (_wait -= days) > 0) return;
        _wait += RoundDays;
        Round++;
        var damage = new float[2];
        for (var side = 0; side < 2; side++)
        {
            Fill(side);
            Dice[side] = 1 + (int)((uint)HashCode(_seed, Round, side) % 6);
        }
        for (var side = 0; side < 2; side++)
        {
            var power = Front[side].Sum(c => c.Men * Rules.Of(c.Kind).Power * (0.4f + 0.6f * c.Order / 100f)
                * (IsAssaultRound ? c.Kind == UnitKind.Trucks ? 1.5f : c.Kind == UnitKind.Rangers ? 0.8f : 1f : c.Kind == UnitKind.Rangers ? 1.3f : c.Kind == UnitKind.Trucks ? 0.8f : 1f));
            var press = (Tactics[side] switch { Tactic.Assault => 1.3f, Tactic.Hold => 0.75f, _ => 1f }) * (Tactics[1 - side] switch { Tactic.Assault => 1.25f, Tactic.Hold => 0.7f, _ => 1f });
            damage[1 - side] = power * 0.045f * (0.55f + Dice[side] * 0.13f) * BonusOf(side) * press;
        }
        for (var side = 0; side < 2; side++)
        {
            var all = Front[side].Sum(c => c.Men);
            var men = 0f;
            foreach (var c in Front[side])
            {
                var lost = Math.Min(c.Men, damage[side] * c.Men / Math.Max(1f, all) / Rules.Of(c.Kind).Power);
                c.Men -= lost;
                c.Order = Math.Max(0, c.Order - lost / c.StartMen * 240f);
                men += lost;
            }
            foreach (var c in Reserve[side]) c.Order = Math.Min(100, c.Order + 5);
            LastLosses[side] = men;
            Fill(side);
        }
        var (d, a) = (Front[0].Count > 0 && OrderOf(0) > 22, Front[1].Count > 0 && OrderOf(1) > 22);
        if (!d || !a) Winner = d ? 0 : a ? 1 : OrderOf(0) >= OrderOf(1) ? 0 : 1;
    }

    /// <summary>Our own mixing, because the runtime's hash codes change from run to run.</summary>
    private static int HashCode(int a, int b, int c)
    {
        unchecked
        {
            var h = (uint)a * 2654435761u ^ (uint)b * 2246822519u ^ (uint)c * 3266489917u;
            h = (h ^ h >> 15) * 2246822519u;
            h = (h ^ h >> 13) * 3266489917u;
            return (int)(h ^ h >> 16);
        }
    }
}
