using System.Numerics;
using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

public class CaravanBattleTests
{
    private static (Campaign Campaign, Faction Attacker, Faction Defender) Staged(BattleStyle style, bool player = true, bool begin = true)
    {
        var c = Campaign.StartTennessee();
        c.Style = style;
        if (player) c.Player = c.Factions[1];
        c.StageBattle(c.Factions[1]);
        c.Advance(0.02);
        if (begin && c.Planning is { } b) c.Begin(b);
        return (c, c.Factions[1], c.Factions[2]);
    }

    private static (Campaign Campaign, Skirmish Fight, int Me) Planning()
    {
        var (c, a, _) = Staged(BattleStyle.Map, begin: false);
        return (c, c.Planning!.Skirmish, c.Planning.SideOf(a));
    }

    [Theory]
    [InlineData(BattleStyle.Quick)]
    [InlineData(BattleStyle.Map)]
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
        fight.Plans[me] = BattlePlan.Advance;
        fight.Begin();
        for (var i = 0; i < 100; i++) fight.Step(0.1f);
        Assert.Equal(2, fight.ReservesOf(me).Count());
        Assert.True(fight.Reinforce(me, Lane.Left));
        var sent = fight.Squads.Single(s => s.Side == me && s.IsActive && s.Slot is null);
        // The player came from the top of the field, so their left is to the east.
        Assert.Equal(me == 1 ? 300 : -300, sent.Position.X, 1f);
        Assert.Equal("On their way", fight.CannotReinforce(me));
        for (var i = 0; i < 40; i++) fight.Step(0.1f);
        Assert.True(fight.Reinforce(me, Lane.Right));
        Assert.Equal("No reserves left", fight.CannotReinforce(me));
    }

    [Fact]
    public void RetreatingSavesMostOfTheArmyAndGivesUpTheGround()
    {
        var (c, fight, me) = Planning();
        fight.Begin();
        for (var i = 0; i < 400 && fight.Squads.All(s => s.SinceHit > 4 || s.Side != me); i++) c.Advance(0.05);
        c.Advance(0.3);
        var before = c.TroopsOf(c.Player!);
        c.FallBack(c.Battles[0], me);
        Assert.Equal(me, fight.FellBack);
        Assert.InRange(c.TroopsOf(c.Player!), (int)(before * 0.9f), before - 1);
        Assert.Empty(c.Battles);
        Assert.True(c.Armies.First(a => a.Faction == c.Player).IsRetreating);
    }

    [Fact]
    public void LeavingBeforeTheFightCostsNobody()
    {
        var (c, _, me) = Planning();
        c.FallBack(c.Planning!, me);
        Assert.Null(c.Planning);
        Assert.Equal(900, c.TroopsOf(c.Player!));
    }

    [Fact]
    public void TheWorldWaitsWhileThePlayerSetsUpAndThenGoesOn()
    {
        var (c, fight, _) = Planning();
        var day = c.Days;
        c.Advance(5);
        Assert.Equal(day, c.Days);
        Assert.Equal(0f, fight.Time);
        c.Begin(c.Planning!);
        Assert.Null(c.Planning);
        c.Advance(1);
        Assert.True(c.Days > day + 0.9 && fight.Time > 20);
        c.Advance(15);
        Assert.Empty(c.Battles);
        Assert.Contains(c.Log, m => m.Text.Contains("Lost: "));
    }

    [Fact]
    public void BattlesBetweenComputersStartByThemselves()
    {
        var (c, _, _) = Staged(BattleStyle.Map, player: false);
        Assert.Null(c.Planning);
        Assert.True(Assert.Single(c.Battles).Skirmish.HasBegun);
    }

    [Fact]
    public void TheFieldIsTheMapItself()
    {
        var (c, fight, _) = Planning();
        var b = c.Planning!;
        // Every river and road of the field lies on one of the map's.
        Assert.NotEmpty(fight.Roads);
        foreach (var (lines, kind) in new[] { (fight.Roads, LineKind.Interstate), (fight.Rivers, LineKind.River) })
            foreach (var at in lines.SelectMany(l => l).Select(b.ToMap))
                Assert.Contains(c.Infrastructure.Lines.Where(l => l.Kind == kind), l => Infrastructure.Walk(l.Points, 2f).Any(q => Vector2.Distance(q, at) < 0.05f));
        var somewhere = new Vector2(120, -80);
        Assert.True(Vector2.Distance(somewhere, Battle.ToField(b.ToMap(somewhere), b.Province.Center, b.From)) < 0.1f);
        // The road carries troops over the water.
        foreach (var at in fight.Roads.SelectMany(r => r)) Assert.False(fight.InRiver(at));
    }

    [Fact]
    public void FireFromBehindHurtsMore()
    {
        float Lost(bool behind)
        {
            var (_, fight, _) = Planning();
            (fight.Plans[0], fight.Plans[1]) = (BattlePlan.Hold, BattlePlan.Hold);
            fight.Begin();
            var shooter = fight.Squads.First(s => s.Side == 1 && s.Kind == UnitKind.Militia && s.IsActive);
            var target = fight.Squads.First(s => s.Side == 0 && s.Kind == UnitKind.Militia && s.IsActive);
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
    public void ACarefulArmyFallsBackSooner()
    {
        float Left(Resolve resolve)
        {
            var (c, fight, me) = Planning();
            fight.Plans[me] = BattlePlan.Assault;
            fight.Plans[1 - me] = BattlePlan.Hold;
            fight.Arrange(me);
            fight.Resolves[me] = resolve;
            c.Settle(c.Battles[0]);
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
            fight.Plans[me] = plan;
            fight.Arrange(me);
            fight.Begin();
            var trucks = fight.Squads.Where(s => s.Side == me && s.Kind == UnitKind.Trucks && s.Slot is not null).ToArray();
            for (var i = 0; i < 120; i++) fight.Step(0.1f);
            var west = (plan == BattlePlan.FlankLeft) == (me == 0);
            Assert.All(trucks, t => Assert.True(west ? t.Position.X < -150 : t.Position.X > 150, $"{plan}: {t.Position}"));
        }
    }

    [Fact]
    public void NoPlanAlwaysWins()
    {
        // Equal armies, in the county each of the five would fight over first. The land decides which plan is
        // good there, but nothing is right everywhere, and every defence can be beaten somewhere.
        bool Wins(int faction, BattlePlan mine, BattlePlan theirs)
        {
            var c = Campaign.StartTennessee();
            c.Style = BattleStyle.Map;
            c.Player = c.Factions[faction];
            c.StageBattle(c.Player);
            foreach (var a in c.Armies.Where(a => a.Troops > 800)) new float[] { 600, 300, 100 }.CopyTo(a.Men, 0);
            c.Advance(0.02);
            var fight = c.Planning!.Skirmish;
            (fight.Plans[1], fight.Plans[0]) = (mine, theirs);
            fight.Arrange(0);
            fight.Arrange(1);
            c.Settle(c.Planning);
            return fight.Winner == 1;
        }
        var plans = Enum.GetValues<BattlePlan>();
        var all = (from f in Enumerable.Range(0, 5) from mine in plans from theirs in plans select (f, mine, theirs, Won: Wins(f, mine, theirs))).ToArray();
        foreach (var plan in plans)
        {
            Assert.Contains(all, x => x.mine == plan && !x.Won);
            Assert.Contains(all, x => x.theirs == plan && x.Won);
            if (plan != BattlePlan.Hold) Assert.Contains(all, x => x.mine == plan && x.Won); // nobody takes ground by holding still
        }
    }

    [Fact]
    public void NobodyBuildsOnABattlefield()
    {
        var (c, _, d) = Staged(BattleStyle.Map);
        var place = c.Battles[0].Province;
        c.Grant(d, new Goods(200, 200, 200));
        Assert.Equal("There is a battle here", c.CannotBuild(d, place, BuildingKind.Farm));
        c.FallBack(c.Battles[0], 1);
        Assert.Null(c.CannotBuild(d, place, BuildingKind.Farm));
    }

    [Fact]
    public void InACitySquadsKeepToTheStreetsAndDoNotShootThroughHouses()
    {
        for (var f = 0; f < 5; f++)
            foreach (var plan in Enum.GetValues<BattlePlan>())
            {
                var c = Campaign.StartTennessee();
                c.Style = BattleStyle.Map;
                c.Player = c.Factions[f];
                c.StageBattle(c.Player, inCity: true);
                c.Advance(0.02);
                var fight = c.Planning!.Skirmish;
                Assert.True(fight.IsCity && fight.Buildings.Count > 10);
                fight.Plans[1] = plan;
                fight.Arrange(1);
                fight.AutoReserves[0] = fight.AutoReserves[1] = true;
                fight.Begin();
                var met = false;
                while (fight.Winner is null)
                {
                    fight.Step(0.24f);
                    foreach (var s in fight.Squads.Where(s => s.IsActive))
                    {
                        Assert.DoesNotContain(fight.Buildings, b => s.Position.X > b.Min.X && s.Position.X < b.Max.X && s.Position.Y > b.Min.Y && s.Position.Y < b.Max.Y);
                        // Both sides have moved a little since the shot was aimed.
                        if (s.Target is { } t) Assert.DoesNotContain(fight.Buildings, b => new Building(b.Min + new Vector2(12), b.Max - new Vector2(12)) is var core && core.Blocks(s.Position, t.Position));
                        met |= s.Target is not null;
                    }
                }
                if (plan != BattlePlan.Hold) Assert.True(met, $"{c.Player.Name} with {plan} never found the enemy");
            }
    }

    [Fact]
    public void BuildingsStopTheLineOfSight()
    {
        var b = new Building(new(-10, -10), new(10, 10));
        Assert.True(b.Blocks(new(-50, 0), new(50, 0)));
        Assert.True(b.Blocks(new(-20, -15), new(20, 15)));
        Assert.False(b.Blocks(new(-50, 20), new(50, 20)));
        Assert.False(b.Blocks(new(-50, 0), new(-20, 0)));
        Assert.False(b.Blocks(new(15, -50), new(15, 50)));
    }
}
