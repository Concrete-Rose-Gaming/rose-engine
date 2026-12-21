using System.Numerics;
using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

public class CaravanBattleTests
{
    private static (Campaign Campaign, Faction Attacker, Faction Defender) Staged(bool player = true, bool begin = true, bool city = false)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        if (player) c.Player = c.Factions[1];
        c.StageBattle(c.Factions[1], city);
        c.Advance(0.02);
        if (begin && c.Planning is { } b) c.Begin(b);
        return (c, c.Factions[1], c.Factions[2]);
    }

    private static void Run(Skirmish fight, float seconds)
    {
        for (var until = fight.Time + seconds; fight.Time < until && fight.Winner is null;) fight.Step(Campaign.FightStep);
    }

    private static (Campaign Campaign, Skirmish Fight, int Me) Planning()
    {
        var (c, a, _) = Staged(begin: false);
        return (c, c.Planning!.Skirmish, c.Planning.SideOf(a));
    }

    [Fact]
    public void ABattleEndsWithTheLoserGone()
    {
        var (c, a, d) = Staged();
        var place = c.Armies.First(x => x.Faction == a).Province;
        Assert.Contains(c.Armies, x => x.IsFighting);
        for (var i = 0; i < 200 && c.Armies.Any(x => x.IsFighting); i++) c.Advance(0.1);
        Assert.DoesNotContain(c.Armies, x => x.IsFighting);
        Assert.Empty(c.Battles);
        // Only one is left, unless the loser still has another part of the county to fall back to.
        var left = c.Armies.Where(x => x.Province == place && !x.IsRetreating && x.Progress == 0).ToArray();
        if (left.Length > 1) Assert.All(left, x => Assert.Contains(c.CountyOf(place).Zones, z => z.Owner == x.Faction));
        else Assert.Single(left);
        Assert.True(c.TroopsOf(a) < 184 && c.TroopsOf(d) < 172, "both sides lose men");
    }

    [Fact]
    public void TheSameOrdersGiveTheSameBattle()
    {
        string[] Play()
        {
            var c = Campaign.StartTennessee(plain: true, classic: true);
            c.ComputerPlays = true;
            c.Advance(110);
            return c.Digest();
        }
        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void AnArmyWithTheRoadCutRunsOutOfSupplies()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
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
        Assert.Equal(fight.MostPlaced, fight.PlacedCount(me));
        Assert.Equal(2, fight.ReservesOf(me).Count());

        // Full: an empty place takes nobody, but a squad on the field can be swapped.
        var waiting = fight.ReservesOf(me).First();
        Assert.False(fight.Put(waiting, 4, 2));
        var front = fight.InSlot(me, 4, 0)!;
        Assert.True(fight.Put(waiting, 4, 0));
        Assert.True(front.IsReserve);
        Assert.Equal(waiting, fight.InSlot(me, 4, 0));
        Assert.Equal(fight.MostPlaced, fight.PlacedCount(me));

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
        Run(fight, 10f);
        Assert.Equal(2, fight.ReservesOf(me).Count());
        Assert.True(fight.Reinforce(me, Lane.Left));
        var sent = fight.Squads.Single(s => s.Side == me && s.IsActive && s.Slot is null);
        // The player came from the top of the field, so their left is to the east.
        Assert.Equal(me == 1 ? 300 : -300, sent.Position.X, 1f);
        Assert.Equal("On their way", fight.CannotReinforce(me));
        Run(fight, 4f);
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
        Assert.Equal(184, c.TroopsOf(c.Player!));
    }

    [Fact]
    public void TheWorldWaitsWhileThePlayerSetsUpAndThenGoesOn()
    {
        var (c, fight, _) = Planning();
        var day = c.Days;
        c.Advance(5);
        Assert.Equal(day, c.Days);
        Assert.Equal(0f, fight.Time);
        var b = c.Planning!;
        c.Begin(b);
        Assert.Null(c.Planning);
        c.Advance(1);
        Assert.True(c.Days > day + 0.9 && fight.Time > 20);
        for (var i = 0; i < 200 && c.Battles.Contains(b); i++) c.Advance(0.1);
        Assert.DoesNotContain(b, c.Battles);
        Assert.Contains(c.Log, m => m.Text.Contains("Lost: "));
    }

    [Fact]
    public void BattlesBetweenComputersStartByThemselves()
    {
        var (c, _, _) = Staged(player: false);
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
            foreach (var at in lines.SelectMany(l => l).Where(p => !fight.InCity(p)).Select(b.ToMap))
                Assert.Contains(c.Infrastructure.Lines.Where(l => l.Kind == kind), l => Infrastructure.Walk(l.Points, 2f).Any(q => Vector2.Distance(q, at) < 1.1f));
        var somewhere = new Vector2(120, -80);
        Assert.True(Vector2.Distance(somewhere, b.ToField(b.ToMap(somewhere))) < 0.1f);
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
            foreach (var s in fight.Squads) (s.Block, s.Position, s.Goal) = (-1, new Vector2(550, s.Side == 0 ? -375 : 375), new Vector2(550, s.Side == 0 ? -375 : 375));
            (target.Position, target.Goal) = (new Vector2(-400, -300), new Vector2(-400, -300));
            shooter.Position = shooter.Goal = target.Position + new Vector2(0, 90);
            foreach (var s in fight.Squads) fight.FormUp(s);
            for (var i = 0; i < 17; i++)
            {
                target.Facing = behind ? MathF.PI : 0; // held there: left alone it would turn round
                fight.Step(Campaign.FightStep);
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
        var (careful, steady) = (Left(Resolve.Careful), Left(Resolve.Steady));
        Assert.True(careful > steady, $"careful {careful}, steady {steady}");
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
            Run(fight, 12f);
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
            var c = Campaign.StartTennessee(plain: true, classic: true);
            c.Player = c.Factions[faction];
            c.StageBattle(c.Player);
            foreach (var a in c.Armies.Where(a => a.Troops > 160)) new float[] { 120, 60, 24 }.CopyTo(a.Men, 0);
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
    public void AutoResolveGivesTheBattleYouWouldHaveWatched()
    {
        (int?, string?) Play(int faction, bool city, BattlePlan plan, bool watch)
        {
            var c = Campaign.StartTennessee(plain: true, classic: true);
            c.Player = c.Factions[faction];
            c.StageBattle(c.Player, city);
            c.Advance(0.02);
            var b = c.Planning!;
            b.Skirmish.Plans[1] = plan;
            b.Skirmish.Arrange(1);
            b.Skirmish.AutoReserves[1] = true;
            if (watch) c.Begin(b);
            else c.Settle(b);
            while (c.Battles.Contains(b))
            {
                // Days go by for those who watch: keep everyone fed, or some of them desert.
                foreach (var f in c.Factions) c.Grant(f, new Goods(100, 100, 0));
                foreach (var a in c.Armies) a.Supply = 100;
                c.Advance(0.01);
            }
            return (b.Winner, b.Outcome);
        }
        for (var f = 0; f < 5; f++)
            foreach (var city in new[] { false, true })
                foreach (var plan in new[] { BattlePlan.Advance, BattlePlan.Assault, BattlePlan.FlankLeft })
                    Assert.Equal(Play(f, city, plan, watch: true), Play(f, city, plan, watch: false));
    }

    [Fact]
    public void NobodyBuildsOnABattlefield()
    {
        var (c, _, d) = Staged();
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
                var c = Campaign.StartTennessee(plain: true, classic: true);
                c.Player = c.Factions[f];
                c.StageBattle(c.Player, inCity: true);
                c.Advance(0.02);
                var fight = c.Planning!.Skirmish;
                Assert.True(fight.IsCity && fight.Blocks.Count > 10);
                fight.Plans[1] = plan;
                fight.Arrange(1);
                fight.AutoReserves[0] = fight.AutoReserves[1] = true;
                fight.Begin();
                var met = false;
                while (fight.Winner is null)
                {
                    fight.Step(Campaign.FightStep);
                    foreach (var s in fight.Squads.Where(s => s.IsActive))
                    {
                        Assert.DoesNotContain(fight.Blocks.Where((_, n) => n != s.Block), b => b.Contains(s.Position));
                        // Both sides have moved a little since the shot was aimed.
                        if (s.Target is { } t) Assert.DoesNotContain(fight.Blocks.Where((_, n) => n != s.Block && n != t.Block), b => b.Blocks(s.Position, t.Position) && b.Contains((s.Position + t.Position) / 2));
                        met |= s.Target is not null;
                    }
                }
                if (plan != BattlePlan.Hold) Assert.True(met, $"{c.Player.Name} with {plan} never found the enemy");
            }
    }

    [Fact]
    public void BuildingsStopTheLineOfSight()
    {
        var b = new Block([new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)]);
        Assert.True(b.Blocks(new(-50, 0), new(50, 0)));
        Assert.True(b.Blocks(new(-20, -15), new(20, 15)));
        Assert.False(b.Blocks(new(-50, 20), new(50, 20)));
        Assert.False(b.Blocks(new(-50, 0), new(-20, 0)));
        Assert.False(b.Blocks(new(15, -50), new(15, 50)));
    }

    // --- How battles begin and end in the campaign.

    private static void Relate(Campaign c, Faction a, Faction b, Stance stance)
    {
        var r = c.Between(a, b);
        (r.Stance, r.Since, r.TruceUntil) = (stance, (float)c.Days, 0);
    }

    /// <summary>Put this faction's first army somewhere, with so many militia.</summary>
    private static Army Post(Campaign c, Faction f, string county, float men, string? from = null)
    {
        var army = c.Armies.First(a => a.Faction == f);
        (army.Province, army.CameFrom, army.SignsUp) = (c.Map.Find(county)!, from is null ? null : c.Map.Find(from), false);
        new[] { men, 0, 0 }.CopyTo(army.Men, 0);
        return army;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PeaceEndsTheBattleAndNobodyTakesAnything(bool begun)
    {
        var (c, a, d) = Staged(begin: begun);
        if (begun) c.Advance(0.3);
        var b = c.Battles.Single();
        var men = (c.TroopsOf(a), c.TroopsOf(d));
        c.Between(a, d).Since = -100; // they are tired of it
        Assert.True(c.Propose(a, d, OfferKind.Peace));
        Assert.Empty(c.Battles);
        Assert.Null(c.Planning);
        Assert.Contains("called off", b.Outcome!);
        Assert.Null(b.Victor);
        Assert.DoesNotContain(c.Armies, x => x.IsFighting);
        c.Settle(b); // too late
        c.Advance(3);
        Assert.Equal(men, (c.TroopsOf(a), c.TroopsOf(d)));
        Assert.All(c.CountyOf(b.Province).Zones, z => Assert.Equal(d, z.Owner));
    }

    [Fact]
    public void APlayerWhoFallsWhilePlanningDoesNotStopTheWorld()
    {
        var (c, a, d) = Staged(begin: false);
        c.Player = d;
        var b = c.Planning!;
        foreach (var p in c.Map.Provinces.Where(p => c.OwnerOf(p) == d)) c.SetOwner(p, a);
        Assert.True(c.StateOf(d).IsOut);
        Assert.Null(c.Planning);
        c.Settle(b);
        Assert.Equal(0, c.CountProvinces(d));
        var day = c.Days;
        c.Advance(1);
        Assert.True(c.Days > day + 0.9);
    }

    [Fact]
    public void NobodyMarchesOutOfABattle()
    {
        var (c, a, d) = Staged();
        var army = c.Armies.First(x => x.Faction == a);
        Assert.Contains("in battle", c.CannotMarch(army, a.Capital)!);
        Assert.False(c.March(army, d.Capital));
        c.FallBack(c.Battles[0], 1);
        Assert.True(army.IsRetreating);
    }

    [Fact]
    public void AnArmyStopsWhereATownDefendsItself()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        Relate(c, a, d, Stance.War);
        foreach (var name in new[] { "Wilson", "Smith" }) c.SetOwner(c.Map.Find(name)!, d);
        var wilson = c.CountyOf(c.Map.Find("Wilson")!);
        foreach (var z in wilson.Zones) z.Watch = 12;
        var army = Post(c, a, "Davidson", 100);
        Assert.True(c.March(army, wilson.Province));
        army.Path.Add(c.Map.Find("Smith")!);
        while (army.Province != wilson.Province) c.Advance(0.01);
        c.Advance(0.5);
        Assert.False(army.IsMarching);
        Assert.True(Assert.Single(c.Battles).MenOf(0) > 0);
    }

    [Fact]
    public void ASecondAttackIsStillAnAttack()
    {
        var (c, a, d) = Staged(begin: false);
        var b = c.Planning!;
        c.FallBack(b, 1);
        var army = c.Armies.First(x => x.Faction == a);
        while (army.IsRetreating) c.Advance(0.05);
        Assert.True(c.March(army, b.Province));
        for (var i = 0; i < 400 && c.Planning is null; i++) c.Advance(0.05);
        Assert.Equal((d, a), (c.Planning!.Sides[0], c.Planning.Sides[1]));
        Assert.Equal(b.Zone, c.Planning.Zone); // the edge first, not the middle
    }

    [Fact]
    public void ATownDoesNotAttackWithItsWatchAlone()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        Relate(c, a, d, Stance.War);
        var rutherford = c.CountyOf(d.Capital);
        foreach (var z in rutherford.Zones) (z.Owner, z.Watch) = (z.Index == 1 ? a : d, z.Index == 1 ? 0 : 20);
        rutherford.Pressing = d;
        c.Armies.First(x => x.Faction == d).Province = c.Map.Find("Shelby")!;
        Post(c, a, "Rutherford", 24, "Davidson");
        c.Advance(0.02);
        var b = Assert.Single(c.Battles);
        Assert.Equal(a, b.Sides[1]);
        Assert.True(b.MenOf(0) > 0 && b.MenOf(1) > 0);
    }

    [Fact]
    public void ARestingArmyDefendsItself()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (o, a, d) = (c.Factions[0], c.Factions[1], c.Factions[2]);
        Relate(c, o, a, Stance.War);
        Relate(c, o, d, Stance.War);
        Relate(c, a, d, Stance.Alliance);
        c.SetOwner(c.Map.Find("Crockett")!, o);
        var big = Post(c, o, "Crockett", 600);
        big.RestUntil = 200;
        Post(c, a, "Crockett", 20, "Madison");
        Post(c, d, "Crockett", 20, "Madison");
        c.Advance(0.05);
        Assert.Contains(big, c.Battles.Single().Armies(0));
        while (c.Battles.Count > 0) c.Advance(0.1);
        Assert.Equal(o, c.OwnerOf(big.Province));
    }

    [Fact]
    public void NobodyFightsBesideAnEnemy()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (o, a, d) = (c.Factions[0], c.Factions[1], c.Factions[2]);
        foreach (var (x, y) in new[] { (o, a), (o, d), (a, d) }) Relate(c, x, y, Stance.War);
        var madison = c.CountyOf(c.Map.Find("Madison")!);
        c.SetOwner(madison.Province, o);
        foreach (var z in madison.Zones) z.Watch = 12;
        Post(c, a, "Madison", 80, "Henderson");
        Post(c, d, "Madison", 80, "Crockett");
        Post(c, o, "Shelby", 100);
        c.Advance(0.02);
        for (var i = 0; i < 400; i++)
        {
            foreach (var b in c.Battles)
                for (var side = 0; side < 2; side++)
                    Assert.DoesNotContain(b.Armies(side), x => b.Armies(side).Any(y => c.AtWar(x.Faction, y.Faction)));
            c.Advance(0.1);
        }
    }

    [Fact]
    public void GuestsWhoFightOnAnAllysLandDoNotTakeIt()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (o, a, d) = (c.Factions[0], c.Factions[1], c.Factions[2]);
        Relate(c, a, d, Stance.War);
        Relate(c, o, a, Stance.Alliance);
        Relate(c, o, d, Stance.Alliance);
        var fayette = c.Map.Find("Fayette")!;
        c.SetOwner(fayette, o);
        Post(c, a, "Fayette", 60, "Shelby");
        Post(c, d, "Fayette", 180, "Shelby").ArrivedAt = 1;
        c.Advance(0.05);
        Assert.Single(c.Battles);
        while (c.Battles.Count > 0) c.Advance(0.1);
        c.Advance(5);
        Assert.Equal(o, c.OwnerOf(fayette));
        Assert.All(c.CountyOf(fayette).Zones, z => Assert.Equal(o, z.Owner));
    }

    [Fact]
    public void PeaceGivesBackEveryZoneEvenUnderAnArmy()
    {
        var (c, a, d) = Staged(city: true, begin: false);
        var county = c.CountyOf(d.Capital);
        Assert.Contains(county.Zones, z => z.Owner == a);
        c.Between(a, d).Since = -100;
        Assert.True(c.Propose(a, d, OfferKind.Peace));
        c.Advance(1.1);
        Assert.Contains(c.Armies, x => x.Faction == a && x.Province == d.Capital);
        Assert.All(county.Zones, z => Assert.Equal(d, z.Owner));
    }

    [Theory]
    [InlineData(Stance.Peace)]
    [InlineData(Stance.War)]
    public void ACountyTwoInvadersShareGoesToWhoHoldsTheMiddle(Stance between)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (o, a, d) = (c.Factions[0], c.Factions[1], c.Factions[2]);
        Relate(c, o, a, Stance.War);
        Relate(c, o, d, Stance.War);
        Relate(c, a, d, between);
        var shelby = c.CountyOf(o.Capital);
        foreach (var z in shelby.Zones) (z.Owner, z.Watch) = (z.Index is 1 or 2 ? d : z.Index == 0 ? o : a, 0);
        Post(c, o, "Fayette", 20);
        Post(c, d, "Madison", 20);
        Post(c, a, "Shelby", 80, "Fayette"); // only the middle is left to take
        for (var i = 0; i < 600 && shelby.Owner == o; i++) c.Advance(0.02);
        Assert.Equal(a, shelby.Owner);
        // At peace they leave each other's part alone until it is over, and the rest is given up the next day.
        // At war they take it from each other like anyone's.
        if (between == Stance.Peace) Assert.Equal(d, shelby.Zones[1].Owner);
        c.Advance(1.1);
        Assert.All(shelby.Zones, z => Assert.Equal(a, z.Owner));
    }

    [Fact]
    public void ReinforcementsAreCountedAndComeInAsSquads()
    {
        var (c, a, _) = Staged();
        var b = c.Battles[0];
        c.Advance(0.2);
        var more = new Army(99, a, "Relief", a.Capital) { SignsUp = false };
        more.Men[0] = 140;
        ((List<Army>)c.Armies).Add(more);
        Assert.True(c.March(more, b.Province));
        for (var i = 0; i < 400 && c.Armies.Contains(more); i++) c.Advance(0.01);
        c.Advance(0.02);
        Assert.Contains(b, c.Battles);
        Assert.Equal(324, b.StartMen[1], 1f);
        Assert.All(b.Skirmish.Squads, s => Assert.True(s.Men < 27));
        c.Settle(b);
        Assert.Contains($"Board of Security {324 - b.MenOf(1)}", b.Outcome!);
    }

    private static double Everyone(Campaign c) => c.Map.Provinces.Select(c.CountyOf).Sum(p => (double)p.People + p.Zones.Sum(z => z.Watch) + (p.Recruiting is { } k ? Rules.Of(k).Men : 0)) + c.Migrants.Sum(m => m.Count) + c.Armies.Sum(a => a.Men.Sum());

    [Fact]
    public void RecruitsWhoArriveAsTheArmyLeavesAreNotLost()
    {
        var (c, _, d) = Staged();
        var b = c.Battles[0];
        c.Advance(0.1);
        var army = c.Armies.First(x => x.Faction == d);
        army.Men[0] += 20; // trained since the last step
        var men = army.Troops;
        c.FallBack(b, 0);
        Assert.InRange(army.Troops, men * 0.9f, men);
        Assert.True(army.Troops > 170);
    }

    [Fact]
    public void NobodyVanishesWhenACountyChangesHands()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var f = c.Factions[0];
        foreach (var z in c.CountyOf(f.Capital).Zones) z.Watch = 20;
        Assert.True(c.Recruit(f, f.Capital, UnitKind.Militia));
        c.SetOwner(c.Map.Find("Pickett")!, f); // so the faction lives on
        var before = Everyone(c);
        c.SetOwner(f.Capital, c.Factions[1]);
        Assert.Equal(before, Everyone(c), 1.0);
        c.SetOwner(c.Map.Find("Pickett")!, null); // and now it falls, and its soldiers go home
        Assert.True(c.StateOf(f).IsOut);
        Assert.Equal(before, Everyone(c), 1.0);
    }

    [Fact]
    public void AnOwnerWhoHoldsNoPartOfACountyOrdersNothingThere()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (o, a) = (c.Factions[0], c.Factions[1]);
        Assert.Null(c.CannotRecruit(o, o.Capital, UnitKind.Militia));
        foreach (var z in c.CountyOf(o.Capital).Zones) z.Owner = a;
        Assert.Equal("Enemies hold all of it", c.CannotRecruit(o, o.Capital, UnitKind.Militia));
        Assert.Equal("Enemies hold all of it", c.CannotBuild(o, o.Capital, BuildingKind.Farm));
        c.CountyOf(o.Capital).Zones[0].Owner = o; // some of it is enough
        Assert.Null(c.CannotRecruit(o, o.Capital, UnitKind.Militia));
    }

    [Fact]
    public void AnAttackNobodyMakesIsSoonOver()
    {
        var (c, fight, me) = Planning();
        var b = c.Planning!;
        (fight.Plans[0], fight.Plans[1]) = (BattlePlan.Hold, BattlePlan.Hold);
        c.Begin(b);
        while (c.Battles.Contains(b)) c.Advance(0.01);
        Assert.Equal(1, me);
        Assert.Equal(0, b.Winner);
        Assert.InRange(c.Days - b.StartDay, b.Skirmish.MostQuiet / Campaign.FightSeconds - 1e-4, 4);
        Assert.Contains("calls off", b.Outcome!);
        Assert.Equal(b.Sides[0], b.Victor);
    }

    [Fact]
    public void GivingUpAnAttackMeansLeavingTheCounty()
    {
        foreach (var begun in new[] { false, true })
        {
            var (c, a, d) = Staged(city: true, begin: begun);
            var b = c.Battles[0];
            if (begun) c.Advance(0.3);
            Assert.Contains(c.CountyOf(b.Province).Zones, z => z.Owner == a); // it could have stayed there
            var (mine, theirs) = (c.Armies.First(x => x.Faction == a), c.Armies.First(x => x.Faction == d));
            c.FallBack(b, 1);
            Assert.True(mine.IsRetreating);
            Assert.Equal(begun, c.RegroupLeft(theirs) > 0); // who did not fight need not rest
        }
    }

    /// <summary>Nashville, played by the computer or not, with this many militia in a zone of Rutherford, and as many as it likes against it.</summary>
    private static (Campaign Campaign, Army Attacker) InRutherford(float attackers, float defenders, bool computer)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        c.ComputerPlays = true;
        if (!computer) c.Player = a;
        Relate(c, a, d, Stance.War);
        var county = c.CountyOf(d.Capital);
        foreach (var z in county.Zones) (z.Owner, z.Watch) = (z.Index == 1 ? a : d, 0);
        county.Pressing = a; // it won the last fight
        Post(c, d, "Rutherford", defenders);
        return (c, Post(c, a, "Rutherford", attackers, "Davidson"));
    }

    [Fact]
    public void TheComputerGoesHomeWhenAnAttackIsHopeless()
    {
        var (c, army) = InRutherford(60, 120, computer: true);
        c.Advance(0.02);
        Assert.Empty(c.Battles);
        Assert.True(army.IsRetreating);
        Assert.Equal(60, army.Troops);

        (c, army) = InRutherford(140, 120, computer: true); // it might work
        c.Advance(0.02);
        Assert.Equal(army.Faction, Assert.Single(c.Battles).Sides[1]);

        (c, army) = InRutherford(60, 120, computer: false); // the player may try anything
        c.Advance(0.02);
        Assert.NotNull(c.Planning);
        Assert.False(army.IsRetreating);
    }

    [Fact]
    public void AComputerThatCannotWinItsLandBackWaits()
    {
        var (c, army) = InRutherford(120, 60, computer: false);
        c.CountyOf(army.Province).Pressing = c.Factions[2];
        c.Advance(0.02);
        Assert.Equal(army.Faction, c.Planning!.Sides[1]);
    }

    [Theory]
    [InlineData("Cannon", 1.5f, true)]
    [InlineData("Rutherford", 1.5f, false)]
    [InlineData("Rutherford", 2.5f, true)]
    public void TheComputerBringsMoreToACity(string county, float odds, bool goes)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        c.ComputerPlays = true;
        foreach (var x in c.Factions)
            foreach (var y in c.Factions)
                if (x.Index < y.Index) Relate(c, x, y, Stance.Peace);
        Relate(c, a, d, Stance.War);
        foreach (var p in new[] { "Cannon", "Wilson" }) c.SetOwner(c.Map.Find(p)!, p == county ? d : a);
        if (county == "Cannon") c.SetOwner(d.Capital, null);
        c.SetOwner(c.Map.Find("Shelby")!, d); // somewhere to live in either case
        Post(c, d, county, 120);
        foreach (var z in c.CountyOf(c.Map.Find(county)!).Zones) z.Watch = Zone.WatchWanted(z.Size) * 0.5f; // a watch half there, as after a long war
        var army = Post(c, a, "Wilson", 120 * odds);
        c.Grant(a, new Goods(200, 0, 0));
        c.Advance(1);
        Assert.Equal(goes, army.Destination?.Name == county);
    }

    // --- Zones of control, and using the ground.

    [Fact]
    public void NashvilleStartsSplitAndStaysSoUntilStormed()
    {
        var c = Campaign.StartTennessee();
        c.Events = false;
        var (board, reds) = (c.Factions.First(f => f.Id == "nashville"), c.Factions.First(f => f.Id == "murfreesboro"));
        var davidson = c.CountyOf(c.Map.Find("Davidson")!);
        Assert.Equal(board, davidson.Owner);
        Assert.Equal(board, davidson.Zones[0].Owner); // downtown stays with the county
        string[] east = ["Madison", "East Nashville", "Hermitage", "Antioch", "Green Hills"];
        Assert.All(davidson.Zones, z => Assert.Equal(east.Contains(z.Name) ? reds : board, z.Owner));
        Assert.All(davidson.Zones.Where(z => z.Owner == reds), z => Assert.True(z.Watch >= 100, $"{z.Name} has a watch of {z.Watch}"));

        // Nobody storms the other's streets by accident: the Board's army sits downtown, and the line holds.
        c.Advance(20);
        Assert.Equal(5, davidson.Zones.Count(z => z.Owner == reds));
        Assert.DoesNotContain(c.Battles, b => b.Province == davidson.Province);
        var guard = c.Armies.First(a => a.Faction == board && a.Province == davidson.Province);
        Assert.Equal(reds, c.HeldAgainst(davidson, board)?.Owner);

        // Ordered in, it fights for them zone by zone.
        c.SetStorm(guard, true);
        c.Advance(3);
        Assert.Contains(c.Battles, b => b.Province == davidson.Province && b.Zone.Owner == reds);
        c.Advance(60);
        Assert.True(davidson.Zones.Count(z => z.Owner == reds) < 5, "the Board took nothing back");
    }

    [Fact]
    public void AFrontMustSplitSomeoneElsesCounty()
    {
        var c = Campaign.StartTennessee();
        Assert.Throws<InvalidDataException>(() => c.SplitWith("murfreesboro | Rutherford | Smyrna"));
        Assert.Throws<InvalidDataException>(() => c.SplitWith("murfreesboro | Davidson | Downtown Nashville"));
        Assert.Throws<InvalidDataException>(() => c.SplitWith("murfreesboro | Davidson | Brooklyn"));
    }

    [Fact]
    public void BigCountiesAreSplitIntoZones()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        Zone[] Of(string county) => c.CountyOf(c.Map.Find(county)!).Zones.ToArray();
        Assert.Equal(11, Of("Shelby").Length); // the two big cities
        Assert.Equal(11, Of("Davidson").Length);
        Assert.Equal(4, Of("Knox").Length);
        Assert.Equal(2, Of("Wilson").Length);
        Assert.Single(Of("Pickett"));
        foreach (var p in c.Map.Provinces)
        {
            var zones = c.CountyOf(p).Zones;
            Assert.Equal(zones.Count, zones.Select(z => z.Name).Distinct().Count());
            Assert.All(zones, z => Assert.Equal(p, c.Map.At(z.Center)));
            Assert.All(zones, z => Assert.Equal(c.OwnerOf(p), z.Owner));
        }
    }

    [Fact]
    public void ACityTakesMoreThanOneFight()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        c.StageBattle(a, inCity: true);
        var place = d.Capital;
        var county = c.CountyOf(place);
        foreach (var z in county.Zones) (z.Owner, z.Watch) = (d, Zone.WatchWanted(z.Size)); // nothing taken yet
        var army = c.Armies.First(x => x.Faction == a);
        var fights = new HashSet<string>();
        var owned = new List<int>();
        for (var i = 0; i < 600 && c.OwnerOf(place) != a; i++)
        {
            new float[] { 400, 240, 96 }.CopyTo(army.Men, 0); // an army that does not tire
            c.Advance(0.1);
            foreach (var b in c.Battles.Where(b => b.Province == place)) fights.Add(b.Zone.Name);
            if (c.OwnerOf(place) == d) owned.Add(county.Zones.Count(z => z.Owner == a));
        }
        Assert.Equal(a, c.OwnerOf(place));
        Assert.Equal(county.Zones.Count, fights.Count);
        Assert.Equal(county.Zones[0].Name, fights.Last()); // the middle falls last
        Assert.Equal(owned.Order(), owned);
        Assert.All(county.Zones, z => Assert.Equal(a, z.Owner));
    }

    [Fact]
    public void ABeatenDefenderFallsBackToTheNextZone()
    {
        var (c, a, d) = Staged();
        var b = c.Battles[0];
        var defender = c.Armies.First(x => x.Faction == d);
        c.FallBack(b, 0);
        for (var i = 0; i < 50 && c.Battles.Contains(b); i++) c.Advance(0.02);
        Assert.Equal(a, b.Zone.Owner);
        Assert.Equal(d, c.OwnerOf(b.Province));
        Assert.Equal(b.Province, defender.Province);
        Assert.False(defender.IsRetreating);
        Assert.True(c.RegroupLeft(defender) > 1);
        Assert.Empty(c.Battles);
        // After a rest the next fight is for the other half.
        for (var i = 0; i < 40 && c.Planning is null; i++) c.Advance(0.1);
        Assert.NotEqual(b.Zone, c.Planning!.Zone);
        Assert.Equal(d, c.Planning.Sides[0]);
    }

    [Fact]
    public void ZonesNobodyStaysToHoldGoBack()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, d) = (c.Factions[1], c.Factions[2]);
        c.StageBattle(a, inCity: true);
        var place = c.CountyOf(d.Capital);
        Assert.Contains(place.Zones, z => z.Owner == a);
        foreach (var x in c.Armies.Where(x => x.Faction == a)) (x.Province, x.CameFrom) = (a.Capital, null);
        c.Advance(6);
        Assert.All(place.Zones, z => Assert.Equal(d, z.Owner));
    }

    [Fact]
    public void TownsRaiseAWatchFromTheirPeople()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var home = c.CountyOf(c.Factions[0].Capital);
        foreach (var z in home.Zones) z.Watch = 0;
        c.Advance(30);
        Assert.All(home.Zones, z => Assert.True(z.Watch > Zone.WatchWanted(z.Size) * 0.8f, $"{z.Name} {z.Watch}"));
    }

    private static (Skirmish Fight, Squad Attacker, Squad Defender) Duel(bool city, Func<Skirmish, Vector2> place, float apart, Func<Skirmish, bool>? field = null, bool fort = false)
    {
        for (var f = 0; f < 5; f++)
        {
            var c = Campaign.StartTennessee(plain: true, classic: true);
            c.Player = c.Factions[f];
            c.StageBattle(c.Player, city);
            if (fort) c.CountyOf(c.Armies.First(a => a.Faction == c.Player).Province).BuildingList.Add(BuildingKind.Fort);
            c.Advance(0.02);
            var fight = c.Planning!.Skirmish;
            if (field is not null && !field(fight)) continue;
            (fight.Plans[0], fight.Plans[1]) = (BattlePlan.Hold, BattlePlan.Hold);
            fight.Begin();
            foreach (var s in fight.Squads) s.Block = -1;
            foreach (var s in fight.Squads) s.Position = s.Goal = (fight.Field.Half - new Vector2(10, 5)) * (s.Side == 0 ? -1 : 1);
            var defender = fight.Squads.First(s => s.Side == 0 && s.Kind == UnitKind.Militia && s.IsActive);
            var attacker = fight.Squads.First(s => s.Side == 1 && s.Kind == UnitKind.Militia && s.IsActive);
            defender.Position = defender.Goal = place(fight);
            attacker.Position = attacker.Goal = defender.Position + new Vector2(0, apart);
            (defender.Facing, attacker.Facing) = (0, MathF.PI);
            foreach (var s in fight.Squads) fight.FormUp(s);
            return (fight, attacker, defender);
        }
        throw new InvalidOperationException("No such field");
    }

    [Fact]
    public void InfantryHidesInWoodsAndAmbushes()
    {
        static bool HasWoods(Skirmish f) => f.Patches.Any(p => p.Kind == PatchKind.Woods);
        var (fight, attacker, hiding) = Duel(false, f => f.Patches.First(p => p.Kind == PatchKind.Woods).Center, 400, HasWoods);
        Run(fight, 13f);
        Assert.True(hiding.IsHidden, $"moving {hiding.IsMoving} at {hiding.Position} for {hiding.Goal}, winner {fight.Winner}");
        Assert.False(attacker.IsHidden);

        // In range but not yet seen: the hidden side shoots first, and harder.
        attacker.Position = attacker.Goal = hiding.Position + new Vector2(0, 90);
        attacker.Facing = MathF.PI;
        fight.FormUp(attacker);
        var ambush = false;
        for (var i = 0; i < 10 && !ambush; i++)
        {
            fight.Step(Campaign.FightStep);
            ambush = hiding.IsAmbushing;
        }
        Assert.True(ambush, $"target {hiding.Target?.Kind} hidden {hiding.IsHidden} sees {fight.Sees(hiding, attacker)} {hiding.Position} {attacker.Position} facing {hiding.Facing}");
        Assert.Equal(attacker, hiding.Target);
        Run(fight, 1f);
        Assert.False(hiding.IsHidden); // and gives itself away
        Assert.True(attacker.StartMen - attacker.Men > (hiding.StartMen - hiding.Men) * 1.5f, $"{attacker.StartMen - attacker.Men} against {hiding.StartMen - hiding.Men}");
    }

    [Fact]
    public void AttackersCombTheWoodsBeforeTheyGiveUp()
    {
        var (fight, near, hiding) = Duel(false, f => f.Patches.First(p => p.Kind == PatchKind.Woods).Center, 300, f => f.Patches.Any(p => p.Kind == PatchKind.Woods));
        // Rangers like to shoot from farther away than anyone in the woods can be seen.
        var seeking = fight.Squads.First(s => s.Side == 1 && s.Kind == UnitKind.Rangers && s.IsActive);
        seeking.Position = seeking.Goal = near.Position + new Vector2(hiding.Position.X > 0 ? -250 : 250, 0);
        foreach (var s in fight.Squads.Where(s => s != seeking && s != hiding)) (s.IsGone, s.IsReserve) = (true, false);
        (fight.Plans[1], fight.Resolves[0], fight.Resolves[1]) = (BattlePlan.Advance, Resolve.LastMan, Resolve.LastMan);
        var met = false;
        while (fight.Winner is null && !met)
        {
            fight.Step(Campaign.FightStep);
            met = fight.Squads.Any(s => s.Target is not null);
        }
        Assert.True(met);
    }

    [Fact]
    public void InfantryGoesIntoBuildingsAndIsHarderToHitThere()
    {
        float Lost(bool indoors)
        {
            var (fight, attacker, defender) = Duel(true, f => f.Blocks.MaxBy(b => b.Center.Y)!.Center, 110);
            var block = fight.Blocks.MaxBy(b => b.Center.Y)!;
            attacker.Position = attacker.Goal = defender.Position + new Vector2(0, block.Within(defender.Position, defender.Position + new Vector2(0, 300)) + 100);
            defender.Block = indoors ? fight.Blocks.ToList().FindIndex(b => b.Center == defender.Position) : -1;
            if (!indoors) // the same distance, out in the open
            {
                defender.Position = defender.Goal = new Vector2(40, -150) + fight.Field.Half * new Vector2(-1, 1);
                attacker.Position = attacker.Goal = new Vector2(40, -50) + fight.Field.Half * new Vector2(-1, 1);
            }
            foreach (var s in new[] { attacker, defender }) fight.FormUp(s);
            for (var i = 0; i < 70; i++)
            {
                (defender.Facing, attacker.Facing) = (0, MathF.PI);
                fight.Step(Campaign.FightStep);
            }
            if (indoors) Assert.True(defender.Block >= 0);
            return defender.StartMen - defender.Men;
        }
        var (inside, outside) = (Lost(true), Lost(false));
        Assert.True(outside > 1 && inside < outside * 0.75f, $"{inside} lost indoors, {outside} outside");
    }

    [Fact]
    public void AFortHelpsDefendersAsMuchAsItSays()
    {
        float Lost(bool fort)
        {
            var (fight, attacker, defender) = Duel(false, Open, 90, fort: fort);
            var before = 0f;
            for (var i = 0; i < 12; i++)
            {
                (defender.Facing, attacker.Facing) = (0, MathF.PI);
                before = defender.Men;
                fight.Step(Campaign.FightStep);
            }
            Assert.Equal(1f, fight.CoverAt(defender.Position));
            return before - defender.Men; // in the last step, when both are shooting
        }
        static Vector2 Open(Skirmish f) => Enumerable.Range(0, 400).Select(i => new Vector2(-500 + i % 20 * 20, -300 + i / 20 * 20)).First(p => f.Patches.All(w => Vector2.Distance(w.Center, p + new Vector2(0, 45)) > w.Radius + 130) && !f.InRiver(p));
        Assert.Equal(Rules.FortDefence, Lost(false) / Lost(true), 0.1f);
        Assert.Contains($"{(Rules.FortDefence - 1) * 100:0}%", Rules.Of(BuildingKind.Fort).Effect);
    }

    [Fact]
    public void OnlyInfantryGoesIndoors()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        c.Player = c.Factions[0];
        c.StageBattle(c.Player, inCity: true);
        c.Advance(0.02);
        var fight = c.Planning!.Skirmish;
        fight.Begin();
        var indoors = 0;
        while (fight.Winner is null)
        {
            fight.Step(Campaign.FightStep);
            foreach (var s in fight.Squads.Where(s => s.Block >= 0))
            {
                Assert.NotEqual(UnitKind.Trucks, s.Kind);
                indoors++;
            }
            // One squad to a place.
            var taken = fight.Squads.Where(s => s.IsOnField && s.Block >= 0).Select(s => (s.Block, s.Spot)).ToArray();
            Assert.Equal(taken.Length, taken.Distinct().Count());
        }
        Assert.True(indoors > 50);
    }

    [Fact]
    public void RoadsSpeedUpVehicles()
    {
        float Driven(bool road)
        {
            var (fight, _, _) = Duel(false, _ => new Vector2(-590, -395), 780);
            var truck = fight.Squads.First(s => s.Side == 0 && s.Kind == UnitKind.Trucks);
            var lane = fight.Lanes[1];
            var start = Vector2.Lerp(lane[0], lane[1], 0.3f);
            truck.Position = road ? start : Enumerable.Range(0, 400).Select(i => new Vector2(-500 + i % 20 * 20, -300 + i / 20 * 20)).First(p => !Enumerable.Range(0, 8).Any(k => fight.OnPaved(p + new Vector2(k * 10, 0)) || fight.InRiver(p + new Vector2(k * 10, 0)) || fight.Patches.Any(x => Vector2.Distance(x.Center, p + new Vector2(k * 10, 0)) < x.Radius + 5)));
            var from = truck.Position;
            for (var i = 0; i < 4; i++)
            {
                truck.Goal = road ? Vector2.Lerp(lane[0], lane[1], 0.9f) : from + new Vector2(110, 0);
                fight.Step(Campaign.FightStep);
            }
            return Vector2.Distance(from, truck.Position);
        }
        var (on, off) = (Driven(true), Driven(false));
        Assert.True(off > 5 && on > off * 1.6f, $"{on} on the road, {off} beside it");
    }

    [Fact]
    public void EveryKindOfUnitCanFight()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var fight = new Skirmish();
            for (var side = 0; side < 2; side++)
            {
                var army = new Army(side, c.Factions[side], "Test", c.Map.Provinces[0]);
                army.Men[(int)kind] = 1000;
                fight.Deploy(side, army);
                fight.Arrange(side);
                Assert.Equal(Rules.Of(kind).MostSquads, fight.Squads.Count(s => s.Side == side));
                Assert.True(fight.PlacedCount(side) >= Math.Min(Rules.Of(kind).Role == Role.Vehicles ? 4 : fight.MostPlaced, Rules.Of(kind).MostSquads), $"{kind}: {fight.PlacedCount(side)} in the line");
            }
        }
    }

    [Fact]
    public void EveryTownHasItsStreets()
    {
        var map = ProvinceMap.LoadTennessee();
        Assert.All(map.Provinces.Where(p => p.ZoneSites.Count > 1), p => Assert.Equal(p.ZoneSites.Count, p.TownPlans.Count));
        foreach (var (county, blocks) in new[] { ("Shelby", 200), ("Davidson", 200), ("Rutherford", 200), ("Knox", 200), ("Hamilton", 200) })
            Assert.True(map.Find(county)!.TownPlans[0].Blocks.Count >= blocks, county);
    }

    /// <summary>Every zone with houses, fought over from one of the eight directions by equal armies.</summary>
    private static Skirmish InTown(Campaign c, Zone zone, int fips, int plan, int wind)
    {
        var (sin, cos) = MathF.SinCos(wind * MathF.PI / 4);
        var county = c.Map.Provinces.First(p => p.Fips == fips);
        var fight = new Skirmish().WithTown(county.TownPlans[plan], zone.Size, new Vector2(sin, cos));
        for (var side = 0; side < 2; side++)
        {
            var army = new Army(side, c.Factions[side], "Test", county);
            new float[] { 100, 60, 24 }.CopyTo(army.Men, 0);
            fight.Deploy(side, army);
            fight.Plans[side] = side == 0 ? BattlePlan.Hold : BattlePlan.Assault;
            fight.Arrange(side);
            fight.AutoReserves[side] = true;
        }
        return fight;
    }

    [Fact]
    public void EveryTownCanBeFoughtOver()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var towns = c.Map.Provinces.Where(p => p.TownPlans.Count > 0).SelectMany(p => c.CountyOf(p).Zones.Select((z, i) => (Zone: z, p.Fips, Plan: i))).ToArray();
        Assert.Equal(74, towns.Length);
        var n = 0;
        foreach (var (zone, fips, plan) in towns)
        {
            var least = zone.Size switch { TownSize.City => 80, TownSize.Town => 8, _ => 4 };
            for (var wind = 0; wind < 8; wind++)
            {
                var fight = InTown(c, zone, fips, plan, wind);
                Assert.True(fight.Blocks.Count >= least, $"{zone.Name} ({zone.Size}) from {wind}: {fight.Blocks.Count} blocks");
                Assert.All(fight.Squads.Where(s => s.IsOnField), s => Assert.True(fight.BlockAt(s.Position) < 0 || s.Block >= 0, $"{zone.Name}: a squad starts inside the houses"));
                if (wind != n % 8 || n % 4 != 0) continue; // fighting in all of them takes a minute
                fight.Begin();
                while (fight.Winner is null && fight.Time < 600) fight.Step(Campaign.FightStep);
                var lost = fight.Squads.Sum(s => s.Kind == UnitKind.Trucks ? 0 : 20 - s.Men);
                Assert.True(fight.Winner is not null && lost > 10, $"{zone.Name} from {wind}: nobody gets anywhere, {lost} lost");
            }
            n++;
        }
    }

    [Fact]
    public void ACapitalIsALargerBattleThatAStrongArmyWins()
    {
        Skirmish Attack(float times)
        {
            var c = Campaign.StartTennessee(plain: true, classic: true);
            c.Player = c.Factions[1];
            c.StageBattle(c.Player, inCity: true);
            var army = c.Armies.First(x => x.Faction == c.Player);
            for (var k = 0; k < army.Men.Length; k++) army.Men[k] *= times;
            c.Advance(0.02);
            var fight = c.Planning!.Skirmish;
            (fight.Plans[0], fight.Plans[1]) = (BattlePlan.Hold, BattlePlan.Assault);
            fight.Arrange(0);
            fight.Arrange(1);
            Assert.Equal(FieldSize.Capital, fight.Field);
            Assert.True(times < 1 || fight.ReservesOf(1).Any(), "some are kept back");
            fight.AutoReserves[0] = fight.AutoReserves[1] = true;
            fight.Begin();
            while (fight.Winner is null) fight.Step(Campaign.FightStep);
            return fight;
        }
        Assert.Equal(0, Attack(0.6f).Winner);
        Assert.Equal(1, Attack(2).Winner);
        var (open, _, _) = Staged(begin: false);
        Assert.Equal(FieldSize.Normal, open.Planning!.Skirmish.Field);
    }

    [Fact]
    public void ACounterAttackFromTheSameCountyStillHasADirection()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        c.Player = c.Factions[1];
        c.StageBattle(c.Player, inCity: true);
        for (var i = 0; i < 400; i++)
        {
            c.Advance(0.1);
            Assert.All(c.Battles, b => Assert.InRange(b.From.Length(), 0.99f, 1.01f));
            if (c.Planning is { } next) c.Settle(next);
        }
    }

    // --- Everyone is somebody.

    private static Skirmish InACity(int faction, BattlePlan plan)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        c.Player = c.Factions[faction];
        c.StageBattle(c.Player, inCity: true);
        c.Advance(0.02);
        var fight = c.Planning!.Skirmish;
        fight.Plans[1] = plan;
        fight.Arrange(1);
        fight.AutoReserves[1] = true;
        fight.Begin();
        return fight;
    }

    [Fact]
    public void SoldiersKeepApartAndOutOfOtherPeoplesHouses()
    {
        var (close, pairs, lost, all) = (0, 0, 0, 0);
        foreach (var plan in new[] { BattlePlan.Advance, BattlePlan.Assault })
        {
            var fight = InACity(1, plan);
            while (fight.Winner is null)
            {
                fight.Step(Campaign.FightStep);
                var people = fight.Squads.Where(s => s.IsOnField).SelectMany(s => s.Living).ToArray();
                for (var i = 0; i < people.Length; i++)
                    for (var k = i + 1; k < people.Length; k++)
                    {
                        var (a, b) = (people[i], people[k]);
                        var room = (a.Squad.IsVehicle ? Skirmish.VehicleRoom : Skirmish.SoldierRoom) + (b.Squad.IsVehicle ? Skirmish.VehicleRoom : Skirmish.SoldierRoom);
                        var d = Vector2.Distance(a.Position, b.Position);
                        if (d > room * 1.5f) continue;
                        pairs++;
                        if (d < room * 0.5f) close++; // half inside each other
                    }
                foreach (var m in people)
                {
                    all++;
                    var block = fight.BlockAt(m.Position);
                    if (block < 0) continue;
                    if (m.Squad.IsVehicle) Assert.True(Vector2.Distance(fight.Blocks[block].Edge(m.Position), m.Position) < 12, $"A truck inside the houses at {m.Position}");
                    else if (block != m.Squad.Block && Vector2.Distance(fight.Blocks[block].Edge(m.Position), m.Position) > 25) lost++; // still on the way out is fine
                }
            }
        }
        Assert.True(close < pairs * 0.02f, $"{close} of {pairs} pairs overlap");
        Assert.True(lost < all * 0.02f, $"{lost} of {all} deep in a block they do not hold");
    }

    [Fact]
    public void OnlyThoseWhoSeeSomeoneShoot()
    {
        var fight = InACity(1, BattlePlan.Advance);
        var (aimed, idle) = (0, 0);
        while (fight.Winner is null)
        {
            fight.Step(Campaign.FightStep);
            foreach (var s in fight.Squads.Where(s => s.IsActive && s.Target is not null && s.Firing > 0))
                foreach (var m in s.Living)
                {
                    if (m.Aim is null) { idle++; continue; }
                    aimed++;
                    Assert.Same(s.Target, m.Aim.Squad);
                }
        }
        Assert.True(aimed > 1000 && idle > 100, $"{aimed} aimed, {idle} had nobody in sight");
    }

    [Fact]
    public void ASquadHasAsManySoldiersAsMen()
    {
        var fight = InACity(4, BattlePlan.Assault);
        while (fight.Winner is null)
        {
            fight.Step(Campaign.FightStep);
            foreach (var s in fight.Squads.Where(s => !s.IsGone)) Assert.InRange(s.Living.Count() - s.Men / Rules.Of(s.Kind).Crew, -0.05f, 1.01f);
        }
        Assert.Contains(fight.Squads, s => s.Soldiers.Any(m => m.IsDead));
    }

    [Fact]
    public void SoldiersTakeTheirOwnWayRoundABlock()
    {
        var (fight, _, squad) = Duel(true, f => f.Streets[0].Line[0], 400);
        foreach (var s in fight.Squads.Where(s => s != squad)) (s.IsGone, s.IsReserve) = (true, false);
        fight.Squads.First(s => s.Side == 1).IsGone = false;
        (fight.Resolves[0], fight.Resolves[1]) = (Resolve.LastMan, Resolve.LastMan);
        (fight.AutoReserves[0], fight.AutoReserves[1]) = (false, false);
        var block = fight.Blocks.MinBy(b => Vector2.Distance(b.Center, Vector2.Zero))!;
        squad.Position = squad.Goal = block.Edge(block.Center + new Vector2(0, -300)) + new Vector2(0, -15);
        fight.FormUp(squad);
        squad.Goal = block.Edge(block.Center + new Vector2(0, 300)) + new Vector2(0, 15);
        var far = squad.Goal;
        for (var i = 0; i < 170 && fight.Winner is null; i++) { squad.Goal = far; fight.Step(Campaign.FightStep); }
        var there = squad.Living.Count(m => Vector2.Distance(m.Position, far) < 60);
        Assert.True(there >= squad.Living.Count() * 0.9f, $"{there} of {squad.Living.Count()} arrived, winner {fight.Winner} at {fight.Time}, squad at {squad.Position} for {far}, block {squad.Block}, lag {squad.Lag}, first {squad.Living.First().Position}");
    }
}
