using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanManpowerTests
{
    // Everyone at peace, so nothing but the rules under test moves.
    private static (Campaign C, Faction F) New()
    {
        var c = Campaign.StartTennessee(classic: true);
        var f = c.Faction("nashville");
        foreach (var a in c.Armies) c.SetSignUp(a, false);
        c.Grant(f, new Goods(400, 200, 400));
        return (c, f);
    }

    [Fact]
    public void RecruitsComeOutOfManpowerWhichRefillsFromThePool()
    {
        var (c, f) = New();
        var (ready, pool) = (c.ManpowerOf(f), c.PoolOf(f));
        Assert.InRange(ready, pool * Rules.StartingManpower - 1, pool * Rules.StartingManpower + 1);
        Assert.True(c.Recruit(f, f.Capital, UnitKind.Regulars, 1));
        Assert.Equal(ready - Rules.Of(UnitKind.Regulars).Men, c.ManpowerOf(f), 1);
        c.Advance(1);
        Assert.True(c.ManpowerOf(f) > ready - Rules.Of(UnitKind.Regulars).Men, "it refills");
        Assert.True(c.ManpowerOf(f) <= c.PoolOf(f));
        // With nobody ready, nobody is recruited.
        c.Advance(6);
        c.StateOf(f).GetType().GetProperty("Manpower")!.SetValue(c.StateOf(f), 5f);
        Assert.Equal("Not enough manpower", c.CannotRecruit(f, f.Capital, UnitKind.Regulars, 1));
    }

    [Fact]
    public void ABatchTrainsSeveralSquadsAtOnceForTheSamePriceEach()
    {
        var (c, f) = New();
        var before = (c.StateOf(f).Stock, c.TroopsOf(f));
        Assert.True(c.Recruit(f, f.Capital, UnitKind.Regulars, 4));
        Assert.Equal(before.Stock - Rules.Of(UnitKind.Regulars).Cost * 4, c.StateOf(f).Stock);
        var days = Campaign.BatchDays(UnitKind.Regulars, 4);
        Assert.Equal(Rules.Of(UnitKind.Regulars).Days * (1 + 3 * Rules.BatchTime), days, 3);
        c.Advance(days - 0.5);
        Assert.Equal(before.Item2, c.TroopsOf(f));
        c.Advance(1);
        Assert.Equal(before.Item2 + 4 * Rules.Of(UnitKind.Regulars).Men, c.TroopsOf(f));
    }

    [Fact]
    public void ABattalionStartsAsOneSquadAndFillsItselfOnItsOwnLand()
    {
        var (c, f) = New();
        var plan = Campaign.PlansFor(f.Doctrine).First();
        var b = c.Form(f, f.Capital, plan)!;
        Assert.NotNull(b);
        Assert.Equal(Rules.Of(plan.Parts[0].Kind).Men, b.Troops);
        Assert.False(b.IsFull);
        for (var d = 0; d < 15; d++)
        {
            c.Grant(f, new Goods(60, 0, 20)); // a one-county faction cannot store enough for this
            c.Advance(1);
        }
        Assert.True(b.IsFull, $"{b.Troops} of {plan.Men}: {string.Join(", ", plan.Parts.Select(x => $"{x.Kind} {b.Men[(int)x.Kind]}"))} {c.CannotReinforce(b)}");
        Assert.Equal(plan.Men, b.Troops);

        // Told to stop, it stops.
        b.Men[(int)plan.Parts[0].Kind] -= 10;
        c.SetReinforce(b, false);
        c.Advance(5);
        Assert.False(b.IsFull);
        Assert.Equal("Told not to", c.CannotReinforce(b));
    }

    [Fact]
    public void ArmiesAbroadCostMoreToKeepAndDesertFirst()
    {
        var c = Campaign.StartTennessee();
        var f = c.Faction("nashville");
        c.Advance(1);
        var home = c.Armies.First(a => a.Faction == f && c.OwnerOf(a.Province) == f);
        Assert.Equal(1, home.Upkeep);
        // Put it in a neighbouring county that belongs to someone else.
        var abroad = home.Province.Neighbors.Select(n => c.Map.Provinces[n]).FirstOrDefault(p => c.OwnerOf(p) is { } o && o != f);
        if (abroad is null) return;
        home.Province = abroad;
        c.Advance(1);
        Assert.True(home.Upkeep > 1, $"upkeep {home.Upkeep}");
    }

    [Fact]
    public void ATruceWithRebelsBreaksTheBoardsMorale()
    {
        var c = Campaign.StartTennessee();
        c.Events = true;
        var board = c.Faction("nashville");
        c.Player = board;
        c.StateOf(board).NextEvent = 1000;
        c.Advance(3);
        var h = Assert.Single(c.Pending);
        Assert.Contains(h.Choices[0].Effects, e => e.Contains("morale"));
        c.Answer(h, 0);
        Assert.Equal(Rules.TruceSpirit, c.SpiritOf(board));
        Assert.Equal(1, c.SpiritOf(c.Faction("memphis")));
    }
}
