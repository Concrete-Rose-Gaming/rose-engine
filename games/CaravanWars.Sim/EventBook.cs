namespace CaravanWars.Sim;

/// <summary>
/// Every event in the game. Each is an <see cref="EventDef"/>: when it can happen, where, its text, and its answers.
/// An answer's effects are written once, as calls on the <see cref="EventContext"/> (Pay, Gain, Mood, Troops...): the
/// card lists them from the same code that carries them out, so the two cannot disagree.
/// Computer factions pick answers by their <see cref="EventChoice.Ai"/> weights.
/// </summary>
public static partial class EventBook
{
    public static IReadOnlyList<EventDef> All { get; } = [.. Choices(), .. Luck(), .. Politics(), .. Stories()];

    public static EventDef Get(string id) => All.First(e => e.Id == id);

    // ---- Small helpers for writing events ----

    private static Goods Food(float n) => new(n, 0, 0);
    private static Goods Fuel(float n) => new(0, n, 0);
    private static Goods Scrap(float n) => new(0, 0, n);
    private static UnitKind Line(EventContext e) => e.Faction.Doctrine.Roster[0];
    private static UnitKind Locals(EventContext e) => e.Faction.Doctrine.Volunteer;
    private static bool Poor(EventContext e) => e.Stock.Food < 40;
    private static bool Rich(EventContext e) => e.Stock.Food > 200 && e.Stock.Scrap > 150;
    private static Faction? Board(EventContext e) => e.Campaign.Factions.FirstOrDefault(f => f.Id == "nashville" && !e.Campaign.StateOf(f).IsOut);
    private static IEnumerable<County> Border(EventContext e) => e.Mine.Where(c => c.Province.Neighbors.Any(n => e.Campaign.CountyOf(e.Campaign.Map.Provinces[n]).Owner != e.Faction));
    private static IEnumerable<County> Towns(EventContext e) => e.Mine.Where(c => c.People > 4000);
    private static IEnumerable<County> WithSite(EventContext e, SiteKind kind) => e.Mine.Where(c => e.Campaign.Infrastructure.SitesIn(c.Province).Any(s => s.Kind == kind));

    // ---- Things that turn up and need an answer ----

