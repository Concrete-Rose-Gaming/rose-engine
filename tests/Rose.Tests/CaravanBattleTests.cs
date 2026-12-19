using System.Numerics;
using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

public class CaravanBattleTests
{
    private static (Campaign Campaign, Faction Attacker, Faction Defender) Staged(BattleStyle style, bool player = true)
    {
        var c = Campaign.StartTennessee();
        c.Style = style;
        if (player) c.Player = c.Factions[1];
        c.StageBattle(c.Factions[1]);
        c.Advance(0.02);
        return (c, c.Factions[1], c.Factions[2]);
    }

    [Theory]
    [InlineData(BattleStyle.Quick)]
    [InlineData(BattleStyle.Map)]
    [InlineData(BattleStyle.Front)]
    public void EveryStyleEndsWithTheLoserGone(BattleStyle style)
    {
        var (c, a, d) = Staged(style);
        var place = c.Armies.First(x => x.Faction == a).Province;
        Assert.Contains(c.Armies, x => x.IsFighting);
        for (var i = 0; i < 200 && c.Armies.Any(x => x.IsFighting); i++) c.Advance(0.1);
        Assert.DoesNotContain(c.Armies, x => x.IsFighting);
        Assert.Empty(c.Battles);
        Assert.Single(c.Armies, x => x.Province == place && !x.IsRetreating && x.Progress == 0);
        Assert.True(c.TroopsOf(a) < 900 && c.TroopsOf(d) < 850, "both sides lose men");
    }

    [Theory]
    [InlineData(BattleStyle.Map)]
    [InlineData(BattleStyle.Field)]
    [InlineData(BattleStyle.Front)]
    public void TheSameOrdersGiveTheSameBattle(BattleStyle style)
    {
        string Play()
        {
            var c = Campaign.StartTennessee();
            c.Style = style;
            c.ComputerPlays = true;
            c.Advance(110);
            return string.Join("|", c.Armies.Select(a => $"{a.Name} {a.Troops} {a.Province.Name}")) + string.Join("|", c.Log.Select(m => m.Text));
        }
        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void TheMapWaitsForTheBattlefieldAndGetsTheResult()
    {
        var (c, a, d) = Staged(BattleStyle.Field);
        Assert.NotNull(c.Field);
        var day = c.Days;
        c.Advance(5);
        Assert.Equal(day, c.Days);
        c.SettleField();
        var b = c.Field!;
        Assert.NotNull(b.Winner);
        var left = b.Skirmish!.Squads.Where(s => s.Side == b.SideOf(a)).Sum(s => s.Men);
        c.EndField();
        Assert.Null(c.Field);
        Assert.Equal(left, c.TroopsOf(a), 1f);
        c.Advance(1);
        Assert.True(c.Days > day + 0.9);
        Assert.Null(c.Field); // the loser is leaving, so it does not start again
    }

    [Fact]
    public void OrdersTakeSquadsFromTheirOfficers()
    {
        var (c, a, _) = Staged(BattleStyle.Field);
        var fight = c.Field!.Skirmish!;
        var mine = fight.Squads.Where(s => s.Army.Faction == a).ToArray();
        Assert.All(mine, s => Assert.True(s.Auto));
        var one = mine[0];
        var to = new Vector2(-400, 300);
        fight.Order([one], to);
        for (var i = 0; i < 600; i++) c.StepField(0.1f);
        Assert.False(one.Auto);
        Assert.True(Vector2.Distance(one.Position, to) < 40, $"{one.Position}");
        Assert.True(mine[1].Auto);
        Assert.True(one.DugIn > 0.9f);
    }

    [Fact]
    public void FireFromBehindHurtsMore()
    {
        float Lost(bool behind)
        {
            var (c, a, _) = Staged(BattleStyle.Field);
            var fight = c.Field!.Skirmish!;
            fight.SetAuto(fight.Squads, false);
            var shooter = fight.Squads.First(s => s.Side == 1 && s.Kind == UnitKind.Militia);
            var target = fight.Squads.First(s => s.Side == 0 && s.Kind == UnitKind.Militia);
            foreach (var s in fight.Squads) (s.Position, s.Goal) = (new Vector2(550, s.Side == 0 ? -375 : 375), new Vector2(550, s.Side == 0 ? -375 : 375));
            (target.Position, target.Goal) = (new Vector2(-400, -300), new Vector2(-400, -300));
            shooter.Position = shooter.Goal = target.Position + new Vector2(0, 90);
            for (var i = 0; i < 40; i++)
            {
                target.Facing = behind ? MathF.PI : 0; // held there: left alone it would turn round
                fight.Step(0.1f);
            }
            return target.StartMen - target.Men;
        }
        Assert.True(Lost(true) > Lost(false) * 1.6f, $"{Lost(true)} from behind, {Lost(false)} from the front");
    }

    [Fact]
    public void AnArmyWithTheRoadCutRunsOutOfSupplies()
    {
        var c = Campaign.StartTennessee();
        c.Style = BattleStyle.Map;
        var f = c.Factions[0];
        var army = c.Armies.First(a => a.Faction == f);
        c.SetSignUp(army, false);
        Assert.NotNull(c.SupplyLine(army));
        var far = c.Map.Find("Henderson")!;
        Assert.True(c.March(army, far));
        while (army.IsMarching) c.Advance(0.1);
        c.Advance(3);
        // It took the county it stands in, but the land between is not theirs and the way is too long.
        Assert.Null(c.SupplyLine(army));
        Assert.True(army.IsCutOff && army.Supply < 100);
        foreach (var name in new[] { "Fayette", "Haywood", "Madison" }) c.SetOwner(c.Map.Find(name)!, f);
        c.Advance(8);
        Assert.NotNull(c.SupplyLine(army));
        Assert.Equal(100f, army.Supply);
    }

    [Fact]
    public void TacticsChangeTheNumbers()
    {
        (float Mine, float Theirs) Fight(Tactic tactic)
        {
            var (c, a, _) = Staged(BattleStyle.Front);
            var b = Assert.Single(c.Battles);
            var side = b.SideOf(a);
            b.Front!.Tactics[side] = tactic;
            c.Advance(1.5);
            return (b.StartMen[side] - b.MenOf(side), b.StartMen[1 - side] - b.MenOf(1 - side));
        }
        var (balanced, assault, hold) = (Fight(Tactic.Balanced), Fight(Tactic.Assault), Fight(Tactic.Hold));
        Assert.True(assault.Theirs > balanced.Theirs && assault.Mine > balanced.Mine);
        Assert.True(hold.Theirs < balanced.Theirs && hold.Mine < balanced.Mine);
    }

    [Fact]
    public void WithdrawingSavesTheArmy()
    {
        var (c, a, _) = Staged(BattleStyle.Map);
        c.Advance(0.6);
        var b = Assert.Single(c.Battles);
        var men = c.TroopsOf(a);
        c.Withdraw(b, b.SideOf(a));
        Assert.Empty(c.Battles);
        Assert.Equal(men, c.TroopsOf(a));
        Assert.True(c.Armies.First(x => x.Faction == a).IsRetreating);
    }
}
