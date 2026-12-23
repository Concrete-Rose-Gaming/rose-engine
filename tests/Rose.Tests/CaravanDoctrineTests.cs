using System.Numerics;
using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

/// <summary>What sets the factions of Project 4X-2 apart, and what flies.</summary>
public class CaravanDoctrineTests
{
    private static Campaign New() => Campaign.StartTennessee(classic: true);

    [Fact]
    public void EveryFactionHasItsOwnTroops()
    {
        var c = New();
        foreach (var f in c.Factions)
        {
            Assert.Equal(f.Id, f.Doctrine.FactionId);
            Assert.Equal([Role.Line, Role.Rifles, Role.Vehicles, Role.Air], f.Doctrine.Roster.Take(4).Select(k => Rules.Of(k).Role));
            Assert.Equal(f.Doctrine.FactionId == "nashville" ? [UnitKind.Tanks] : [], f.Doctrine.Roster.Skip(4));
            // The Board starts with a real army; the others with a few companies.
            if (f.Id == "nashville") Assert.InRange(c.PowerOf(f), 1500, 2400);
            else Assert.InRange(c.PowerOf(f), 480, 800);
            Assert.NotEmpty(f.Doctrine.Strong);
            Assert.NotEmpty(f.Doctrine.Weak);
            c.Grant(f, new Goods(300, 300, 300));
            foreach (var kind in Enum.GetValues<UnitKind>())
                Assert.Equal(Rules.Of(kind).IsDrone ? "Needs drone works" : !f.Doctrine.Roster.Contains(kind) ? "Not one of your units" : Rules.Of(kind).Flies ? "Needs an airfield" : null, c.CannotRecruit(f, f.Capital, kind));
        }
        Assert.Equal(5, c.Factions.Select(f => f.Doctrine.Roster[0]).Distinct().Count());
        foreach (var other in c.Factions.Where(f => f.Id != "nashville"))
        {
            var (theirs, ours) = (Rules.Of(other.Doctrine.Roster[0]), Rules.Of(UnitKind.Regulars));
            Assert.True(ours.Power > theirs.Power * 1.5f && ours.Days > theirs.Days && ours.Cost.Scrap / ours.Men > theirs.Cost.Scrap / theirs.Men, other.Name);
        }
        var guard = Rules.Of(UnitKind.BlockGuard);
        Assert.All(c.Factions.Select(f => Rules.Of(f.Doctrine.Roster[0])), r => Assert.True(guard.Cost.Food / guard.Men <= r.Cost.Food / r.Men));
    }

    [Fact]
    public void AircraftNeedAnAirfieldAndCannotHoldLand()
    {
        var c = New();
        var f = c.Faction("nashville");
        foreach (var a in c.Armies) c.SetSignUp(a, false);
        c.Grant(f, new Goods(0, 20, 100));
        Assert.True(c.Build(f, f.Capital, BuildingKind.Airfield));
        c.Advance(8.1);
        c.Grant(f, new Goods(200, 200, 200));
        Assert.True(c.Recruit(f, f.Capital, UnitKind.Gunships));
        c.Advance(Campaign.BatchDays(UnitKind.Gunships, 1, f.Doctrine) + 0.1);
        var army = c.ArmyOf("nashville");
        Assert.Equal(4, army.Count(UnitKind.Gunships));
        Assert.True(army.HasAircraft && army.HasGroundTroops);

        // On their own they are there in no time, and it does them no good.
        Array.Clear(army.Men);
        army.Men[(int)UnitKind.Gunships] = 4;
        Assert.False(army.HasGroundTroops);
        var free = c.Map.Find("Cheatham")!;
        Assert.True(c.March(army, free));
        Assert.True(c.DaysLeft(army) < c.MarchDays(f.Capital, free));
        for (var d = 0; d < 12; d++) { c.Grant(f, new Goods(5, 5, 5)); c.Advance(1); }
        Assert.Equal(free, army.Province);
        Assert.Null(c.OwnerOf(free));
        army.Men[(int)UnitKind.Regulars] = 20;
        for (var d = 0; d < 12; d++) { c.Grant(f, new Goods(5, 5, 5)); c.Advance(1); }
        Assert.Equal(f, c.OwnerOf(free));
    }

    private static Skirmish Field(Campaign c, (UnitKind Kind, float Men) defends, (UnitKind Kind, float Men) attacks, Patch[]? patches = null)
    {
        var fight = new Skirmish(patches);
        foreach (var (side, (kind, men)) in new[] { (0, defends), (1, attacks) })
        {
            var army = new Army(side, c.Factions[side], "Test", c.Map.Provinces[0]);
            army.Men[(int)kind] = men;
            fight.Deploy(side, army);
        }
        for (var side = 0; side < 2; side++) fight.ChoosePlan(side, 1);
        return fight;
    }

    [Fact]
    public void HelicoptersFlyOverEverything()
    {
        var c = New();
        c.Player = c.Faction("nashville");
        c.StageBattle(c.Player, inCity: true);
        c.Advance(0.02);
        var fight = c.Planning!.Skirmish;
        Assert.All(new[] { 0, 1 }, side => Assert.Contains(fight.Squads, s => s.Side == side && s.Flies));
        fight.Begin();
        var overHouses = false;
        for (var i = 0; i < 400 && fight.Winner is null; i++)
        {
            fight.Step(Campaign.FightStep);
            foreach (var s in fight.Squads.Where(s => s.Flies && s.IsOnField))
            {
                Assert.Equal(-1, s.Block);
                Assert.False(s.IsHidden);
                overHouses |= s.Living.Any(m => fight.BlockAt(m.Position) >= 0);
            }
        }
        Assert.True(overHouses);
    }

