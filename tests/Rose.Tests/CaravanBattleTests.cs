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
        var (c, a, _) = Staged(BattleStyle.Map);
        var fight = c.Battles[0].Skirmish!;
        var mine = fight.Squads.Where(s => s.Army.Faction == a).ToArray();
        Assert.All(mine, s => Assert.True(s.Auto));
        var one = mine[0];
        var to = new Vector2(-400, 300);
        fight.Order([one], to);
        for (var i = 0; i < 600; i++) fight.Step(0.1f);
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
            var (c, a, _) = Staged(BattleStyle.Map);
            var fight = c.Battles[0].Skirmish!;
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

    private static (Campaign Campaign, Skirmish Fight, int Me) Planning()
    {
        var (c, a, _) = Staged(BattleStyle.Field);
        return (c, c.Field!.Skirmish!, c.Field.SideOf(a));
    }

    [Fact]
    public void AFormationHasRoomForEightAndTheRestWait()
    {
        var (_, fight, me) = Planning();
        var mine = fight.Squads.Where(s => s.Side == me).ToArray();
        Assert.Equal(10, mine.Length);
        Assert.Equal(Skirmish.MostPlaced, fight.PlacedCount(me));
        Assert.Equal(2, fight.ReservesOf(me).Count());

        // Full: an empty place takes nobody, but a squad on the field can be swapped.
        var waiting = fight.ReservesOf(me).First();
        Assert.False(fight.Put(waiting, 4, 2));
        var front = fight.InSlot(me, 4, 0)!;
        Assert.True(fight.Put(waiting, 4, 0));
        Assert.True(front.IsReserve);
        Assert.Equal(waiting, fight.InSlot(me, 4, 0));
        Assert.Equal(Skirmish.MostPlaced, fight.PlacedCount(me));

        // Two squads on the field change places.
        var other = fight.InSlot(me, 3, 0)!;
        Assert.True(fight.Put(other, 4, 0));
        Assert.Equal((3, 0), waiting.Slot);

        fight.Begin();
        Assert.False(fight.Put(other, 0, 0));
        Assert.False(fight.ToReserve(other));
    }

    [Fact]
    public void NeighborsGiveEachOtherBonuses()
    {
        var (_, fight, me) = Planning();
        foreach (var s in fight.Squads.Where(s => s.Side == me && s.Slot is not null).Skip(1).ToArray()) fight.ToReserve(s);
        var keep = fight.Squads.Single(s => s.Side == me && s.Slot is not null);
        var militia = fight.Squads.Where(s => s.Side == me && s.Kind == UnitKind.Militia).ToArray();
        var ranger = fight.Squads.First(s => s.Side == me && s.Kind == UnitKind.Rangers);
        var truck = fight.Squads.First(s => s.Side == me && s.Kind == UnitKind.Trucks);
        Assert.True(fight.Put(militia[0], 3, 0) | fight.Put(militia[1], 4, 0));
        if (keep != militia[0] && keep != militia[1]) fight.ToReserve(keep);
        Assert.Equal(Bond.None, militia[0].Bonds);
        fight.Put(militia[2], 5, 0);
        Assert.All(militia.Take(3), m => Assert.Equal(Bond.Line, m.Bonds));
        fight.Put(ranger, 5, 1);
        Assert.Equal(Bond.Overwatch, ranger.Bonds);
        fight.Put(truck, 6, 1);
        Assert.Equal(Bond.Overwatch | Bond.Spotters, ranger.Bonds);
        Assert.Equal(Bond.None, truck.Bonds);
        fight.Put(truck, 6, 0);
        Assert.Equal(Bond.Escort, truck.Bonds);
        fight.Put(militia[1], 4, 2);
        Assert.All(militia.Take(3), m => Assert.Equal(Bond.None, m.Bonds));
    }

    [Fact]
    public void ReservesComeInOnlyWhenSent()
    {
        var (c, fight, me) = Planning();
        Assert.Equal("Not in battle", fight.CannotReinforce(me));
        fight.Plans![me] = BattlePlan.Advance;
        fight.Begin();
        for (var i = 0; i < 100; i++) c.StepField(0.1f);
        Assert.Equal(2, fight.ReservesOf(me).Count());
        Assert.True(fight.Reinforce(me, Lane.Left));
        var sent = fight.Squads.Single(s => s.Side == me && s.IsActive && s.Slot is null);
        // The player came from the top of the field, so their left is to the east.
        Assert.Equal(me == 1 ? 300 : -300, sent.Position.X, 1f);
        Assert.Equal("On their way", fight.CannotReinforce(me));
        for (var i = 0; i < 40; i++) c.StepField(0.1f);
        Assert.True(fight.Reinforce(me, Lane.Right));
        Assert.Equal("No reserves left", fight.CannotReinforce(me));
    }

    [Fact]
    public void RetreatingSavesMostOfTheArmyAndGivesUpTheGround()
    {
        var (c, fight, me) = Planning();
        fight.Begin();
        for (var i = 0; i < 600 && fight.Squads.All(s => s.SinceHit > 4 || s.Side != me); i++) c.StepField(0.1f);
        for (var i = 0; i < 100; i++) c.StepField(0.1f);
        var before = c.TroopsOf(c.Player!);
        c.RetreatFromField();
        Assert.Equal(me, fight.FellBack);
        Assert.InRange(c.TroopsOf(c.Player!), (int)(before * 0.9f), before - 1);
        c.EndField();
        Assert.True(c.Armies.First(a => a.Faction == c.Player).IsRetreating);
    }

    [Fact]
    public void ACarefulArmyFallsBackSooner()
    {
        float Left(Resolve resolve)
        {
            var (c, fight, me) = Planning();
            fight.Plans![me] = BattlePlan.Assault;
            fight.Plans[1 - me] = BattlePlan.Hold;
            fight.Arrange(me);
            fight.Resolves[me] = resolve;
            c.SettleField();
            return c.TroopsOf(c.Player!);
        }
        Assert.True(Left(Resolve.Careful) > Left(Resolve.Steady));
    }

    [Fact]
    public void FlankersGoRoundTheirOwnSide()
    {
        foreach (var plan in new[] { BattlePlan.FlankLeft, BattlePlan.FlankRight })
        {
            var (c, fight, me) = Planning();
            fight.Plans![me] = plan;
            fight.Arrange(me);
            fight.Begin();
            var trucks = fight.Squads.Where(s => s.Side == me && s.Kind == UnitKind.Trucks && s.Slot is not null).ToArray();
            for (var i = 0; i < 120; i++) c.StepField(0.1f);
            var west = (plan == BattlePlan.FlankLeft) == (me == 0);
            Assert.All(trucks, t => Assert.True(west ? t.Position.X < -150 : t.Position.X > 150, $"{plan}: {t.Position}"));
        }
    }

    [Fact]
    public void RangersScoutTheEnemyFormation()
    {
        var (c, fight, me) = Planning();
        Assert.True(fight.Scouted[me]);
        var blind = Campaign.StartTennessee();
        blind.Style = BattleStyle.Field;
        blind.Player = blind.Factions[1];
        blind.StageBattle(blind.Player);
        var army = blind.Armies.First(a => a.Faction == blind.Player);
        (army.Men[0], army.Men[1]) = (800, 0);
        blind.Advance(0.02);
        Assert.False(blind.Field!.Skirmish!.Scouted[blind.Field.SideOf(blind.Player)]);
    }

    [Fact]
    public void NoPlanAlwaysWins()
    {
        // The player attacks with each plan; whatever the enemy does, something beats it.
        bool Wins(BattlePlan mine, BattlePlan theirs)
        {
            var (c, fight, me) = Planning();
            (fight.Plans![me], fight.Plans[1 - me]) = (mine, theirs);
            fight.Arrange(0);
            fight.Arrange(1);
            c.SettleField();
            return fight.Winner == me;
        }
        var plans = Enum.GetValues<BattlePlan>();
        foreach (var mine in plans) Assert.Contains(plans, theirs => !Wins(mine, theirs));
        foreach (var theirs in plans) Assert.Contains(plans, mine => Wins(mine, theirs));
    }
}
