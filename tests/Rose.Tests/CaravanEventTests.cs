using CaravanWars.Sim;

namespace Rose.Tests;

public class CaravanEventTests
{
    private static Campaign New(bool events = true, bool classic = false)
    {
        var c = Campaign.StartTennessee(classic: classic);
        c.Events = events;
        return c;
    }

    [Fact]
    public void EveryEventCanBeShownToEveryFaction()
    {
        var c = New();
        Assert.Equal(EventBook.All.Count, EventBook.All.Select(e => e.Id).Distinct().Count());
        foreach (var e in EventBook.All)
        {
            Assert.NotEmpty(e.Choices);
            Assert.True(e.Kind != EventKind.Story || e.Faction is not null, e.Id);
            if (e.Faction is not null) Assert.Contains(c.Factions, f => f.Id == e.Faction);
            if (e.After is not null) Assert.Contains(EventBook.All, x => x.Faction == e.Faction && x != e); // some step before it sets the flag
            foreach (var f in c.Factions.Where(f => e.Faction is null || f.Id == e.Faction))
            {
                var county = c.Map.Provinces.Select(c.CountyOf).First(x => x.Owner == f);
                var other = c.Factions.First(o => o != f);
                var h = c.Preview(f, e, county, other);
                Assert.False(string.IsNullOrWhiteSpace(h.Text), e.Id);
                Assert.Equal(e.Choices.Length, h.Choices.Count);
                Assert.All(h.Choices, ch => Assert.NotEmpty(ch.Effects));
            }
        }
    }

    [Fact]
    public void EveryEventHasAnAnswerThatCostsNothing()
    {
        // Otherwise a poor player could not close the card, and the world waits for it.
        var c = New();
        foreach (var f in c.Factions) c.Grant(f, c.StateOf(f).Stock * -1);
        foreach (var e in EventBook.All)
            foreach (var f in c.Factions.Where(f => e.Faction is null || f.Id == e.Faction))
            {
                var county = c.Map.Provinces.Select(c.CountyOf).First(x => x.Owner == f);
                Assert.Contains(c.Preview(f, e, county, c.Factions.First(o => o != f)).Choices, ch => ch.Cannot is null);
            }
    }

    [Fact]
    public void EveryStoryStepFollowsAFlagThatSomeAnswerSets()
    {
        // The flags an answer sets are not listed anywhere: find them by carrying out every answer on a fresh game.
        var set = new HashSet<string>();
        foreach (var e in EventBook.All.Where(e => e.Kind == EventKind.Story))
            for (var i = 0; i < e.Choices.Length; i++)
            {
                var c = New();
                var f = c.Faction(e.Faction!);
                c.Player = f;
                c.Fire(f, e);
                Assert.True(c.Answer(c.Pending.Single(), i) || c.Pending.Single().Choices[i].Cannot is not null, $"{e.Id} answer {i}");
                foreach (var flag in c.StateOf(f).Flags.Keys) set.Add(flag);
            }
        foreach (var e in EventBook.All.Where(e => e.After is not null)) Assert.Contains(e.After!, set);
    }

    [Fact]
    public void ThePlayersEventWaitsForAnAnswerAndTheWorldWaitsWithIt()
    {
        var c = New();
        var me = c.Faction("memphis");
        c.Player = me;
        c.ComputerPlays = true;
        Assert.True(c.Fire(me, EventBook.Get("harvest")));
        var day = c.Days;
        c.Advance(3);
        Assert.Equal(day, c.Days);
        var h = Assert.Single(c.Pending);
        Assert.Equal("A good harvest", h.Title);
        Assert.Contains("+70 food", h.Choices[0].Effects);
        var food = c.StateOf(me).Stock.Food;
        Assert.True(c.Answer(h, 0));
        Assert.Empty(c.Pending);
        Assert.Equal(food + 70, c.StateOf(me).Stock.Food, 2);
        Assert.Contains(c.Log, m => m.Text.Contains("A good harvest: Fill the stores"));
        c.Advance(1);
        Assert.True(c.Days > day);
    }

    [Fact]
    public void AnAnswerThatCannotBePaidForCannotBePicked()
    {
        var c = New();
        var me = c.Faction("memphis");
        c.Player = me;
        c.Grant(me, c.StateOf(me).Stock * -1);
        var county = c.CountyOf(me.Capital);
        c.Fire(me, EventBook.Get("doctor"), county);
        var h = c.Pending.Single();
        Assert.Equal("Needs 25 food", h.Choices[0].Cannot);
        Assert.False(c.Answer(h, 0));
        Assert.True(c.Answer(h, 2));
    }

    [Fact]
    public void MoodFromAnEventShowsAndFades()
    {
        var c = New();
        var me = c.Faction("memphis");
        c.Player = me;
        var county = c.CountyOf(me.Capital);
        c.Fire(me, EventBook.Get("wedding"), county);
        c.Grant(me, new Goods(100, 0, 0));
        c.Answer(c.Pending.Single(), 0);
        c.Events = false;
        var culture = c.MainCultureOf(county);
        Assert.Contains(c.FeelingsOf(county, culture), f => f.Why == "A wedding to remember" && f.Points > 9);
        c.Advance(60);
        Assert.InRange(county.Lately, 0.5f, 3f);
    }

    [Fact]
    public void TheBoardsStoryGoesOnStepByStep()
    {
        var c = New(classic: true); // nobody at war, so no battles wait for the player
        c.StateOf(c.Faction("nashville")).NextEvent = 1000; // and no other events in the way
        var board = c.Faction("nashville");
        c.Player = board;
        c.Advance(25);
        var first = Assert.Single(c.Pending);
        Assert.Equal("board-signal", first.Def.Id);
        c.Answer(first, 0);
        c.Advance(30);
        Assert.DoesNotContain(c.Pending, h => h.Def.Id == "board-convoy");
        c.Advance(10);
        while (c.Pending.FirstOrDefault(h => h.Def.Id != "board-convoy") is { } other) c.Answer(other, other.Choices.Select((x, i) => (x, i)).First(x => x.x.Cannot is null).i);
        Assert.Contains(c.Pending, h => h.Def.Id == "board-convoy");
    }

    [Fact]
    public void ComputerFactionsHaveEventsAndAnswerThemTheSameWayEveryTime()
    {
        string[] Play(out int events)
        {
            var c = New();
            c.ComputerPlays = true;
            c.Advance(240);
            events = c.Factions.Sum(f => c.StateOf(f).Flags.Count) + c.Log.Count(m => m.Text.Contains(": "));
            return c.Digest();
        }
        var one = Play(out var count);
        Assert.True(count > 10, $"only {count}");
        Assert.Equal(one, Play(out _));
    }

    [Fact]
    public void TheOthersAreOfferedAnAllianceAgainstTheBoard()
    {
        var c = New();
        var (egypt, party) = (c.Faction("memphis"), c.Faction("murfreesboro"));
        c.Player = egypt;
        Assert.True(c.Fire(egypt, EventBook.Get("coalition"), null, party));
        var h = c.Pending.Single();
        Assert.Contains("Board of Security", h.Text);
        Assert.True(c.Answer(h, 0));
        Assert.Equal(Stance.Alliance, c.Between(egypt, party).Stance);
    }

    [Fact]
    public void EventsAreOffUnlessAskedFor()
    {
        var c = New(events: false);
        c.ComputerPlays = true;
        c.Advance(120);
        Assert.All(c.Factions, f => Assert.Empty(c.StateOf(f).Flags));
        Assert.Empty(c.Pending);
    }
}