    [Fact]
    public void CropDustersNeverStandStill()
    {
        var fight = Field(New(), (UnitKind.Militia, 80), (UnitKind.CropDusters, 4));
        fight.Begin();
        var (passes, near) = (0, false);
        for (var i = 0; i < 300 && fight.Winner is null; i++)
        {
            fight.Step(Campaign.FightStep);
            foreach (var s in fight.Squads.Where(s => s.Flies && s.IsActive))
            {
                if (i > 30) Assert.True(s.IsMoving, $"hangs in the air at {fight.Time:0} s");
                var close = fight.Squads.Where(e => !e.Flies && e.IsActive).Any(e => Vector2.Distance(e.Position, s.Position) < 110);
                if (close && !near) passes++;
                near = close;
            }
        }
        Assert.True(passes >= 2, $"{passes} passes");
    }

    /// <summary>The share of all losses, in strength, that the first takes: attacking once and defending once.</summary>
    private static float Share(UnitKind a, UnitKind b)
    {
        var c = New();
        var sum = 0f;
        foreach (var swap in new[] { false, true })
        {
            (UnitKind, float) Of(UnitKind k) => (k, MathF.Round(1000 / Rules.Of(k).Power / Rules.Of(k).Crew) * Rules.Of(k).Crew);
            var fight = swap ? Field(c, Of(a), Of(b)) : Field(c, Of(b), Of(a));
            fight.Begin();
            while (fight.Winner is null) fight.Step(Campaign.FightStep);
            float Lost(int side) => fight.Squads.Where(s => s.Side == side).Sum(s => (s.StartMen - s.Men) * Rules.Of(s.Kind).Power);
            sum += Lost(swap ? 0 : 1) / (Lost(0) + Lost(1)) / 2;
        }
        return sum;
    }

    [Fact]
    public void EverythingHasSomethingItFears()
    {
        Assert.True(Share(UnitKind.Gunships, UnitKind.BlockGuard) < 0.4f, "gunships should beat infantry with short rifles");
        Assert.True(Share(UnitKind.Choppers, UnitKind.Mountaineers) > 0.5f, "long rifles should bring helicopters down");
        Assert.InRange(Share(UnitKind.Faithful, UnitKind.Militia), 0.2f, 0.5f);
    }

    [Fact]
    public void FactionsRuleInTheirOwnWay()
    {
        var (c, plain) = (New(), Campaign.StartTennessee(plain: true, classic: true));
        float Reach(Campaign g, string id) => g.Faction(id).Capital.Neighbors.Select(n => g.Map.Provinces[n]).Where(p => g.OwnerOf(p) is null).Average(p => g.InfluenceGain(g.Faction(id), p));
        Assert.Equal(1.35f, Reach(c, "chattanooga") / Reach(plain, "chattanooga"), 0.02f);
        Assert.Equal(0.75f, Reach(c, "memphis") / Reach(plain, "memphis"), 0.02f);
        Assert.True(c.EnvoyCostFor(c.Faction("memphis")).Food > c.EnvoyCostFor(c.Faction("nashville")).Food * 1.5f);

        var knox = c.Faction("knoxville");
        var far = c.Map.Find("Lake")!;
        c.SetOwner(far, knox);
        var main = c.MainCultureOf(c.CountyOf(far));
        Assert.Contains(c.FeelingsOf(c.CountyOf(far), main), r => r.Why == "They know that flag" && r.Points < -5);
        Assert.DoesNotContain(c.FeelingsOf(c.CountyOf(knox.Capital), c.MainCultureOf(c.CountyOf(knox.Capital))), r => r.Why == "They know that flag");

        var red = c.Faction("murfreesboro");
        Assert.Contains(c.FeelingsOf(c.CountyOf(red.Capital), c.MainCultureOf(c.CountyOf(red.Capital))), r => r.Why == "Workers come first" && r.Points > 1);
    }

    [Fact]
    public void PeopleGetUsedToTheirRulers()
    {
        var c = New();
        var f = c.Faction("memphis");
        var p = c.Map.Find("Tipton")!;
        c.SetOwner(p, f);
        c.Advance(50);
        float Custom() => c.FeelingsOf(c.CountyOf(p), c.MainCultureOf(c.CountyOf(p))).Where(r => r.Why == "Used to your rule").Sum(r => r.Points);
        Assert.Equal(Rules.CustomHappiness / Rules.CustomDays * 50, Custom(), 0.1f);
        c.SetOwner(p, c.Faction("nashville"));
        Assert.Equal(0, Custom());
    }

    [Fact]
    public void RebelsFightWithWhatTheyHave()
    {
        Assert.DoesNotContain(Doctrine.Rebels.Roster, k => Rules.Of(k).Flies);
        Assert.Contains(UnitKind.Militia, Doctrine.Rebels.Roster);
    }

    [Fact]
    public void TheComputerGoesFlying()
    {
        var c = New();
        c.ComputerPlays = true;
        for (var d = 0; d < 400 && !c.Armies.Any(a => a.HasAircraft); d += 5) c.Advance(5);
        Assert.Contains(c.Armies, a => a.HasAircraft);
    }
}
