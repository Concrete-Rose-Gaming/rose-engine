namespace CaravanWars.Sim;

/// <summary>
/// Each faction's own story: a few steps that come in order, weeks apart. A step is due <see cref="EventDef.Delay"/>
/// days after the flag of the one before (<see cref="EventDef.After"/>), and every answer sets the flag the next
/// step looks for, sometimes a different one, so the story can branch.
/// </summary>
public static partial class EventBook
{
    /// <summary>The faction with this id, if it is still in the game.</summary>
    private static Faction? Them(EventContext e, string id) => e.Campaign.Factions.FirstOrDefault(f => f.Id == id && !e.Campaign.StateOf(f).IsOut);

    /// <summary>Whether this faction can offer the Board a truce: at war with it, and not the player.</summary>
    private static bool Offers(EventContext e, string id) => Them(e, id) is { } f && e.Campaign.AtWar(e.Faction, f) && f != e.Campaign.Player;

    private static IEnumerable<Faction> Still(EventContext e) => new[] { "memphis", "chattanooga" }.Where(id => Offers(e, id)).Select(id => Them(e, id)!);

    /// <summary>
    /// What New Egypt held before the Board took it: the suburbs of Memphis and the counties around it. Peace with
    /// the Board gives them back.
    /// </summary>
    internal static readonly string[] EgyptsOldLand = ["Tipton", "Fayette", "Lauderdale", "Haywood", "Hardeman", "Crockett"];

