using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

/// <summary>Rebellions in Project 4X-2.</summary>
public class CaravanRisingTests
{
    private static Province At(Campaign c, string name) => c.Map.Find(name)!;
    private static Faction? RebelsOf(Campaign c) => c.Factions.FirstOrDefault(f => f.IsRebel && !c.StateOf(f).IsOut);

    /// <summary>New Egypt rules a county at the other end of the state with a heavy hand.</summary>
    private static (Campaign C, Faction Ruler, County Place) FarAway(string name = "Johnson")
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        foreach (var a in c.Armies) c.SetSignUp(a, false);
        var f = c.Faction("memphis");
        c.SetOwner(At(c, name), f);
        c.SetLevy(f, Levy.High);
        c.SetCreed(f, Creed.OwnFirst);
        return (c, f, c.CountyOf(At(c, name)));
    }

    private static void Until(Campaign c, Func<bool> done, int days = 120)
    {
        for (var d = 0; d < days && !done(); d++) c.Advance(1);
        Assert.True(done(), $"not within {days} days");
    }

    [Fact]
    public void ARisingIsSeenComingAndThenHasAnArmy()
    {
        var (c, f, place) = FarAway();
        Until(c, () => place.Anger >= Rules.WarnAnger);
        Assert.Contains(c.Log, m => m.Text == $"Johnson County is organizing against {f.Name}");
        Assert.Equal(f, place.Owner);
        var (warned, people) = (c.Days, place.People);
        Until(c, () => RebelsOf(c) is not null);
        Assert.True(c.Days - warned >= 5, "no time to do anything about it");
        var rebels = RebelsOf(c)!;
        Assert.Equal("Free Johnson", rebels.Name);
        Assert.Equal(rebels, place.Owner);
        Assert.True(c.AtWar(rebels, f));
        Assert.False(c.AtWar(rebels, c.Faction("nashville")));
        Assert.True(c.TroopsOf(rebels) >= 30);
        Assert.True(place.People < people, "the rebels come from the people");
        Assert.Equal(6, c.FactionsNow.Count());
        Assert.All(c.Map.Provinces, p => Assert.Equal(0, c.CountyOf(p).InfluenceOf(rebels) > 0 && p.Name != "Johnson" && !p.Neighbors.Contains(place.Province.Index) ? 1 : 0));
    }

    [Fact]
    public void SoldiersKeepPeopleDown()
    {
        (int Day, Campaign C, County Place) Play(bool soldiers, int days)
        {
            var (c, f, place) = FarAway("Wayne");
            foreach (var name in new[] { "Fayette", "Hardeman", "McNairy", "Hardin" }) c.SetOwner(At(c, name), f); // the way supplies come
            if (soldiers) Assert.True(c.March(c.ArmyOf("memphis"), place.Province));
            var day = 0;
            for (; day < days && place.Owner == f; day++)
            {
                c.Grant(f, new Goods(20, 0, 0));
                c.Advance(1);
            }
            return (day, c, place);
        }
        var alone = Play(false, 100);
        Assert.InRange(alone.Day, 15, 60);
        var guarded = Play(true, alone.Day + 5);
        Assert.Equal("memphis", guarded.Place.Owner?.Id);
        Assert.True(guarded.C.IsKeptDown(guarded.Place));
        Assert.InRange(guarded.Place.Anger, 10, 99);
    }

    [Fact]
    public void SelfRuleCalmsACountyForHalfItsTaxes()
    {
        var (c, f, place) = FarAway();
        Until(c, () => place.Anger >= Rules.WarnAnger);
        var taxes = c.YieldOf(place.Province);
        Assert.Equal("This is your capital", c.CannotGrantSelfRule(f, f.Capital));
        Assert.True(c.GrantSelfRule(f, place.Province));
        Assert.Equal(taxes.Food * Rules.SelfRuleShare, c.YieldOf(place.Province).Food, 0.01f);
        c.SetLevy(f, Levy.Normal);
        var before = place.Happiness;
        c.Advance(40);
        Assert.Equal(f, place.Owner);
        Assert.True(place.Happiness > before + 10, $"{before} before, {place.Happiness} after");
        Assert.True(c.EndSelfRule(f, place.Province));
        Assert.True(place.Grudge >= 0.7f);
    }

    [Fact]
    public void ThoseWhoRiseForANeighbourJoinItAndLeaveNoTrace()
    {
        var (c, f, place) = FarAway("Union");
        var friend = c.Faction("knoxville");
        Until(c, () => RebelsOf(c) is not null);
        var rebels = RebelsOf(c)!;
        Assert.Equal(friend, c.StateOf(rebels).Aim);
        var opinion = c.Opinion(f, friend);
        Until(c, () => place.Owner == friend, 20);
        Assert.True(c.StateOf(rebels).IsOut);
        Assert.Equal(0, c.TroopsOf(rebels));
        Assert.DoesNotContain(rebels, c.FactionsNow);
        Assert.True(c.Opinion(f, friend) < opinion - 15);
    }

    [Fact]
    public void ThePlayerIsAskedFirst()
    {
        var (c, _, place) = FarAway("Union");
        c.Player = c.Faction("knoxville");
        Until(c, () => c.Offers.Any(o => o.Kind == OfferKind.Join), 150);
        Assert.NotEqual(c.Player, place.Owner);
        c.Answer(c.Offers.First(o => o.Kind == OfferKind.Join), true);
        Assert.Equal(c.Player, place.Owner);
        Assert.Empty(c.Offers);
    }

    [Fact]
    public void ARisingPutDownMakesRoomForTheNext()
    {
        var (c, f, place) = FarAway();
        Until(c, () => RebelsOf(c) is not null);
        var first = RebelsOf(c)!;
        c.SetOwner(place.Province, f);
        Assert.True(c.StateOf(first).IsOut);
        Assert.Contains(c.Log, m => m.Text == "The rising of Free Johnson is over");
        c.Advance(30);
        Assert.Equal(f, place.Owner); // nobody has the strength for another one yet
        Until(c, () => RebelsOf(c) is not null, 200);
        Assert.Equal(first.Index, RebelsOf(c)!.Index);
        Assert.NotEqual(first.Id, RebelsOf(c)!.Id);
        Assert.Equal(6, c.Factions.Count);
    }

    [Fact]
    public void RisingsAreTheSameEveryTime()
    {
        string[] Play()
        {
            var c = Campaign.StartTennessee(plain: true);
            c.ComputerPlays = true;
            for (var d = 0; d < 1500 && !c.Factions.Any(f => f.IsRebel); d += 30) c.Advance(30);
            Assert.Contains(c.Factions, f => f.IsRebel);
            return c.Digest();
        }
        Assert.Equal(Play(), Play());
    }
}
