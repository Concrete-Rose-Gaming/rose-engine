using System.Numerics;
using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanCampaignTests
{
    private static Campaign New() => Campaign.StartTennessee(plain: true, classic: true);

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
        var army = c.ArmyOf("memphis");
        var target = c.Map.Find("Williamson")!;
        Assert.True(c.March(army, target));
        Assert.Same(target, army.Destination);
        var promised = c.DaysLeft(army);
        Assert.InRange(promised, 2f, 4.5f); // about 310 km on foot, mostly ruined interstate
        for (var i = 0; i < 400 && army.IsMarching; i++)
        {
            var before = army.Position;
            c.Advance(0.05f);
            Assert.True(Vector2.Distance(before, army.Position) <= Rules.RoadSpeed * 0.05f + 0.01f, "no jumps");
        }
        Assert.Same(target, army.Province);
        Assert.InRange((float)c.Days, promised - 0.01f, promised + 0.15f);
    }

    [Fact]
    public void BigAndSmallStepsAgree()
    {
        var a = New();
        var b = New();
        foreach (var c in new[] { a, b }) c.March(c.ArmyOf("knoxville"), c.Map.Find("Fayette")!);
        a.Advance(3);
        for (var i = 0; i < 300; i++) b.Advance(0.01);
        Assert.True(Vector2.Distance(a.ArmyOf("knoxville").Position, b.ArmyOf("knoxville").Position) < 0.1f);
    }

    [Fact]
    public void NewOrdersOnTheRoadDoNotTeleport()
    {
        var c = New();
        var army = c.ArmyOf("nashville");
        c.March(army, c.Map.Find("Fayette")!);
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

    private static (Campaign C, Faction Nashville, Faction Murfreesboro) Pair()
    {
        var c = New();
        return (c, c.Faction("nashville"), c.Faction("murfreesboro"));
    }

    private static Province At(Campaign c, string name) => c.Map.Find(name)!;

    [Fact]
    public void RecruitingCostsGoodsTakesTimeAndJoinsTheGarrison()
    {
        var (c, f, _) = Pair();
        foreach (var a in c.Armies) c.SetSignUp(a, false);
        var home = f.Capital;
        var before = c.StateOf(f).Stock;
        Assert.True(c.Recruit(f, home, UnitKind.Militia));
        Assert.Equal(before - Rules.Of(UnitKind.Militia).Cost, c.StateOf(f).Stock);
        Assert.False(c.Recruit(f, home, UnitKind.Militia)); // one unit at a time
        Assert.Equal(100, c.TroopsOf(f));
        c.Advance(2.1);
        Assert.Equal(120, c.TroopsOf(f));
        Assert.Single(c.Armies, a => a.Faction == f);
        Assert.Equal("Not your county", c.CannotRecruit(f, At(c, "Wilson"), UnitKind.Militia));
    }

    [Fact]
    public void BuildingsFillSlotsAndPay()
    {
        var (c, f, _) = Pair();
        var income = c.IncomeOf(f);
        Assert.True(c.Build(f, f.Capital, BuildingKind.Farm));
        Assert.Equal("Busy: Farm", c.CannotBuild(f, f.Capital, BuildingKind.Still));
        c.Advance(4.1);
        Assert.InRange(c.IncomeOf(f).Food, income.Food + 0.2f, income.Food + 3.1f); // it fills with workers over the next days
        Assert.Equal("Already built", c.CannotBuild(f, f.Capital, BuildingKind.Farm));
        c.SetOwner(At(c, "Wilson"), f);
        c.Advance(30);
        foreach (var k in new[] { BuildingKind.Farm, BuildingKind.Scrapyard, BuildingKind.Workshop })
        {
            Assert.True(c.Build(f, At(c, "Wilson"), k));
            c.Advance(6);
        }
        Assert.Equal("No room left", c.CannotBuild(f, At(c, "Wilson"), BuildingKind.Fort));
    }

    [Fact]
    public void RestoringRoadsAndSitesPaysOff()
    {
        var (c, f, _) = Pair();
        var wilson = At(c, "Wilson");
        c.SetOwner(wilson, f);
        var before = c.MarchDays(f.Capital, wilson, drives: true);
        Assert.True(c.RepairRoad(f, wilson));
        c.Advance(4.1);
        Assert.True(c.MarchDays(f.Capital, wilson, drives: true) < before * 0.7f);
        var dam = c.Infrastructure.SitesIn(f.Capital).First();
        Assert.False(c.CountyOf(f.Capital).IsRestored(dam));
        Assert.True(c.Restore(f, dam));
        c.Advance(10.1);
        Assert.True(c.CountyOf(f.Capital).IsRestored(dam));
        Assert.Equal("No interstate here", c.CannotRepairRoad(f, At(c, "Lawrence")));
    }

    [Fact]
    public void ConditionCountsOnlyFinishedWork()
    {
        var (c, f, _) = Pair();
        // Five building places, two dams and an interstate; the barracks and the road work from the start.
        Assert.Equal((2, 8), c.ConditionOf(f.Capital));
        Assert.True(c.Restore(f, c.Infrastructure.SitesIn(f.Capital).First()));
        c.Advance(5);
        Assert.Equal((2, 8), c.ConditionOf(f.Capital));
        c.Advance(5.1);
        Assert.Equal((3, 8), c.ConditionOf(f.Capital));
        Assert.Equal((0, 3), c.ConditionOf(At(c, "Lawrence")));
    }

    [Fact]
    public void InfluenceSpreadsAndWinsACountyWithoutAFight()
    {
        var (c, f, _) = Pair();
        var p = At(c, "Cheatham");
        Assert.NotNull(c.CannotAnnex(f, p));
        c.Advance(5);
        Assert.True(c.CountyOf(p).InfluenceOf(f) > 3);
        Assert.Equal(0f, c.CountyOf(At(c, "Wayne")).InfluenceOf(f));
        for (var i = 0; i < 6 && c.CannotAnnex(f, p) is not null; i++)
        {
            Assert.True(c.SendEnvoy(f, p));
            Assert.False(c.SendEnvoy(f, p)); // they need time to come back
            c.Advance(3.1);
        }
        Assert.True(c.Annex(f, p));
        Assert.Same(f, c.OwnerOf(p));
        foreach (var county in c.Map.Provinces.Select(c.CountyOf))
            Assert.True(c.Factions.Sum(county.InfluenceOf) <= 100.01f, "influence adds up to 100 at most");
    }

    [Fact]
    public void AnArmyTakesUnclaimedLandAndTheOthersDislikeIt()
    {
        var (c, f, _) = Pair();
        var p = At(c, "Cheatham");
        var before = c.Opinion(c.Faction("memphis"), f);
        Assert.True(c.March(c.ArmyOf("nashville"), p));
        for (var i = 0; i < 800 && c.OwnerOf(p) is null; i++) c.Advance(0.01);
        Assert.Same(f, c.OwnerOf(p));
        Assert.True(c.Opinion(c.Faction("memphis"), f) < before);
    }

    [Fact]
    public void PeaceClosesBordersAndWarOpensThem()
    {
        var (c, a, b) = Pair();
        var army = c.ArmyOf("nashville");
        Assert.False(c.March(army, b.Capital));
        Assert.Contains("at peace", c.CannotMarch(army, b.Capital)!);
        Assert.Contains("Truce", c.CannotDeclareWar(a, b)!);
        c.Advance(41);
        Assert.True(c.DeclareWar(a, b));
        Assert.True(c.AtWar(b, a));
        Assert.True(c.March(army, b.Capital));
        Assert.True(c.Opinion(b, a) < -40);
    }

    [Fact]
    public void TheBoardHoldsMostOfTheStateAndEveryoneIsAtWarWithIt()
    {
        var c = Campaign.StartTennessee();
        var board = c.Faction("nashville");
        var others = c.Factions.Where(f => f != board).ToArray();
        Assert.InRange(c.CountProvinces(board), 75, 80);
        var (egypt, reds) = (c.Faction("memphis"), c.Faction("murfreesboro"));
        Assert.All(others.Where(f => f != egypt && f != reds), f => Assert.InRange(c.CountProvinces(f), 5, 9));
        // The Communist Party holds only the road from its part of Nashville to Murfreesboro.
        Assert.Equal(["Bedford", "Rutherford", "Williamson"], c.CountiesOf(reds).Select(x => x.Province.Name).Order());
        // New Egypt holds only the old city of Memphis; the Board has the suburbs.
        Assert.Equal(1, c.CountProvinces(egypt));
        var shelby = c.CountyOf(c.Map.Find("Shelby")!);
        Assert.Equal(egypt, shelby.Zones[0].Owner);
        Assert.Equal(5, shelby.Zones.Count(z => z.Owner == board));
        Assert.All(c.Map.Provinces, p => Assert.NotNull(c.OwnerOf(p)));
        Assert.All(others, f => Assert.True(c.AtWar(board, f)));
        Assert.All(others, f => Assert.True(c.Opinion(f, board) < -40));
        Assert.DoesNotContain(others, a => others.Any(b => c.AtWar(a, b)));
        // Its garrisons sit in bases of their own.
        Assert.True(c.Armies.Count(a => a.Faction == board) > 5);
        Assert.True(c.CountyOf(c.Map.Find("Madison")!).Has(BuildingKind.Fort));
    }

    [Fact]
    public void TheOthersStartNoWarsAmongThemselvesInTheOpeningPeace()
    {
        var c = Campaign.StartTennessee();
        c.ComputerPlays = true;
        c.Advance(Rules.OpeningPeace - 2);
        var board = c.Faction("nashville");
        var main = c.Factions.Where(f => !f.IsRebel && f != board).ToArray();
        Assert.DoesNotContain(main, a => main.Any(b => c.AtWar(a, b)));
        Assert.DoesNotContain(c.Log, m => m.Text.Contains("declares war") && m.About.All(main.Contains));
    }

    [Fact]
    public void WhoeverHoldsHalfTheMapGoesForTheRest()
    {
        var c = Campaign.StartTennessee(plain: true, classic: true);
        var (a, b) = (c.Factions[1], c.Factions[2]);
        foreach (var p in c.Map.Provinces.Where(p => p != b.Capital)) c.SetOwner(p, a);
        (c.Between(a, b).Stance, c.Between(a, b).TruceUntil) = (Stance.Alliance, 0);
        c.Armies.First(x => x.Faction == a).Men[(int)UnitKind.Militia] = 900;
        c.ComputerPlays = true;
        c.Advance(8);
        Assert.Equal(Stance.War, c.Between(a, b).Stance);
        Assert.Equal("They want the whole state", c.WhyRefuse(b, a, OfferKind.Peace));
        // A big army may split, but nobody gets lost on the way.
        Assert.InRange(c.TroopsOf(a), 800, 1100);
    }

    [Fact]
    public void TheStrongerArmyWinsTakesTheCapitalAndEndsTheFaction()
    {
        var (c, a, b) = Pair();
        for (var i = 0; i < 20; i++)
        {
            c.Grant(a, new Goods(60, 0, 20));
            c.Recruit(a, a.Capital, UnitKind.Militia);
            c.Advance(2.2);
        }
        Assert.True(c.TroopsOf(a) > c.TroopsOf(b) * 1.8f);
        Assert.True(c.DeclareWar(a, b));
        Assert.True(c.March(c.Armies.First(x => x.Faction == a), b.Capital));
        c.Advance(60); // a capital takes a while
        Assert.Same(a, c.OwnerOf(b.Capital));
        Assert.True(c.TroopsOf(a) > 60);
        // The beaten army may have run off and settled somewhere; take that too and they are finished.
        foreach (var p in c.Map.Provinces.Where(p => c.OwnerOf(p) == b)) c.SetOwner(p, a);
        Assert.True(c.StateOf(b).IsOut);
        Assert.Equal(0, c.TroopsOf(b));
        Assert.Contains(c.Log, m => m.Text == $"{b.Name} has fallen");
    }

    [Fact]
    public void DiplomacyNeedsGoodwill()
    {
        var c = New();
        var (a, b) = (c.Faction("memphis"), c.Faction("knoxville"));
        Assert.False(c.Propose(a, b, OfferKind.Trade));
        Assert.True(c.SendGift(a, b));
        var income = c.IncomeOf(a);
        Assert.True(c.Propose(a, b, OfferKind.Trade));
        Assert.Equal(income.Scrap + 3, c.IncomeOf(a).Scrap, 3);
        Assert.Contains("too low", c.WhyRefuse(a, b, OfferKind.Alliance)!);
        c.DeclareWar(a, b);
        Assert.False(c.Between(a, b).Trade);
        Assert.NotNull(c.WhyRefuse(a, b, OfferKind.Peace)); // too soon
        c.Advance(90);
        Assert.True(c.Propose(a, b, OfferKind.Peace));
        Assert.NotNull(c.CannotDeclareWar(a, b)); // truce
    }

    [Fact]
    public void ComputerOffersWaitForThePlayer()
    {
        var c = New();
        c.Player = c.Faction("memphis");
        Assert.False(c.Propose(c.Faction("knoxville"), c.Player, OfferKind.Trade));
        var offer = c.Offers.Single();
        c.Answer(offer, accept: true);
        Assert.Empty(c.Offers);
        Assert.True(c.Between(c.Faction("knoxville"), c.Player).Trade);
    }

    [Fact]
    public void StarvingTroopsDesert()
    {
        var (c, f, _) = Pair();
        // Militia until the food runs out: the army outgrows what one county can feed.
        var most = 0;
        for (var day = 0; day < 120; day++)
        {
            c.Recruit(f, f.Capital, UnitKind.Militia);
            most = Math.Max(most, c.TroopsOf(f));
            c.Advance(1);
        }
        c.Advance(120);
        Assert.Contains(c.Log, m => m.Text.Contains("out of food"));
        Assert.True(c.IncomeOf(f).Food > -2f, "desertion brings the army back to what the land can feed");
    }

    [Fact]
    public void ComputerGamesAreRepeatableAndGoSomewhere()
    {
        string[] Play()
        {
            var c = New();
            c.ComputerPlays = true;
            c.Advance(150);
            foreach (var f in c.Factions) Assert.True(c.StateOf(f).Stock is { Food: >= 0, Fuel: >= 0, Scrap: >= 0 });
            Assert.True(c.Map.Provinces.Count(p => c.OwnerOf(p) is not null) > 40, "factions expand");
            return c.Digest();
        }
        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void TheDigestNoticesSmallDifferences()
    {
        var (a, b) = (New(), New());
        Assert.Equal(a.Digest(), b.Digest());
        b.SetLevy(b.Faction("memphis"), Levy.High);
        a.Advance(1);
        b.Advance(1);
        Assert.NotEqual(a.Digest(), b.Digest());
        Assert.Contains(a.Digest().Zip(b.Digest()), x => x.First.StartsWith(" people") && x.First != x.Second);
    }

    [Fact]
    public void TheSurvivorsComeFromRealCensusFigures()
    {
        var c = New();
        Assert.Equal(6_829_174, c.Map.Provinces.Sum(p => p.PeopleBefore));
        Assert.Equal("Shelby", c.Map.Provinces.MaxBy(p => c.CountyOf(p).People)!.Name);
        Assert.Equal("Pickett", c.Map.Provinces.MinBy(p => p.PeopleBefore)!.Name);
    }

    [Fact]
    public void MarketsStaySaneForALongTime()
    {
        var c = New();
        c.ComputerPlays = true;
        for (var i = 0; i < 25; i++)
        {
            c.Advance(10);
            foreach (var k in c.Map.Provinces.Select(c.CountyOf))
            {
                Assert.True(float.IsFinite(k.People) && k.People > 100, $"{k.Province.Name} has {k.People} people");
                Assert.True(float.IsFinite(k.Wealth) && k.Wealth >= 0, $"{k.Province.Name} has {k.Wealth} caps");
                Assert.InRange(k.Life, 0f, 100f);
                foreach (var g in Enum.GetValues<Good>()) Assert.InRange(k.PriceLevel(g), 0.25f, 2.6f);
            }
            foreach (var e in c.TradeRoutes) Assert.True(e.Volume <= e.Capacity + 0.01f, "no route carries more than it can");
        }
    }

    [Fact]
    public void GoodsFlowFromCheapToDearAndWarStopsThem()
    {
        var (c, f, rival) = Pair();
        var will = At(c, "Williamson");
        c.SetOwner(will, f);
        c.Advance(15);
        var route = c.TradeRoutes.Single(r => (r.A == will && r.B == f.Capital) || (r.A == f.Capital && r.B == will));
        // Williamson cannot feed itself; the city's fields can.
        var toWilliamson = route.B == will ? route.FlowOf(Good.Food) : -route.FlowOf(Good.Food);
        Assert.True(toWilliamson > 0.5f, $"food moves: {toWilliamson}");
        var hungry = c.CountyOf(will).Life;

        c.Advance(30);
        Assert.True(c.DeclareWar(rival, f));
        c.Grant(rival, new Goods(200, 0, 0));
        Assert.True(c.March(c.Armies.First(a => a.Faction == rival), will));
        for (var i = 0; i < 400 && c.Armies.First(a => a.Faction == rival).IsMarching; i++) c.Advance(0.01);
        c.Advance(1);
        Assert.True(route.Blocked);
        Assert.Equal(0f, route.Volume);
        Assert.True(hungry > 0);
    }

    [Fact]
    public void FarmsNeedHandsAndAHigherLevyTakesMoreButHurts()
    {
        var low = New();
        var high = New();
        foreach (var (c, levy) in new[] { (low, Levy.Low), (high, Levy.High) })
        {
            var f = c.Faction("chattanooga");
            c.SetLevy(f, levy);
            Assert.True(c.IncomeOf(f).Scrap > 0);
            c.Advance(30);
        }
        var (a, b) = (low.Faction("chattanooga"), high.Faction("chattanooga"));
        Assert.True(high.CensusOf(b).WealthEach < low.CensusOf(a).WealthEach);
        low.Advance(30);
        high.Advance(30);
        Assert.True(high.IncomeOf(b).Scrap > low.IncomeOf(a).Scrap * 1.5f);
        Assert.True(high.CensusOf(b).Life < low.CensusOf(a).Life - 2, $"{high.CensusOf(b).Life} against {low.CensusOf(a).Life}");

        var county = low.CountyOf(low.Map.Find("Pickett")!);
        low.SetOwner(county.Province, a);
        low.Advance(1);
        var before = county.Staffing(Livelihood.Farmer);
        Assert.True(low.Build(a, county.Province, BuildingKind.Farm));
        low.Advance(5);
        Assert.True(county.Staffing(Livelihood.Farmer) < before, "a farm in an empty county stands short of hands");
    }

    [Fact]
    public void TextsFollowTheRules()
    {
        Assert.Equal("+3 food a day", Rules.Of(BuildingKind.Farm).Effect);
        Assert.Equal("+6 fuel, +8 scrap a day", Rules.Of(SiteKind.Nuclear).Effect);
        Assert.Equal("Influence spreads 50% faster, building takes 25% less time", Rules.Of(SiteKind.Research).Effect);
        Assert.Equal("3 line squads side by side: take 17% less", Skirmish.About(Bond.Line));
        Assert.Equal("Vehicles beside the line: take 20% less", Skirmish.About(Bond.Escort));
        Assert.Contains("35% more", Skirmish.About(BattlePlan.Assault));
        Assert.Equal("40%", Rules.Percent(Rules.ShareOf(Levy.High)));
    }

    [Fact]
    public void RecruitsLeaveTheirCounty()
    {
        var (c, f, _) = Pair();
        var before = c.CountyOf(f.Capital).People;
        Assert.True(c.Recruit(f, f.Capital, UnitKind.Militia));
        Assert.Equal(before - 20, c.CountyOf(f.Capital).People, 0.5f);
    }

    [Fact]
    public void NeglectedCountiesBreakAwayAndGreedMakesItWorse()
    {
        int Lost(Levy levy)
        {
            var c = New();
            var f = c.Faction("nashville");
            foreach (var p in c.Map.Provinces) if (c.OwnerOf(p) is null) c.SetOwner(p, f);
            c.SetLevy(f, levy);
            var before = c.CountProvinces(f);
            c.Advance(200);
            return before - c.CountProvinces(f);
        }
        var (low, high) = (Lost(Levy.Low), Lost(Levy.High));
        Assert.True(low >= 0 && high > low + 5, $"{low} lost with a low levy, {high} with a high one");
    }

    private static float Everyone(Campaign c) => c.Map.Provinces.Sum(p => c.CountyOf(p).People) + c.Migrants.Sum(m => m.Count);

    [Fact]
    public void PeopleInNeedWalkToWhereLifeIsBetter()
    {
        var c = New();
        // Williamson begins with far more people than food or work.
        var will = c.CountyOf(At(c, "Williamson"));
        var before = will.People;
        var seen = new HashSet<Migrants>();
        for (var i = 0; i < 80 && seen.Count == 0; i++)
        {
            c.Advance(0.1);
            seen.UnionWith(c.Migrants.Where(m => m.From == will.Province));
        }
        var gone = seen.ToArray();
        Assert.NotEmpty(gone);
        Assert.Contains(gone, m => m.Reason is Need.Food or Need.Work);
        foreach (var m in gone)
        {
            Assert.True(m.Count >= Rules.SmallestGroup);
            Assert.NotEqual(will.Province, m.Destination);
            // Every stretch of the way is a real border.
            var at = m.Province;
            foreach (var next in m.Route) { Assert.Contains(next.Index, at.Neighbors); at = next; }
        }
        c.Advance(40);
        Assert.True(will.People < before * 0.85f, $"{will.People} of {before} left");
        Assert.True(will.UnmetOf(Livelihood.Farmer) < 0.5f);
    }

    [Fact]
    public void NobodyIsLostOnTheRoad()
    {
        var c = New();
        for (var i = 0; i < 60; i++)
        {
            var before = Everyone(c);
            c.Advance(1);
            // Births and hunger change the total by at most 0.6% a day, and armies take a few dozen.
            Assert.InRange(Everyone(c), before * 0.993f - 250, before * 1.003f);
        }
        Assert.NotEmpty(c.Migrants);
    }

    [Fact]
    public void PeopleFleeAnInvasion()
    {
        var (c, f, rival) = Pair();
        var will = At(c, "Williamson");
        c.SetOwner(will, f);
        c.Advance(45);
        Assert.True(c.DeclareWar(rival, f));
        Assert.True(c.March(c.Armies.First(a => a.Faction == rival), will));
        var fled = 0f;
        for (var i = 0; i < 12; i++)
        {
            c.Advance(0.5);
            fled = Math.Max(fled, c.Migrants.Where(m => m.From == will && m.Reason == Need.Safety).Sum(m => m.Count));
        }
        Assert.True(fled > 100, $"{fled} fled");
    }

    [Fact]
    public void ArmiesGrowFromThePeopleAroundThem()
    {
        var (c, f, _) = Pair();
        var army = c.Armies.First(a => a.Faction == f);
        var troops = army.Troops;
        Assert.Null(c.CannotSignUp(army));
        var food = c.StateOf(f).Stock.Food;
        c.Advance(3);
        Assert.True(army.Troops > troops + 8, $"{army.Troops}");
        Assert.True(army.Joined > 0);

        c.SetSignUp(army, false);
        troops = army.Troops;
        c.Advance(3);
        Assert.Equal(troops, army.Troops);

        // Without food to spare nobody is taken on, so this cannot starve an army by itself.
        c.SetSignUp(army, true);
        c.Advance(80);
        Assert.True(c.IncomeOf(f).Food > 0 && !c.StateOf(f).Starving);
        Assert.Equal("You need more food", c.CannotSignUp(army));
    }

    [Fact]
    public void SoldiersSentHomeBecomePeopleAgain()
    {
        var (c, f, _) = Pair();
        var army = c.Armies.First(a => a.Faction == f);
        var (people, troops) = (c.CountyOf(f.Capital).People, army.Troops);
        Assert.True(c.SendHome(army));
        Assert.Equal(troops - 20, army.Troops);
        Assert.Equal(people + 20, c.CountyOf(f.Capital).People, 0.5f);
        Assert.False(army.SignsUp);
    }

    [Fact]
    public void StrangersDoNotJoin()
    {
        var (c, f, _) = Pair();
        var army = c.Armies.First(a => a.Faction == f);
        Assert.True(c.March(army, At(c, "Cheatham")));
        Assert.Equal("On the march", c.CannotSignUp(army));
        while (army.IsMarching) c.Advance(0.05);
        Assert.Equal("They do not trust you", c.CannotSignUp(army));
    }
}
