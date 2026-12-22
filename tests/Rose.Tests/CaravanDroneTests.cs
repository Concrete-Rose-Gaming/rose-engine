using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanDroneTests
{
    private static (Skirmish Fight, Army A, Army B) Fight(UnitKind a, float menA, UnitKind b, float menB)
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var fight = new Skirmish();
        var armies = new Army[2];
        foreach (var (side, kind, men) in new[] { (0, a, menA), (1, b, menB) })
        {
            armies[side] = new Army(side, c.Factions[side], "Test", c.Map.Provinces[0]);
            armies[side].Men[(int)kind] = men;
            fight.Deploy(side, armies[side]);
            fight.Arrange(side);
        }
        fight.Begin();
        return (fight, armies[0], armies[1]);
    }

    private static void Run(Skirmish fight, float seconds)
    {
        for (var until = fight.Time + seconds; fight.Time < until && fight.Winner is null;) fight.Step(Campaign.FightStep);
    }

    [Fact]
    public void AnyoneWithDroneWorksBuildsDrones()
    {
        var c = Campaign.StartTennessee(classic: true);
        foreach (var f in c.Factions.Where(f => !f.IsRebel))
            foreach (var kind in Enum.GetValues<UnitKind>().Where(k => Rules.Of(k).IsDrone))
            {
                Assert.True(f.Doctrine.CanRaise(kind));
                Assert.Equal(BuildingKind.DroneWorks, Rules.Of(kind).Workshop);
                Assert.Equal("Needs drone works", c.CannotRecruit(f, f.Capital, kind, 1));
            }
        var board = c.Faction("nashville");
        c.Grant(board, new Goods(300, 300, 300));
        Assert.True(c.Build(board, board.Capital, BuildingKind.DroneWorks));
        c.Advance(Rules.Of(BuildingKind.DroneWorks).Days + 1);
        var ready = c.ManpowerOf(board);
        Assert.True(c.Recruit(board, board.Capital, UnitKind.SuicideDrones, 1));
        // Drones take only their operators from manpower.
        Assert.Equal(ready - Rules.Of(UnitKind.SuicideDrones).Men * Rules.Of(UnitKind.SuicideDrones).Operators, c.ManpowerOf(board), 1);
    }

    [Fact]
    public void SuicideDronesSpendThemselvesOnTheEnemy()
    {
        var (fight, drones, foe) = Fight(UnitKind.SuicideDrones, 30, UnitKind.Militia, 200);
        Run(fight, 120);
        var left = fight.Squads.Where(s => s.Army == drones).Sum(s => s.Men);
        Assert.True(left < 20, $"{left} drones left"); // spent striking, not shot down: militia barely touch them
        Assert.True(fight.Squads.Where(s => s.Army == foe).Sum(s => s.Men) < 190, "they hit something");
    }

    [Fact]
    public void ScoutsCarryNoWeaponsAndDronesNeverPanic()
    {
        var (fight, scouts, _) = Fight(UnitKind.ScoutQuads, 6, UnitKind.Militia, 60);
        for (var i = 0; i < 200 && fight.Winner is null; i++)
        {
            fight.Step(Campaign.FightStep);
            Assert.All(fight.Squads.Where(s => s.Army == scouts), s => Assert.Equal(0, s.Firing));
        }
        var (dogs, robots, _) = Fight(UnitKind.RobotDogs, 24, UnitKind.Regulars, 200);
        Run(dogs, 60);
        Assert.All(dogs.Squads.Where(s => s.Army == robots && !s.IsGone), s => Assert.False(s.IsRouting));
    }

    [Fact]
    public void ArmiesFightWorseAsTheStoresRunDown()
    {
        var c = Campaign.StartTennessee(classic: true);
        var f = c.Faction("memphis");
        var army = c.Armies.First(a => a.Faction == f);
        c.Advance(1);
        var full = c.EffectivenessOf(army);
        c.Grant(f, new Goods() - c.StateOf(f).Stock);
        c.Advance(1);
        Assert.True(c.StoresOf(f) < 0.75f);
        Assert.True(c.EffectivenessOf(army) < full * 0.8f, $"{c.EffectivenessOf(army)} against {full}");
    }

    [Fact]
    public void ABattalionOfAnyDesignNeedsTheWorkshopsForItsKinds()
    {
        var c = Campaign.StartTennessee(classic: true);
        var f = c.Faction("nashville");
        c.Grant(f, new Goods(300, 300, 300));
        var plan = new BattalionPlan("Battalion", [(UnitKind.Regulars, 2), (UnitKind.GrenadeQuads, 1)]);
        Assert.Equal("Grenade quads need a drone works somewhere on your land", c.CannotForm(f, f.Capital, plan));
        Assert.Equal("Add some squads first", c.CannotForm(f, f.Capital, new BattalionPlan("Battalion", [])));
        var b = c.Form(f, f.Capital, new BattalionPlan("Battalion", [(UnitKind.Regulars, 2)]))!;
        Assert.Equal("1st Nashville Battalion", b.Name);
    }
}
