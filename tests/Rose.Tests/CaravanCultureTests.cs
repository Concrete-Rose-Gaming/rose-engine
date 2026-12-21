using CaravanWars.Sim;
using Xunit;

namespace Rose.Tests;

/// <summary>Cultures and happiness in Project 4X-2.</summary>
public class CaravanCultureTests
{
    private static Campaign New() => Campaign.StartTennessee(plain: true, classic: true);
    private static County In(Campaign c, string name) => c.CountyOf(c.Map.Find(name)!);
    private static Culture The(Campaign c, string id) => c.Cultures.First(x => x.Id == id);

    [Fact]
    public void EveryCountyHasItsPeople()
    {
        var c = New();
        foreach (var p in c.Map.Provinces)
        {
            var county = c.CountyOf(p);
            Assert.Equal(1f, c.Cultures.Sum(county.ShareOf), 0.001f);
            Assert.True(county.ShareOf(c.MainCultureOf(county)) > 0.5f, $"{p.Name} has no culture of its own");
            Assert.InRange(county.ShareOf(The(c, "uprooted")), 0.05f, 0.2f);
        }
        foreach (var (name, id) in new[] { ("Shelby", "bluffcity"), ("Davidson", "basin"), ("Anderson", "keepers"), ("Montgomery", "oldguard"), ("Knox", "ridgekin"), ("Cumberland", "diggers"), ("Lake", "delta") })
            Assert.Equal(id, c.MainCultureOf(In(c, name)).Id);
        Assert.Equal("bluffcity", c.StateOf(c.Faction("memphis")).Culture.Id);
        Assert.All(c.Cultures, x => Assert.Contains(c.Map.Provinces, p => c.CountyOf(p).ShareOf(x) > 0.1f));
    }

    [Fact]
    public void WhatPeopleFeelAddsUpToTheirHappiness()
    {
        var c = New();
        c.Advance(120);
        var county = In(c, "Davidson");
        var own = c.MainCultureOf(county);
        Assert.Equal(c.FeelingsOf(county, own).Sum(r => r.Points), county.HappinessOf(own), 4f);
        Assert.All(c.Map.Provinces, p => Assert.InRange(c.CountyOf(p).Happiness, 0, 100));
        Assert.All(c.Map.Provinces, p => Assert.Equal(1f, c.Cultures.Sum(c.CountyOf(p).ShareOf), 0.01f));
    }

    [Fact]
    public void PuttingYourOwnPeopleFirstCostsYouTheOthers()
    {
        (float Own, float Other) After(Creed creed)
        {
            var c = New();
            var f = c.Faction("memphis");
            c.SetOwner(c.Map.Find("Lake")!, f);
            c.SetCreed(f, creed);
            c.Advance(40);
            return (In(c, "Shelby").HappinessOf(The(c, "bluffcity")), In(c, "Lake").HappinessOf(The(c, "uprooted")));
        }
        var (equal, first) = (After(Creed.Equal), After(Creed.OwnFirst));
        Assert.True(first.Own > equal.Own + 4, $"{first.Own} against {equal.Own}");
        Assert.True(first.Other < equal.Other - 4, $"{first.Other} against {equal.Other}");
    }

    [Fact]
    public void StrangersAndDistanceMakeRulingHarder()
    {
        var c = New();
        var f = c.Faction("memphis");
        foreach (var name in new[] { "Tipton", "Johnson" }) c.SetOwner(c.Map.Find(name)!, f);
        c.Advance(10); // in the end Johnson throws them out
        var (near, far) = (In(c, "Tipton"), In(c, "Johnson"));
        Assert.DoesNotContain(c.FeelingsOf(near, The(c, "bluffcity")), r => r.Why is "Ruled by strangers" or "Far from the capital");
        Assert.Contains(c.FeelingsOf(far, The(c, "ridgekin")), r => r.Why == "Far from the capital" && r.Points < -10);
        Assert.Contains(c.FeelingsOf(far, The(c, "ridgekin")), r => r.Why == "Not ruled by their own");
        Assert.True(near.Happiness > far.Happiness + 8);
    }

    [Fact]
    public void ReliefHelpsForAWhile()
    {
        var c = New();
        var f = c.Faction("knoxville");
        var county = In(c, "Knox");
        c.Grant(f, new Goods(200, 0, 100));
        c.Advance(1);
        var (before, food) = (county.Happiness, c.StateOf(f).Stock.Food);
        Assert.True(c.SendRelief(f, county.Province));
        Assert.Equal(food - Rules.ReliefCost.Food, c.StateOf(f).Stock.Food, 0.01f);
        Assert.Equal("Help is still arriving", c.CannotSendRelief(f, county.Province));
        Assert.Equal("Not your county", c.CannotSendRelief(f, c.Map.Find("Shelby")!));
        c.Advance(12);
        Assert.Null(c.CannotSendRelief(f, county.Province));
        Assert.True(county.Relief is > 0.4f and < 0.6f, $"{before} before, {county.Happiness} after");
    }

    [Fact]
    public void PeopleTakeTheirCultureAlong()
    {
        var c = New();
        var seen = false;
        for (var day = 0; day < 60; day++)
        {
            c.Advance(1);
            foreach (var m in c.Migrants)
            {
                Assert.Equal(1f, c.Cultures.Sum(m.ShareOf), 0.001f);
                seen = true;
            }
        }
        Assert.True(seen);
        // Someone always ends up where others were at home.
        Assert.Contains(c.Map.Provinces, p => c.CountyOf(p).ShareOf(The(c, "basin")) > 0.02f && !p.Neighbors.Append(p.Index).Any(n => c.Map.Provinces[n].Terrain == Terrain.Basin));
    }

    [Theory]
    [InlineData("a | A | G | FFFFFF | Plenty | Plain", "7 parts")]
    [InlineData("a | A | G | red | Plenty | Plain | x", "not a colour")]
    [InlineData("a | A | G | FFFFFF | Beer | Plain | x", "care about 'Beer'")]
    [InlineData("a | A | G | FFFFFF | Plenty | Narnia | x", "called 'Narnia'")]
    [InlineData("", "no cultures")]
    public void BrokenCulturesSayWhatIsWrong(string text, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => Culture.Parse(ProvinceMap.LoadTennessee(), text)).Message);
}