    private static IEnumerable<EventDef> Choices()
    {
        yield return new EventDef
        {
            Id = "refugees", Kind = EventKind.Choice, Title = "Refugees at the border",
            Where = Border,
            Text = e => $"A column of families has walked into {e.Place} County: farmers burned out by the fighting, a few with mules, most with nothing. They ask for land and a roof. The people of {e.Place} are watching to see what you do.",
            Choices =
            [
                new("Take them in", e => e.Pay(Food(30)).Newcomers(900).Mood(4, "Took in the homeless")) { Ai = e => Poor(e) ? 0.2f : 2 },
                new("Put them to work on the walls", e => e.Pay(Food(15)).Newcomers(600).Watch(1.3f).Mood(-2, "Refugees worked like convicts")) { Ai = e => e.AtWar ? 2 : 1 },
                new("Send them on", e => e.Mood(-4, "Turned families away").Reputation(-3)) { Ai = e => Poor(e) ? 3 : 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "raiders", Kind = EventKind.Choice, Title = "Raiders on the road",
            Where = e => e.Mine.Where(c => c.Province != e.StateOf.Capital),
            Text = e => $"A band of raiders, forty guns on motorbikes and a school bus, has been stopping trucks outside {e.Place}. Their leader sends word: pay the road toll for the season, and nobody gets hurt.",
            Choices =
            [
                new("Pay them off", e => e.Pay(new(20, 10, 20)).Mood(-2, "Paid raiders to go away")) { Ai = e => Rich(e) ? 1.5f : 0.3f },
                new("Send soldiers after them", e => e.Chance(0.65f, "they scatter, leaving their loot", x => x.Gain(Scrap(40)).Mood(5, "Ran the raiders off"), "an ambush; soldiers lost", x => x.LoseTroops(0.04f, "fall in an ambush").Mood(-3, "Lost soldiers to raiders"))) { Ai = e => e.Soldiers > 150 ? 2 : 0.5f },
                new("Hire them", e => e.Pay(Scrap(30)).Troops(UnitKind.Militia, 40).Anger(6)) { Ai = e => e.AtWar ? 1.5f : 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "cache", Kind = EventKind.Choice, Title = "A cache under the courthouse",
            Where = e => e.Mine,
            Text = e => $"Workers clearing rubble in {e.Place} broke into a sealed basement: cases of tools, copper wire, canned food and a generator still in its crate, put away by someone who never came back for it.",
            Choices =
            [
                new("Haul it to the capital", e => e.Gain(new(25, 10, 60))) { Ai = _ => 2 },
                new("Leave it to the town", e => e.Gain(Scrap(15)).Mood(8, "Kept what they found")) { Ai = e => e.County?.Happiness < 40 ? 3 : 1 },
                new("Trade it downriver", e => e.Gain(new(70, 0, 0))) { Ai = e => Poor(e) ? 3 : 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "doctor", Kind = EventKind.Choice, Title = "A doctor with a wagon",
            Where = e => e.Mine.Where(c => c.People > 1500),
            Text = e => $"A woman who says she was a surgeon before the war has rolled into {e.Place} with a wagon of medicine boiled from roots and salvaged pills. She will stay if someone feeds her and her apprentices.",
            Choices =
            [
                new("Keep her on", e => e.Pay(Food(25)).Mood(7, "A doctor in town").People(0.02f)) { Ai = e => Poor(e) ? 0.3f : 2 },
                new("Send her to the army", e => e.Pay(Food(15)).Grief(-3).Note("Wounded soldiers recover")) { Ai = e => e.AtWar ? 2 : 0.3f },
                new("Thank her and let her go", e => e.Note("Nothing changes")) { Ai = e => Poor(e) ? 2 : 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "smugglers", Kind = EventKind.Choice, Title = "Smugglers on the river",
            Where = e => e.Mine.Where(c => c.Province.Terrain is Terrain.RiverValley or Terrain.Bottomland),
            Text = e => $"Flatboats slip past {e.Place} at night, loaded with fuel and medicine for whoever pays most. The boatmen are local, and half the town is in on it.",
            Choices =
            [
                new("Tax them", e => e.Gain(Fuel(25)).Mood(-2, "The river tolls")) { Ai = _ => 2 },
                new("Break them up", e => e.Watch(1.2f).Mood(-6, "The boats were burned").Gain(Fuel(10))) { Ai = e => e.Faction.Doctrine.Watch > 1 ? 2 : 0.5f },
                new("Look the other way", e => e.Mood(5, "Left the river alone").Influence(8)) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "bridge", Kind = EventKind.Choice, Title = "The bridge is going",
            Where = e => e.Mine.Where(c => c.RoadRepaired),
            Text = e => $"The engineers in {e.Place} say the interstate bridge has a crack you can put a hand through. It will hold a while longer, or it will not.",
            Choices =
            [
                new("Shore it up now", e => e.Pay(Scrap(40))) { Ai = e => e.Stock.Scrap > 80 ? 3 : 0.2f },
                new("Let it ride", e => e.Chance(0.5f, "it holds", x => x.Note("It holds, this time"), "it falls into the river", x => x.Road(false).Mood(-3, "The bridge came down"))) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "veteran", Kind = EventKind.Choice, Title = "An old sergeant",
            When = e => e.AtWar,
            Text = e => $"A grey-haired drill sergeant from before the war offers to train {e.Name}'s recruits, for a house and a cut of the stores. His methods are hard, and his recruits come out harder.",
            Choices =
            [
                new("Hire him", e => e.Pay(new(20, 0, 20)).Troops(Line(e), 20)) { Ai = _ => 2 },
                new("Make him an officer", e => e.Pay(Food(10)).Troops(Locals(e), 40).Mood(-2, "Harsh drill")) { Ai = _ => 1 },
                new("No thank you", e => e.Note("He walks on to the next town")) { Ai = e => Poor(e) ? 2 : 0.2f },
            ],
        };
        yield return new EventDef
        {
            Id = "preacher", Kind = EventKind.Choice, Title = "A preacher draws crowds",
            Where = Towns,
            Text = e => $"A travelling preacher fills the square in {e.Place} every night. He says the war was a judgement and the rulers are next. The crowds grow.",
            Choices =
            [
                new("Let him speak", e => e.Mood(3, "Free to listen").Anger(8)) { Ai = e => e.Is("chattanooga") ? 3 : 1 },
                new("Run him out of town", e => e.Mood(-4, "The preacher was run off").Anger(-6)) { Ai = e => e.Faction.Doctrine.Watch > 1 ? 2 : 1 },
                new("Give him a church, and a salary", e => e.Pay(Food(20)).Mood(6, "A church of their own").Influence(10)) { Ai = e => Rich(e) ? 2 : 0.4f },
            ],
        };
        yield return new EventDef
        {
            Id = "wedding", Kind = EventKind.Choice, Title = "A wedding between two families",
            Where = e => e.Mine,
            Text = e => $"The two biggest families in {e.Place}, who have feuded since the war, are marrying their children to each other. They would be honoured if {e.Name} sent someone, and something.",
            Choices =
            [
                new("Send a feast", e => e.Pay(Food(25)).Mood(10, "A wedding to remember")) { Ai = e => Poor(e) ? 0.3f : 2 },
                new("Send a letter", e => e.Mood(2, "Remembered by the rulers")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "deserters", Kind = EventKind.Choice, Title = "Deserters in the hills",
            When = e => e.AtWar,
            With = e => e.Campaign.Factions.Where(o => !o.IsRebel && e.Campaign.AtWar(e.Faction, o)),
            Text = e => $"Thirty soldiers who walked away from {e.Rival} have turned up in the hills, armed and hungry. They will fight for whoever feeds them.",
            Choices =
            [
                new("Take them on", e => e.Pay(Food(20)).Troops(UnitKind.Militia, 30)) { Ai = _ => 2 },
                new("Hand them back for a reward", e => e.Opinion(e.Other, 10).Gain(Scrap(20))) { Ai = _ => 0.5f },
                new("Leave them be", e => e.Note("They drift off")) { Ai = _ => 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "envoy-gifts", Kind = EventKind.Choice, Title = "A rival's gift",
            With = e => e.Campaign.Factions.Where(o => !o.IsRebel && !e.Campaign.AtWar(e.Faction, o)),
            Text = e => $"Envoys from {e.Rival} arrive with a truck of grain and a request: let their traders use your roads without the usual tolls.",
            Choices =
            [
                new("Accept", e => e.Gain(Food(40)).Opinion(e.Other, 12).Trade(e.Other)) { Ai = _ => 2 },
                new("Take the grain, refuse the deal", e => e.Gain(Food(40)).Opinion(e.Other, -10)) { Ai = e => e.Campaign.Opinion(e.Faction, e.Other!) < 0 ? 2 : 0.3f },
                new("Send them home", e => e.Opinion(e.Other, -4)) { Ai = _ => 0.2f },
            ],
        };
        yield return new EventDef
        {
            Id = "scavengers", Kind = EventKind.Choice, Title = "Scavengers found a depot",
            Where = e => e.Mine.Where(c => e.Campaign.Infrastructure.InterstatesIn(c.Province).Count > 0),
            Text = e => $"Scavengers working the interstate near {e.Place} found a National Guard depot under a collapsed overpass. They want a finder's share before they say where.",
            Choices =
            [
                new("Pay their share", e => e.Pay(Food(20)).Gain(new(0, 40, 50))) { Ai = _ => 2 },
                new("Arrest them and dig", e => e.Chance(0.5f, "you find it", x => x.Gain(new(0, 40, 50)).Mood(-3, "Scavengers were jailed"), "you find nothing but bad blood", x => x.Mood(-5, "Scavengers were jailed"))) { Ai = e => e.Faction.Doctrine.Watch > 1 ? 1.5f : 0.5f },
            ],
        };
    }

    // ---- Disasters and windfalls ----

    private static IEnumerable<EventDef> Luck()
    {
        yield return new EventDef
        {
            Id = "ash-storm", Kind = EventKind.Disaster, Title = "A black storm", Weight = 0.7f,
            Where = e => e.Mine,
            Text = e => $"A storm came over {e.Place} the colour of a bruise, carrying grit and the dust of the old cities. Geiger counters chattered for a day. The sick are filling the church halls.",
            Choices =
            [
                new("Open the stores for them", e => e.Pay(Food(20)).People(-0.01f).Mood(2, "Cared for after the storm")) { Ai = e => Poor(e) ? 0.3f : 2 },
                new("They will manage", e => e.People(-0.03f).Mood(-6, "Left alone after the storm")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "flood", Kind = EventKind.Disaster, Title = "The river rises", Weight = 0.8f,
            Where = e => e.Mine.Where(c => c.Province.Terrain is Terrain.RiverValley or Terrain.Bottomland).Concat(WithSite(e, SiteKind.Dam)),
            Text = e => $"Weeks of rain, and nobody has kept the levees since the war. The water is in the streets of {e.Place}, and the fields under it will not be planted this year.",
            Choices =
            [
                new("Sandbag the town", e => e.Pay(Scrap(25)).Gain(Food(-20))) { Ai = e => e.Stock.Scrap > 60 ? 2 : 0.2f },
                new("Save what we can", e => e.Gain(Food(-50)).People(-0.01f).Mood(-4, "The flood")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "fever", Kind = EventKind.Disaster, Title = "Fever", Weight = 0.7f,
            Where = Towns,
            Text = e => $"A fever is going round {e.Place}: high temperatures, then a cough that does not stop. It spreads fastest in the markets.",
            Choices =
            [
                new("Close the markets", e => e.People(-0.01f).Mood(-3, "The markets were closed").Gain(Scrap(-15))) { Ai = _ => 2 },
                new("Keep things open", e => e.People(-0.04f).Grief(4)) { Ai = e => Poor(e) ? 2 : 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "tornado", Kind = EventKind.Disaster, Title = "Tornado", Weight = 0.6f,
            Where = e => e.Mine.Where(c => c.Buildings.Count > 0),
            Text = e => $"The siren on the water tower in {e.Place} still works, which is why most people got to the cellars in time. Not everything else did.",
            Choices = [new("Rebuild", e => e.Ruin().People(-0.005f).Mood(-3, "The tornado"))],
        };
        yield return new EventDef
        {
            Id = "blight", Kind = EventKind.Disaster, Title = "Blight in the fields", Weight = 0.6f,
            When = e => e.Stock.Food > 60,
            Text = e => $"The corn has come up black across {e.Name}'s farmland. The seed was bad, or the soil is, and nobody knows which.",
            Choices =
            [
                new("Ration the stores", e => e.Gain(Food(-40)).Mood(-3, "Rationing")) { Ai = _ => 1 },
                new("Buy seed from traders", e => e.Pay(new(0, 20, 30)).Gain(Food(-15))) { Ai = e => e.Stock.Scrap > 80 ? 2 : 0.2f },
            ],
        };
        // ---- Commanders and bands ----
        yield return new EventDef
        {
            Id = "commander-breaks", Kind = EventKind.Politics, Title = "An officer has had enough", Weight = 0,
            When = e => e.Breaking is not null,
            Text = e => e.Breaking is not { } c ? "One of your officers has had enough." : $"{c.Title}{(c.Leads is { } a ? $", who leads {a.Name}," : "")} has had enough. " + c.Personality switch
            {
                Personality.Ambitious => "They want a command worth having, and the credit that goes with it.",
                Personality.Honorable => "They say the soldiers have been let down, and they will not lie to them about it.",
                Personality.Ruthless => "They say you are soft, and that they could do better.",
                _ when c.Care > 60 => "Too many of their soldiers have died for too little.",
                _ => "The rations are short, the pay is late, and they are tired of both.",
            } + (c.Ambition >= Rules.WarlordAmbition && c.Leads is not null ? " Their soldiers are theirs before they are yours." : ""),
            Choices =
            [
                new("Pay what they ask", e => e.Pay(new(30, 0, 40)).Appease(45)) { Ai = e => e.Stock.Scrap > 80 ? 2 : 0.3f },
                new("Praise them before the troops", e => e.Appease(e.Breaking is { Ambition: > 60 } ? 12 : 30)) { Ai = _ => 1 },
                new("Let them go", e => e.LetGo()) { Ai = e => e.Breaking is { Leads: null } ? 1.5f : 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "clan-offers", Kind = EventKind.Choice, Title = "A clan offers its fighters", Weight = 0.7f,
            When = e => e.AtWar,
            Where = e => e.Mine.Where(c => c.Province != e.StateOf.Capital),
            Text = e => $"Men and women from the hollows around {e.Place} came down under their own flag. They have heard who {e.Name} is fighting, and they have their own scores to settle. They will fight beside you, under their own chief, for as long as it suits them.",
            Choices =
            [
                new("Welcome them", e => e.Band(60)) { Ai = _ => 2 },
                new("Feast them first", e => e.Pay(new(30, 0, 0)).Band(60, 20)) { Ai = e => e.Stock.Food > 120 ? 1 : 0.2f },
                new("Send them home", e => e.Note("They go back up the hollow")) { Ai = _ => 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "harvest", Kind = EventKind.Windfall, Title = "A good harvest",
            Text = e => $"For once the weather held. The granaries of {e.Name} are full and there are pigs to spare.",
            Choices =
            [
                new("Fill the stores", e => e.Gain(Food(70))) { Ai = _ => 2 },
                new("Hold a harvest festival", e => e.Gain(Food(30)).Mood(6, "The harvest festival")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "settlers", Kind = EventKind.Windfall, Title = "Settlers from out of state",
            Where = e => e.Mine.Where(c => c.Province != e.StateOf.Capital),
            Text = e => $"A convoy of families from Kentucky has come south, fleeing something they will not talk about. They want to settle near {e.Place}.",
            Choices =
            [
                new("Welcome them", e => e.Newcomers(1200).Mood(2, "New neighbours")) { Ai = _ => 2 },
                new("Only the useful ones", e => e.Newcomers(500).Gain(Scrap(20))) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "tanker", Kind = EventKind.Windfall, Title = "A tanker on a siding",
            Where = e => e.Mine,
            Text = e => $"Kids playing on the old rail spur outside {e.Place} found a tanker car, sealed, with diesel still in it.",
            Choices = [new("Drain it", e => e.Gain(Fuel(60)))],
        };
        yield return new EventDef
        {
            Id = "radio-call", Kind = EventKind.Windfall, Title = "A voice on the radio",
            When = e => e.Mine.Any(c => c.Has(BuildingKind.RadioTower)),
            Text = e => $"The radio tower of {e.Name} picked up a ham operator in Georgia who trades news for news: who is fighting whom, what grows, where the roads are open.",
            Choices =
            [
                new("Trade news", e => e.Gain(Scrap(20)).Reputation(3)) { Ai = _ => 1 },
                new("Broadcast our side of it", e => e.Mood(4, "Proud of the broadcasts")) { Ai = _ => 1 },
            ],
        };
    }

    // ---- Politics: officers, parties, rivals, deals ----

    private static IEnumerable<EventDef> Politics()
    {
        // Everyone against the Board: whoever fights it is offered a hand by another who does.
        yield return new EventDef
        {
            Id = "coalition", Kind = EventKind.Politics, Title = "Against the Board", Weight = 2.5f,
            When = e => !e.Is("nashville") && Board(e) is { } b && e.Campaign.AtWar(e.Faction, b),
            With = e => e.Campaign.Factions.Where(o => o != e.Faction && !o.IsRebel && o.Id != "nashville" && Board(e) is { } b && e.Campaign.AtWar(o, b) && e.Campaign.Between(e.Faction, o).Stance == Stance.Peace),
            Text = e => $"{e.Rival} sends a delegation: the Board of Security is too strong for any of us alone. They propose an alliance until Nashville falls, whatever we think of each other.",
            Choices =
            [
                new("Join them", e => e.Alliance(e.Other).Opinion(e.Other, 10)) { Ai = _ => 3 },
                new("Trade, but no alliance", e => e.Trade(e.Other).Opinion(e.Other, 3)) { Ai = _ => 1 },
                new("We fight our own war", e => e.Opinion(e.Other, -8)) { Ai = _ => 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "peace-party", Kind = EventKind.Politics, Title = "A peace party",
            When = e => e.AtWar && e.StateOf.Grief > 6,
            With = e => e.Campaign.Factions.Where(o => !o.IsRebel && e.Campaign.AtWar(e.Faction, o)),
            Text = e => $"Mothers of the dead marched on the capital today, carrying photographs. Their leaders want talks with {e.Rival}, and half the council agrees with them.",
            Choices =
            [
                new("Send word to the enemy", e => e.Peace(e.Other).Mood(6, "The war is over")) { Ai = e => e.Campaign.PowerOf(e.Faction) < e.Campaign.PowerOf(e.Other!) ? 2 : 0.5f },
                new("Promise them a memorial", e => e.Pay(Scrap(30)).Grief(-5)) { Ai = _ => 1 },
                new("Disperse the march", e => e.Mood(-7, "The march was broken up").Grief(2)) { Ai = _ => 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "self-rule-demand", Kind = EventKind.Politics, Title = "A county asks to rule itself",
            Where = e => e.Mine.Where(c => c.Anger > 30 && c.Province != e.StateOf.Capital && !c.SelfRule),
            Text = e => $"The town meeting in {e.Place} has voted: they want their own sheriff, their own courts, and half the taxes they send you. They are not asking twice.",
            Choices =
            [
                new("Let them", e => e.SelfRule().Anger(-30)) { Ai = e => e.AtWar ? 2 : 1 },
                new("Send soldiers to keep order", e => e.Watch(1.5f).Anger(15).Mood(-5, "Soldiers in the streets")) { Ai = e => e.Faction.Doctrine.Watch > 1 ? 2 : 0.7f },
                new("Buy them off", e => e.Pay(new(30, 0, 30)).Anger(-20)) { Ai = e => Rich(e) ? 2 : 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "general", Kind = EventKind.Politics, Title = "An ambitious general", Weight = 0.8f,
            When = e => e.Soldiers > 300 && e.Happiness < 50,
            Text = e => $"The most popular of {e.Name}'s commanders has started giving speeches. The soldiers cheer him louder than the council. He has not said what he wants, yet.",
            Choices =
            [
                new("Give him a bigger command", e => e.Troops(Line(e), 20).Mood(-3, "The army has a voice now")) { Ai = _ => 1 },
                new("Retire him with honours", e => e.Pay(Scrap(30)).LoseTroops(0.03f, "follow him home")) { Ai = _ => 1.5f },
                new("Arrest him", e => e.Chance(0.6f, "it goes quietly", x => x.Mood(-2, "The general was arrested"), "his men mutiny", x => x.LoseTroops(0.12f, "mutiny and walk away").Grief(3))) { Ai = _ => 0.6f },
            ],
        };
        yield return new EventDef
        {
            Id = "strike", Kind = EventKind.Politics, Title = "The workshops stop",
            Where = e => e.Mine.Where(c => c.Has(BuildingKind.Workshop) || c.Has(BuildingKind.Scrapyard)),
            Text = e => $"The workers of {e.Place} have walked out. They want two days' rest a week and a share of what they salvage.",
            Choices =
            [
                new("Give them what they ask", e => e.Gain(Scrap(-20)).Mood(7, "The strike was won")) { Ai = e => e.Is("murfreesboro") ? 4 : 1 },
                new("Wait them out", e => e.Gain(Scrap(-40)).Anger(10)) { Ai = _ => 1 },
                new("Break the strike", e => e.Mood(-8, "The strike was broken").Anger(12)) { Ai = e => e.Is("murfreesboro") ? 0 : 0.6f },
            ],
        };
        yield return new EventDef
        {
            Id = "turncoat", Kind = EventKind.Politics, Title = "A turncoat county", Weight = 1.2f,
            When = e => e.AtWar,
            Where = e => e.Neighbours.Where(c => c.Owner is { } o && !o.IsRebel && e.Campaign.AtWar(e.Faction, o) && !e.Campaign.Factions.Any(f => e.Campaign.StateOf(f).Capital == c.Province) && c.Happiness < 45),
            Text = e => $"Leaders in {e.Place}, unhappy with {e.County?.Owner?.Name}, send a messenger at night: help us, and we will open the gates when your soldiers come.",
            Choices =
            [
                new("Send them guns", e => e.Pay(new(0, 10, 30)).Influence(30).Anger(25)) { Ai = _ => 2 },
                new("Send them food", e => e.Pay(Food(30)).Influence(20)) { Ai = _ => 1 },
                new("Too risky", e => e.Note("The messenger goes home")) { Ai = e => Poor(e) ? 2 : 0.3f },
            ],
        };
        yield return new EventDef
        {
            Id = "officers-grumble", Kind = EventKind.Politics, Title = "The officers grumble", Faction = "nashville",
            When = e => e.Counties < 45,
            Text = e => "The colonels say the Board has lost half the state through politicians' meddling. They want the council dissolved and a military government until order is restored.",
            Choices =
            [
                new("Give them the government", e => e.Troops(UnitKind.Regulars, 40).Mood(-8, "Martial law")) { Ai = e => e.Counties < 25 ? 3 : 1 },
                new("Hold elections instead", e => e.Mood(8, "Elections").LoseTroops(0.05f, "resign their commissions")) { Ai = _ => 1 },
                new("Promote the loudest, quietly", e => e.Pay(new(20, 10, 20))) { Ai = e => Rich(e) ? 2 : 0.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "uprising-plot", Kind = EventKind.Politics, Title = "A plot uncovered",
            Where = e => e.Mine.Where(c => c.Anger > 45 && c.Province != e.StateOf.Capital),
            Text = e => $"The watch in {e.Place} found rifles under a church floor and a list of names. The plotters meant to rise within the month.",
            Choices =
            [
                new("Hang the leaders", e => e.Anger(-25).Mood(-10, "The hangings").Reputation(-2)) { Ai = e => e.Faction.Doctrine.Watch > 1 ? 2 : 0.6f },
                new("Hear their grievances", e => e.Pay(Food(20)).Anger(-15).Mood(5, "They were heard")) { Ai = _ => 1.5f },
                new("Let it come", e => e.Uprising()) { Ai = _ => 0.05f },
            ],
        };
    }
}
