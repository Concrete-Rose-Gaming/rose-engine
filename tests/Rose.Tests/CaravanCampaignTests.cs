using System.Numerics;
using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanCampaignTests
{
    private static Campaign New() => Campaign.StartTennessee();

    [Fact]
    public void InterstatesRunThroughTheRightCounties()
    {
        var c = New();
        string[] On(string road) => c.Map.Provinces.Where(p => c.Infrastructure.InterstatesIn(p).Contains(road)).Select(p => p.Name).ToArray();
        foreach (var name in new[] { "Shelby", "Madison", "Humphreys", "Davidson", "Putnam", "Cumberland", "Knox", "Cocke" }) Assert.Contains(name, On("I-40"));
        foreach (var name in new[] { "Montgomery", "Davidson", "Rutherford", "Coffee", "Hamilton" }) Assert.Contains(name, On("I-24"));
        Assert.DoesNotContain("Lawrence", On("I-40"));
        Assert.True(c.Infrastructure.RoadBetween(c.Map.Find("Davidson")!, c.Map.Find("Rutherford")!));
        Assert.False(c.Infrastructure.RoadBetween(c.Map.Find("Wayne")!, c.Map.Find("Lawrence")!));
    }

    [Fact]
    public void SitesStandInOrBesideTheCountyTheyCountFor()
    {
        foreach (var s in New().Infrastructure.Sites)
        {
            // River works sit on county lines, so allow a few km.
            var ok = s.Province.Contains(s.Position) || s.Province.Polygons.SelectMany(r => r[0]).Any(v => Vector2.Distance(v, s.Position) < 5f);
            Assert.True(ok, $"{s.Name} is not in {s.Province.Name}");
        }
    }

    [Fact]
    public void AnArmyMarchesToItsDestinationInTheTimePromised()
    {
        var c = New();
        var army = c.Armies[0];
        var target = c.Map.Find("Davidson")!;
        Assert.True(c.March(army, target));
        Assert.Same(target, army.Destination);
        var promised = c.DaysLeft(army);
        Assert.InRange(promised, 4f, 12f); // about 320 km, mostly interstate
        for (var i = 0; i < 400 && army.IsMarching; i++)
        {
            var before = army.Position;
            c.Advance(0.05f);
            Assert.True(Vector2.Distance(before, army.Position) <= Campaign.RoadSpeed * 0.05f + 0.01f, "no jumps");
        }
        Assert.Same(target, army.Province);
        Assert.InRange((float)c.Days, promised - 0.01f, promised + 0.06f);
    }

    [Fact]
    public void BigAndSmallStepsAgree()
    {
        var a = New();
        var b = New();
        foreach (var c in new[] { a, b }) c.March(c.Armies[3], c.Map.Find("Shelby")!);
        a.Advance(3f);
        for (var i = 0; i < 300; i++) b.Advance(0.01f);
        Assert.True(Vector2.Distance(a.Armies[3].Position, b.Armies[3].Position) < 0.1f);
    }

    [Fact]
    public void NewOrdersOnTheRoadDoNotTeleport()
    {
        var c = New();
        var army = c.Armies[1];
        c.March(army, c.Map.Find("Shelby")!);
        c.Advance(0.2f);
        var at = army.Position;
        var next = army.Route[0];
        Assert.True(c.March(army, c.Map.Find("Davidson")!));
        Assert.Equal(at, army.Position);
        Assert.Same(next, army.Route[0]);
        c.Advance(30f);
        Assert.Equal("Davidson", army.Province.Name);
        Assert.True(c.March(army, army.Province));
        Assert.False(army.IsMarching);
    }
}