    private static IEnumerable<EventDef> Stories()
    {
        // ---- The Board of Security: three chances at peace in the first days ----
        // New Egypt and the Church each offer a truce, and men for the Board's other fronts, if it will leave them be.
        // The soldiers call any deal with rebels a betrayal, and fight with broken morale while it holds, so the Board
        // seldom takes one.
        // Whatever it answers, a last offer comes later for whichever of them it is still at war with. Never on the
        // player's behalf: if the player is New Egypt or the Church, its offer does not come.
        yield return new EventDef
        {
            Id = "board-pyramid", Kind = EventKind.Story, Faction = "nashville", Title = "An envoy from the Pyramid", Delay = 2,
            When = e => Offers(e, "memphis"),
            Text = e => "A riverboat flying New Egypt's flag ties up at the Nashville wharf. The Council's envoy is plain: Memphis has no wish to die on the Board's guns. Give back what the Board took, the suburbs of Memphis and the counties from Tipton to Hardeman, and New Egypt will send men up the river to fight wherever else the Board has to.",
            Choices =
            [
                new("Accept the truce", e => e.Cede(Them(e, "memphis"), EgyptsOldLand).Truce(Them(e, "memphis"), Rules.OfferedTruce).Troops(UnitKind.Regulars, 40).Opinion(Them(e, "memphis"), 30).Shaken(Rules.OfferedTruce)) { Ai = _ => 0.35f },
                new("No deals with rebels", e => e.Mood(2, "The Board bows to no one").Opinion(Them(e, "memphis"), -10)) { Ai = _ => 2 },
            ],
        };
        yield return new EventDef
        {
            Id = "board-bishop", Kind = EventKind.Story, Faction = "nashville", Title = "The bishop of Chattanooga", Delay = 5,
            When = e => Offers(e, "chattanooga"),
            Text = e => "A bishop of the Revolutionary Church walks into Nashville under a white flag, two deacons at his back. The Church will not march north, he says, if the Board will not march south, and its faithful in the Board's counties will take up arms for the Board against the godless.",
            Choices =
            [
                new("Accept the truce", e => e.Truce(Them(e, "chattanooga"), Rules.OfferedTruce).Troops(UnitKind.Regulars, 40).Opinion(Them(e, "chattanooga"), 30).Shaken(Rules.OfferedTruce)) { Ai = _ => 0.35f },
                new("Send him back", e => e.Mood(2, "The Board bows to no one").Opinion(Them(e, "chattanooga"), -10)) { Ai = _ => 2 },
            ],
        };
        yield return new EventDef
        {
            Id = "board-last-offer", Kind = EventKind.Story, Faction = "nashville", Title = "The offer stands", Delay = 20,
            When = e => Offers(e, "memphis") || Offers(e, "chattanooga"),
            Text = e => $"Word comes again from {string.Join(" and ", Still(e).Select(f => f.Name))}: the offer of a truce stands, for now{(Offers(e, "memphis") ? ", if Memphis gets back its suburbs and the counties around it" : "")}. The garrisons are thin and the winter is long. It will not be made a third time.",
            Choices =
            [
                new("Make peace", e =>
                {
                    var them = Still(e).ToArray(); // before the truces change who that is
                    if (them.FirstOrDefault(f => f.Id == "memphis") is { } egypt) e.Cede(egypt, EgyptsOldLand);
                    foreach (var f in them) e.Truce(f, Rules.OfferedTruce).Opinion(f, 20);
                    e.Troops(UnitKind.Regulars, 30 * them.Length).Shaken(Rules.OfferedTruce);
                }) { Ai = _ => 0.35f },
                new("Let them wait", e => e.Mood(2, "The Board bows to no one")) { Ai = _ => 2 },
            ],
        };

        // ---- The Board of Security: the last orders ----
        yield return new EventDef
        {
            Id = "board-signal", Kind = EventKind.Story, Faction = "nashville", Title = "A signal from the east", Delay = 20,
            Text = _ => "The signals officer at Fort Campbell swears it: a coded transmission on an old federal band, repeating every six hours. It uses authentication the Board has not heard since the war. Someone out there still calls themselves the United States.",
            Choices =
            [
                new("Answer it", e => e.Flag("board-answered").Note("Whoever it is will know where Nashville stands")) { Ai = _ => 2 },
                new("Stay silent", e => e.Flag("board-silent").Mood(2, "The Board keeps its own counsel")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "board-convoy", Kind = EventKind.Story, Faction = "nashville", Title = "The convoy", After = "board-answered", Delay = 35,
            Text = _ => "They answered back. Twelve trucks are coming through Kentucky with fuel, ammunition and medicine, \"for the restoration of federal authority in Tennessee\". They will need an escort through Montgomery County, and they will want something in return.",
            Choices =
            [
                new("Escort it in", e => e.Gain(new(60, 80, 60)).Troops(UnitKind.Regulars, 40).Flag("board-federal")) { Ai = _ => 3 },
                new("Take the cargo, keep our freedom", e => e.Gain(new(60, 80, 60)).Flag("board-alone").Reputation(-2)) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "board-orders", Kind = EventKind.Story, Faction = "nashville", Title = "Orders from Washington", After = "board-federal", Delay = 40,
            Text = _ => "The new orders are blunt: hold Nashville at all costs, put every county under martial law, and treat the other factions as insurgents. More convoys will follow if the Board obeys.",
            Choices =
            [
                new("Obey", e => e.Gain(new(40, 60, 40)).Troops(UnitKind.Regulars, 40).Mood(-6, "Martial law").Flag("board-obeyed")) { Ai = _ => 2 },
                new("Declare the Board independent", e => e.Mood(10, "Tennessee for Tennesseans").Reputation(8).Flag("board-independent")) { Ai = e => e.Happiness < 40 ? 3 : 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "board-quiet", Kind = EventKind.Story, Faction = "nashville", Title = "The signal stops", After = "board-silent", Delay = 50,
            Text = _ => "The transmission stopped as suddenly as it began. Some officers say the Board threw away its last friends. Others say it was never friends that were calling.",
            Choices =
            [
                new("We stand on our own", e => e.Mood(5, "We stand on our own").Flag("board-independent")),
            ],
        };

        // ---- New Egypt: the river kingdom ----
        yield return new EventDef
        {
            Id = "egypt-barges", Kind = EventKind.Story, Faction = "memphis", Title = "Barges from Arkansas", Delay = 25,
            Text = _ => "Boatmen from the Arkansas side tie up under the Hernando de Soto bridge with rice, salt and cotton. They want a trading wharf of their own in Memphis, and a promise that New Egypt will keep the river open.",
            Choices =
            [
                new("Build them a wharf", e => e.Pay(Scrap(40)).Gain(Food(30)).Flag("egypt-river")) { Ai = _ => 3 },
                new("Trade, but on our terms", e => e.Gain(Food(20)).Flag("egypt-closed")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "egypt-council", Kind = EventKind.Story, Faction = "memphis", Title = "The Council at the Pyramid", After = "egypt-river", Delay = 40,
            Text = _ => "The river trade has made the wharf families rich and loud. At the Council, meeting under the steel of the old Pyramid, they demand seats of their own beside the neighbourhood elders.",
            Choices =
            [
                new("Seat them", e => e.Gain(new(30, 20, 20)).Mood(-3, "Merchants on the Council").Flag("egypt-merchants").Flag("egypt-council-done")) { Ai = _ => 1.5f },
                new("The neighbourhoods first", e => e.Mood(8, "The Council keeps faith").Flag("egypt-elders").Flag("egypt-council-done")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "egypt-delta", Kind = EventKind.Story, Faction = "memphis", Title = "The Delta towns", After = "egypt-council-done", Delay = 30,
            Text = _ => "Messengers from the Mississippi Delta, towns that have no one, ask to come under New Egypt's protection. Their men would serve; their fields would feed Memphis.",
            Choices = [new("Take them in", e => e.Troops(UnitKind.BlockGuard, 60).Gain(Food(40)).Mood(4, "The Delta joins us"))],
        };
        yield return new EventDef
        {
            Id = "egypt-closed-doors", Kind = EventKind.Story, Faction = "memphis", Title = "Walls along the river", After = "egypt-closed", Delay = 45,
            Text = _ => "With the river trade kept small, the city looks inward. The neighbourhood councils propose a ring of walls and watchtowers along the bluff.",
            Choices =
            [
                new("Build them", e => e.Pay(Scrap(50)).Troops(UnitKind.BluffGuard, 40).Mood(3, "Safe behind the walls")) { Ai = _ => 3 },
                new("Watchtowers only", e => e.Troops(UnitKind.BluffGuard, 15)) { Ai = _ => 1 },
            ],
        };

        // ---- The Communist Party: land and bread ----
        yield return new EventDef
        {
            Id = "party-congress", Kind = EventKind.Story, Faction = "murfreesboro", Title = "The land congress", Delay = 22,
            Text = _ => "Delegates from every farm cooperative in Rutherford County have come to the stadium at Murfreesboro. The question before them: put all the land in common, or leave each family its own fields?",
            Choices =
            [
                new("All land in common", e => e.Gain(Food(50)).Mood(-4, "The farms were collectivised").Flag("party-collective")) { Ai = _ => 2 },
                new("Families keep their fields", e => e.Mood(6, "The land stays with families").Flag("party-families")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "party-purge", Kind = EventKind.Story, Faction = "murfreesboro", Title = "Enemies within", After = "party-collective", Delay = 40,
            Text = _ => "The commissars report sabotage on the collective farms: burned barns, hidden grain. They want a list, and the authority to act on it.",
            Choices =
            [
                new("Give them the list", e => e.Gain(Food(30)).Mood(-8, "The purge").Grief(4).Flag("party-hard")) { Ai = _ => 1 },
                new("Investigate first", e => e.Pay(Food(15)).Mood(3, "Fair hearings").Flag("party-soft")) { Ai = _ => 1.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "party-militia", Kind = EventKind.Story, Faction = "murfreesboro", Title = "Workers' militias", After = "party-families", Delay = 40,
            Text = _ => "The family farms have done well, and the farmers' sons want to defend them. The Party could arm a militia in every village, if it trusts the villages.",
            Choices =
            [
                new("Arm the villages", e => e.Pay(Scrap(30)).Troops(UnitKind.Partisans, 60).Mood(4, "Armed and trusted")) { Ai = _ => 3 },
                new("Drill them with what they have", e => e.Troops(UnitKind.Partisans, 25)) { Ai = _ => 1 },
            ],
        };

        // ---- The Neo-Confederacy: the mountain and the reactor ----
        yield return new EventDef
        {
            Id = "mountain-oak-ridge", Kind = EventKind.Story, Faction = "knoxville", Title = "The Oak Ridge expedition", Delay = 24,
            Text = _ => "Scouts report that the old national laboratory at Oak Ridge is not as dead as it looks: lights in a basement, and a handful of scientists who never left. They could be useful, or dangerous.",
            Choices =
            [
                new("Bring them in, with respect", e => e.Pay(Food(20)).Gain(Scrap(40)).Flag("mountain-scientists")) { Ai = _ => 2 },
                new("Strip the labs for parts", e => e.Gain(Scrap(80)).Reputation(-3).Flag("mountain-stripped")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "mountain-power", Kind = EventKind.Story, Faction = "knoxville", Title = "Power from the river", After = "mountain-scientists", Delay = 40,
            Text = _ => "The Oak Ridge scientists think they can bring a turbine at one of the TVA dams back online, with enough copper and enough guards.",
            Choices =
            [
                new("Do it", e => e.Pay(Scrap(60)).Gain(Fuel(60)).Mood(8, "The lights came back on")) { Ai = e => e.Stock.Scrap > 80 ? 3 : 0.5f },
                new("Not while there is a war", e => e.Note("The scientists go back to their basement")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "mountain-clans", Kind = EventKind.Story, Faction = "knoxville", Title = "The clans of the ridges", Delay = 70,
            Text = _ => "The families of the high valleys never accepted anyone's rule, Knoxville's included. Their elders will swear an oath of loyalty in return for being left to run their own hollows.",
            Choices =
            [
                new("Accept the oath", e => e.Troops(UnitKind.Mountaineers, 40).Mood(4, "The clans swore the oath")) { Ai = _ => 2 },
                new("They will obey like everyone else", e => e.Mood(-5, "The clans were snubbed")) { Ai = _ => 0.5f },
            ],
        };

        // ---- The Revolutionary Church: the revival ----
        yield return new EventDef
        {
            Id = "church-revival", Kind = EventKind.Story, Faction = "chattanooga", Title = "Revival on Lookout Mountain", Delay = 20,
            Text = _ => "Tens of thousands have climbed Lookout Mountain for a revival that has gone on for nine days. The preachers say the faithful must carry the revolution beyond Chattanooga.",
            Choices =
            [
                new("Preach the crusade", e => e.Troops(UnitKind.Faithful, 60).Flag("church-crusade")) { Ai = _ => 2 },
                new("Keep the faith at home", e => e.Mood(6, "The revival").Flag("church-home")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "church-crusade-call", Kind = EventKind.Story, Faction = "chattanooga", Title = "Call to the crusade", After = "church-crusade", Delay = 35,
            When = e => Board(e) is not null,
            Text = _ => "The bishops call on every faithful family to send one child to the war against the Board of Security, which they call the Beast of Nashville.",
            Choices =
            [
                new("Send the call out", e => e.Troops(UnitKind.Faithful, 80).Mood(-4, "Children sent to war").Flag("church-zeal")) { Ai = _ => 2 },
                new("Only volunteers", e => e.Troops(UnitKind.Faithful, 30).Mood(3, "Only those who wished went")) { Ai = _ => 1 },
            ],
        };
        yield return new EventDef
        {
            Id = "church-schism", Kind = EventKind.Story, Faction = "chattanooga", Title = "Schism", After = "church-zeal", Delay = 50,
            Text = _ => "A bishop in Cleveland preaches that the crusade has become a sin, and three congregations walk out with him. They want peace, and they want a church without generals.",
            Choices =
            [
                new("Excommunicate him", e => e.Mood(-6, "The schism").Grief(2)) { Ai = _ => 1 },
                new("Meet him halfway", e => e.Mood(5, "The church heals").Grief(-3)) { Ai = _ => 1.5f },
            ],
        };
        yield return new EventDef
        {
            Id = "church-schools", Kind = EventKind.Story, Faction = "chattanooga", Title = "Schools in every church", After = "church-home", Delay = 40,
            Text = _ => "With no crusade to pay for, the congregations open schools in every church basement in the valley.",
            Choices =
            [
                new("Feed the pupils too", e => e.Pay(Food(20)).Mood(8, "Schools in the churches").Reputation(4)) { Ai = _ => 3 },
                new("Bless them", e => e.Mood(4, "Schools in the churches")) { Ai = _ => 1 },
            ],
        };
    }
}
