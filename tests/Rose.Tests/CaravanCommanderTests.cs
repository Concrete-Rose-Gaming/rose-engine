using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanCommanderTests
{
    [Fact]
    public void EveryFactionStartsWithOfficersFromThePool()
    {
        var c = Campaign.StartTennessee();
        var again = Campaign.StartTennessee();
        foreach (var f in c.Factions.Where(f => !f.IsRebel))
        {
            var officers = c.CommandersOf(f);
            Assert.Equal(Rules.FirstCommanders, officers.Count);
            Assert.All(officers, o =>
            {
                Assert.InRange(o.Attack, 1, 5);
                Assert.InRange(o.Defence, 1, 5);
                Assert.InRange(o.Logistics, 1, 5);
                Assert.InRange(o.Ambition, 0, 100);
                Assert.InRange(o.Care, 0, 100);
                Assert.InRange(o.Loyalty, 50, 90);
                Assert.False(o.IsChief);
            });
            // The same campaign, the same officers.
            Assert.Equal(officers.Select(o => o.Title + o.Personality + o.Speciality), again.CommandersOf(again.Faction(f.Id)).Select(o => o.Title + o.Personality + o.Speciality));
        }
        Assert.True(c.CommandersOf(c.Faction("nashville"))[0].Title.StartsWith("Colonel ", StringComparison.Ordinal));
    }

    [Fact]
    public void ACommanderLeadsABrigadeAndMakesItBetterOrWorse()
    {
        var c = Campaign.StartTennessee(classic: true);
        var f = c.Faction("memphis");
        var army = c.Armies.First(a => a.Faction == f);
        Assert.Equal(1, c.CommandOf(army));
        var best = c.FreeCommanders(f).MaxBy(o => o.Attack + o.Defence)!;
        Assert.True(c.Assign(best, army));
        Assert.Same(best, army.Commander);
        Assert.Same(army, best.Leads);
        Assert.DoesNotContain(best, c.FreeCommanders(f));
        Assert.InRange(c.CommandOf(army), 0.8f, 1.4f);
        c.Relieve(army);
        Assert.Null(army.Commander);
        Assert.Contains(best, c.FreeCommanders(f));
        // Officers serve their own side only.
        Assert.Equal("Not one of your officers", c.CannotAssign(c.FreeCommanders(c.Faction("nashville")).First(), army));
    }

    [Fact]
    public void AnOfficerWhoseLoyaltyRunsOutAsksTheQuestion()
    {
        var c = Campaign.StartTennessee(classic: true);
        c.Events = true;
        var f = c.Faction("memphis");
        c.Player = f;
        c.StateOf(f).NextEvent = 1000;
        var army = c.Armies.First(a => a.Faction == f);
        var officer = c.FreeCommanders(f).First();
        c.Assign(officer, army);
        officer.Loyalty = 5;
        c.Advance(1);
        var card = Assert.Single(c.Pending);
        Assert.Equal("commander-breaks", card.Def.Id);
        Assert.Contains(officer.Name, card.Text);
        Assert.True(c.Answer(card, 2)); // let them go
        Assert.True(officer.IsDead);
        Assert.Null(army.Commander);
        Assert.Equal(officer.Ambition >= Rules.WarlordAmbition, !c.Armies.Contains(army));
    }

    [Fact]
    public void ATribalBandIsAnAllyNotASubordinate()
    {
        var c = Campaign.StartTennessee(classic: true);
        var f = c.Faction("knoxville");
        c.Player = f;
        var home = c.CountyOf(f.Capital);
        var band = c.Tribe(f, home, 60);
        Assert.True(band.IsTribal);
        Assert.True(band.Commander!.IsChief);
        Assert.True(band.Commander.Title.StartsWith("Chief ", StringComparison.Ordinal));
        Assert.Equal(default, c.UpkeepOf(band)); // they live off the land
        var next = c.Map.Provinces[f.Capital.Neighbors[0]];
        Assert.Equal("An allied band: its chief decides where it goes", c.CannotMarch(band, next));
        Assert.False(c.March(band, next));
        Assert.Equal("Allies have their own chiefs", c.CannotAssign(c.FreeCommanders(f).First(), band));

        // Gifts keep the chief content; without them the band goes home.
        c.Grant(f, new Goods(200, 0, 200));
        var before = band.Commander.Loyalty;
        Assert.True(c.Honor(band));
        Assert.Equal(Math.Min(100, before + Rules.ChiefGiftLoyalty), band.Commander.Loyalty, 3);
        band.Commander.Loyalty = Rules.BreakingLoyalty + 0.1f;
        c.Advance(2);
        Assert.DoesNotContain(band, c.Armies);
    }

    [Fact]
    public void SomeWhoRiseComeToFightBesideTheNeighbourTheyTrust()
    {
        var c = Campaign.StartTennessee();
        var (board, reds) = (c.Faction("nashville"), c.Faction("murfreesboro"));
        var county = c.Map.Provinces.Select(c.CountyOf).First(x => x.Owner == board && x.Province.Neighbors.Any(n => c.OwnerOf(c.Map.Provinces[n]) == reds));
        county.Influence[reds.Index] = 40;
        c.BandsFrom(county, board);
        var band = Assert.Single(c.Armies, a => a.IsTribal);
        Assert.Equal(reds, band.Faction);
        Assert.Equal(county.Province, band.Province);
    }
}
