using System.Globalization;

namespace CaravanWars.Sim;

/// <summary>What sort of thing happened: decides the colour of the card and how often it comes up.</summary>
public enum EventKind
{
    /// <summary>Something turns up and the faction has to decide what to do about it.</summary>
    Choice,
    /// <summary>A step in one faction's own story.</summary>
    Story,
    /// <summary>Bad luck that hits a county: storms, floods, sickness.</summary>
    Disaster,
    /// <summary>Good luck: a find, a harvest, new people.</summary>
    Windfall,
    /// <summary>Trouble or chances at the top: officers, parties, rivals, deals.</summary>
    Politics,
}

/// <summary>
/// One possible event. <see cref="When"/> says whether it can happen to a faction now (and, for county events,
/// <see cref="Where"/> where); the text and the choices are written as functions of an <see cref="EventContext"/>, so
/// they can name the county, the rival or the numbers involved. Events live in <see cref="EventBook"/>.
/// </summary>
public sealed class EventDef
{
    public required string Id { get; init; }
    public required EventKind Kind { get; init; }
    public required string Title { get; init; }
    public required Func<EventContext, string> Text { get; init; }
    public required EventChoice[] Choices { get; init; }
    /// <summary>Only this faction gets it (by id). Story events always have one.</summary>
    public string? Faction { get; init; }
    /// <summary>Can it happen to this faction now? The county is set for county events.</summary>
    public Func<EventContext, bool> When { get; init; } = _ => true;
    /// <summary>For an event that happens somewhere: the counties it could happen in.</summary>
    public Func<EventContext, IEnumerable<County>>? Where { get; init; }
    /// <summary>For an event about another faction: who that could be.</summary>
    public Func<EventContext, IEnumerable<Faction>>? With { get; init; }
    /// <summary>How likely, against the others that could happen at the same time.</summary>
    public float Weight { get; init; } = 1;
    /// <summary>At most once a game for each faction.</summary>
    public bool Once { get; init; }
    /// <summary>A story step: the flag the step before it set, and how many days after that this one comes.</summary>
    public string? After { get; init; }
    public float Delay { get; init; }
}

/// <summary>
/// One answer to an event. <see cref="Does"/> both describes and carries out what the answer does: the same code
/// runs to write the list of effects on the card, to see whether the faction can afford it, and for real.
/// </summary>
public sealed record EventChoice(string Label, Action<EventContext> Does)
{
    /// <summary>How much a computer faction likes this answer (0 for never). By default every affordable answer is as good.</summary>
    public Func<EventContext, float> Ai { get; init; } = _ => 1;
}

/// <summary>An event that has happened to a faction, waiting for its answer or answered.</summary>
public sealed class Happening
{
    internal Happening(EventDef def, Faction faction, County? county, Faction? other, float day, uint seed)
    {
        (Def, Faction, County, Other, Day, Seed) = (def, faction, county, other, day, seed);
    }

    public EventDef Def { get; }
    public Faction Faction { get; }
    public County? County { get; }
    public Faction? Other { get; }
    public float Day { get; }
    internal uint Seed { get; }
    public string Title { get; internal set; } = "";
    public string Text { get; internal set; } = "";
    public IReadOnlyList<ChoiceView> Choices { get; internal set; } = [];
}

/// <summary>What the card shows for one answer: its label, what it does, and why it cannot be picked, if it cannot.</summary>
public sealed record ChoiceView(string Label, IReadOnlyList<string> Effects, string? Cannot);

/// <summary>
/// What an event's text and answers work with: who it happened to, where, about whom, and a set of effects that write
/// a line each when describing and change the game when carried out.
/// </summary>
public sealed class EventContext
{
    internal enum Mode { Describe, Check, Apply }

    private readonly Campaign _c;
    private readonly Mode _mode;
    private readonly List<string> _lines;
    private uint _dice;

    internal EventContext(Campaign c, Faction f, County? county, Faction? other, uint seed, Mode mode = Mode.Apply, List<string>? lines = null)
    {
        (_c, Faction, County, Other, _dice, _mode, _lines) = (c, f, county, other, seed | 1, mode, lines ?? []);
    }

    public Campaign Campaign => _c;
    public Faction Faction { get; }
    public County? County { get; }
    public Faction? Other { get; }
    internal string? Cannot { get; private set; }
    private bool Doing => _mode == Mode.Apply;
    private string Where => County is null ? "" : $" in {County.Province.Name}";

    // ---- Reading the game, for texts and conditions ----

    public string Name => Faction.Name;
    public string Place => County?.Province.Name ?? StateOf.Capital?.Name ?? Faction.City;
    public string Rival => Other?.Name ?? "a neighbour";
    public Treasury StateOf => _c.StateOf(Faction);
    public Goods Stock => StateOf.Stock;
    public int Counties => _c.CountProvinces(Faction);
    public bool AtWar => _c.Factions.Any(o => !o.IsRebel && _c.AtWar(Faction, o));
    public bool AtWarWith(string id) => _c.Factions.FirstOrDefault(o => o.Id == id) is { } o && _c.AtWar(Faction, o);
    public bool Has(string flag) => StateOf.Flags.ContainsKey(flag);
    public float Days => (float)_c.Days;
    public float Happiness => _c.HappinessIn(Faction);
    public int Soldiers => _c.TroopsOf(Faction);
    public bool Is(string id) => Faction.Id == id;
    public IEnumerable<County> Mine => _c.CountiesOf(Faction);
    public IEnumerable<County> Neighbours => Mine.SelectMany(c => c.Province.Neighbors).Distinct().Select(n => _c.CountyOf(_c.Map.Provinces[n])).Where(c => c.Owner != Faction);

    /// <summary>A number from 0 to 1 that is the same every time this event is looked at, and different for the next.</summary>
    public float Roll()
    {
        _dice ^= _dice << 13;
        _dice ^= _dice >> 17;
        _dice ^= _dice << 5;
        return (_dice & 0xFFFFFF) / (float)0x1000000;
    }

    // ---- Effects: each writes its line on the card, and does its thing when the answer is carried out ----

    private EventContext Line(string text)
    {
        if (_mode == Mode.Describe) _lines.Add(text);
        return this;
    }

    /// <summary>Costs goods. The answer cannot be picked without them.</summary>
    public EventContext Pay(Goods cost)
    {
        if (_mode == Mode.Check && !Stock.Covers(cost)) Cannot = $"Needs {cost}";
        if (Doing) _c.Spend(Faction, cost);
        return Line($"Costs {cost}");
    }

    /// <summary>Gives goods, or takes them as far as there are any (negative amounts).</summary>
    public EventContext Gain(Goods goods)
    {
        if (Doing) _c.Give(Faction, goods);
        var plus = new Goods(Math.Max(0, goods.Food), Math.Max(0, goods.Fuel), Math.Max(0, goods.Scrap));
        var minus = plus - goods;
        if (plus != default) Line($"+{plus.ToString().Replace(", ", ", +")}");
        if (minus != default) Line($"Lose {minus}");
        return this;
    }

    /// <summary>Changes how many live in the county, by a share of them (0.05 is five in a hundred).</summary>
    public EventContext People(float share)
    {
        if (County is not { } c) return this;
        if (Doing) _c.ChangePeople(c, share);
        return Line($"{(share > 0 ? "+" : "")}{share * 100:0.#}% people{Where}");
    }

    /// <summary>Newcomers with nothing: they arrive without work.</summary>
    public EventContext Newcomers(float people)
    {
        if (County is not { } c) return this;
        if (Doing) _c.AddNewcomers(c, people);
        return Line($"{people:0} newcomers{Where}, looking for work");
    }

    /// <summary>Makes people happier or unhappier for a while, here or (without a county) everywhere it rules.</summary>
    public EventContext Mood(float points, string why)
    {
        if (Doing)
            foreach (var c in County is { } one ? [one] : Mine) _c.Remember(c, points, why);
        return Line($"{(points > 0 ? "+" : "")}{points:0} happiness{(County is null ? " everywhere" : Where)} for a while");
    }

    /// <summary>Stirs people up against their rulers, or calms them.</summary>
    public EventContext Anger(float points)
    {
        if (County is not { } c) return this;
        if (Doing) _c.Stir(c, points);
        return Line(points > 0 ? $"Anger{Where} +{points:0}" : $"Anger{Where} {points:0}");
    }

    /// <summary>Influence of this faction (or another) in the county.</summary>
    public EventContext Influence(float points, Faction? of = null)
    {
        if (County is not { } c) return this;
        var who = of ?? Faction;
        if (Doing) _c.Sway(c, who, points);
        return Line($"{(who == Faction ? "Your" : who.Name + "'s")} influence{Where} {(points > 0 ? "+" : "")}{points:0}");
    }

    /// <summary>What another faction thinks of this one.</summary>
    public EventContext Opinion(Faction? of, float points)
    {
        if (of is null) return this;
        if (Doing) _c.ChangeOpinion(of, Faction, points);
        return Line($"{of.Name} thinks {(points > 0 ? "better" : "worse")} of you ({(points > 0 ? "+" : "")}{points:0})");
    }

    /// <summary>What every other faction thinks of this one.</summary>
    public EventContext Reputation(float points)
    {
        if (Doing)
            foreach (var o in _c.Factions)
                if (o != Faction && !_c.StateOf(o).IsOut) _c.ChangeOpinion(o, Faction, points);
        return Line($"Everyone thinks {(points > 0 ? "better" : "worse")} of you ({(points > 0 ? "+" : "")}{points:0})");
    }

    /// <summary>New troops, in the county or at the capital.</summary>
    public EventContext Troops(UnitKind kind, int men)
    {
        var at = County?.Owner == Faction ? County.Province : StateOf.Capital;
        if (_mode == Mode.Check && at is null) Cannot = "Nowhere to raise them";
        if (Doing && at is not null) _c.RaiseFor(Faction, at, kind, men);
        return Line($"+{men} {Rules.Of(kind).Name.ToLowerInvariant()}{(at is null ? "" : $" in {at.Name}")}");
    }

    /// <summary>Loses a share of its troops, everywhere.</summary>
    public EventContext LoseTroops(float share, string how = "desert")
    {
        if (Doing) _c.ThinArmies(Faction, share);
        return Line($"{share * 100:0}% of your troops {how}");
    }

    /// <summary>The war dead weigh on everyone.</summary>
    public EventContext Grief(float points)
    {
        if (Doing) StateOf.Grief = Math.Max(0, StateOf.Grief + points);
        return Line(points > 0 ? $"+{points:0} grief over the dead" : $"Grief {points:0}");
    }

    /// <summary>Knocks down one building in the county.</summary>
    public EventContext Ruin()
    {
        if (County is not { } c || c.BuildingList.Count == 0) return this;
        var which = c.BuildingList[(int)(Roll() * c.BuildingList.Count) % c.BuildingList.Count];
        if (Doing) c.BuildingList.Remove(which);
        return Line($"A {Rules.Of(which).Name.ToLowerInvariant()}{Where} is wrecked");
    }

    /// <summary>The interstate here: broken (false) or mended (true).</summary>
    public EventContext Road(bool works)
    {
        if (County is not { } c || Infrastructure().InterstatesIn(c.Province).Count == 0) return this;
        if (Doing) _c.SetRoad(c, works);
        return Line(works ? $"The interstate{Where} is mended" : $"The interstate{Where} is cut");
    }

    private Infrastructure Infrastructure() => _c.Infrastructure;

    /// <summary>The town watch here, as a share of what it should be (0.5 halves it).</summary>
    public EventContext Watch(float times)
    {
        if (County is not { } c) return this;
        if (Doing) foreach (var z in c.Zones) if (z.Owner == Faction) z.Watch *= times;
        return Line(times >= 1 ? $"Watch{Where} {(times - 1) * 100:+0}%" : $"Watch{Where} {(times - 1) * 100:0}%");
    }

    /// <summary>The county rules itself for a while: half the taxes, but quiet.</summary>
    public EventContext SelfRule()
    {
        if (County is not { } c) return this;
        if (_mode == Mode.Check && _c.CannotGrantSelfRule(Faction, c.Province) is { } why) Cannot = why;
        if (Doing) _c.GrantSelfRule(Faction, c.Province);
        return Line($"{c.Province.Name} rules itself, for half the taxes");
    }

    /// <summary>The people here rise against their rulers.</summary>
    public EventContext Uprising()
    {
        if (County is not { } c) return this;
        if (Doing) _c.RiseNow(c);
        return Line($"{c.Province.Name} rises against you");
    }

    public EventContext Peace(Faction? with)
    {
        if (with is null) return this;
        if (Doing) _c.MakePeace(Faction, with);
        return Line($"Peace with {with.Name}");
    }

    /// <summary>Peace, and a truce that holds for so many days: neither side can declare war again before it runs out.</summary>
    public EventContext Truce(Faction? with, float days)
    {
        if (with is null) return this;
        if (_mode == Mode.Check && !_c.AtWar(Faction, with)) Cannot = $"Already at peace with {with.Name}";
        if (Doing)
        {
            _c.MakePeace(Faction, with);
            _c.Between(Faction, with).TruceUntil = (float)_c.Days + days;
        }
        return Line($"Peace with {with.Name}, and a truce for {days:0} days");
    }

    /// <summary>Hand these counties to another faction as the price of peace (see <see cref="Campaign.Cede"/>).</summary>
    public EventContext Cede(Faction? to, IEnumerable<string> counties)
    {
        if (to is null) return this;
        var land = counties.Select(n => _c.Map.Find(n) ?? throw new InvalidOperationException($"No county '{n}'")).ToArray();
        var ours = land.Where(p => _c.OwnerOf(p) == Faction && StateOf.Capital != p).ToArray();
        var streets = _c.CountiesOf(to).Where(c => c.Zones.Any(z => z.Owner == Faction)).Select(c => c.Province.Name).ToArray();
        if (Doing) _c.Cede(Faction, to, land);
        if (streets.Length > 0) Line($"{to.Name} gets back your part of {string.Join(", ", streets)}");
        return ours.Length == 0 ? this : Line($"{to.Name} gets {string.Join(", ", ours.Select(p => p.Name))}");
    }

    /// <summary>The commander whose loyalty has run out (see <see cref="Campaign.KeepCommanders"/>).</summary>
    public Commander? Breaking => StateOf.Breaking;

    /// <summary>Win the breaking commander back, for now.</summary>
    public EventContext Appease(float loyalty)
    {
        if (_mode == Mode.Check && Breaking is null) Cannot = "Nobody to talk to";
        if (Doing && Breaking is { } c)
        {
            c.Loyalty = Math.Clamp(Math.Max(c.Loyalty, Rules.BreakingLoyalty) + loyalty, 0, 100);
            StateOf.Breaking = null;
        }
        return Line($"{Breaking?.Title ?? "They"} stays: loyalty +{loyalty:0}");
    }

    /// <summary>Let the breaking commander go: alone, or with their brigade if their own ambition comes first.</summary>
    public EventContext LetGo()
    {
        var c = Breaking;
        if (Doing && c is not null)
        {
            StateOf.Breaking = null;
            _c.Leave(c, Faction);
        }
        return Line(c is { Leads: { } a } && c.Ambition >= Rules.WarlordAmbition ? $"{c.Title} leaves, and {a.Name} goes with them" : $"{c?.Title ?? "They"} leaves");
    }

    /// <summary>A band joins as allies under its own chief, more content for a warm welcome.</summary>
    public EventContext Band(int men, float welcome = 0)
    {
        var at = County ?? Mine.FirstOrDefault();
        if (_mode == Mode.Check && at is null) Cannot = "Nowhere for them to camp";
        if (Doing && at is not null && _c.Tribe(Faction, at, men).Commander is { } chief) chief.Loyalty = Math.Min(100, chief.Loyalty + welcome);
        return Line($"A band of {men} joins you as allies: they follow their own chief, not your orders");
    }

    /// <summary>Troops who hate the deal: they fight with broken morale for so many days.</summary>
    public EventContext Shaken(float days)
    {
        if (Doing) StateOf.ShakenUntil = Math.Max(StateOf.ShakenUntil, (float)_c.Days + days);
        return Line($"Your soldiers call it a betrayal: {Rules.Percent(1 - Rules.TruceSpirit)} less morale in battle for {days:0} days");
    }

    public EventContext Alliance(Faction? with)
    {
        if (with is null) return this;
        if (Doing) _c.MakeAlliance(Faction, with);
        return Line($"Alliance with {with.Name}");
    }

    public EventContext War(Faction? on)
    {
        if (on is null) return this;
        if (Doing) _c.DeclareWar(Faction, on);
        return Line($"War with {on.Name}");
    }

    public EventContext Trade(Faction? with)
    {
        if (with is null) return this;
        if (Doing) _c.OpenTrade(Faction, with);
        return Line($"Trade deal with {with.Name}");
    }

    /// <summary>Remembers a step of a story, so the next can follow. Not shown on the card.</summary>
    public EventContext Flag(string flag)
    {
        if (Doing) StateOf.Flags[flag] = Days;
        return this;
    }

    /// <summary>One thing or another, by luck. The card shows both, with the odds.</summary>
    public EventContext Chance(float odds, string good, Action<EventContext> then, string bad, Action<EventContext> otherwise)
    {
        if (_mode == Mode.Describe)
        {
            _lines.Add($"{odds * 100:0}% chance: {good}");
            _lines.Add($"Otherwise: {bad}");
            return this;
        }
        if (Doing) (Roll() < odds ? then : otherwise)(this);
        return this;
    }

    /// <summary>A line on the card that does nothing by itself.</summary>
    public EventContext Note(string text) => Line(text);

    internal List<string> Lines => _lines;
}

public sealed partial class Campaign
{
    private readonly List<Happening> _pending = new();

    /// <summary>Events happen. Off unless asked for, so that tests of other rules stay exact.</summary>
    public bool Events { get; set; }

    /// <summary>Events waiting for the player's answer. The world waits while there are any.</summary>
    public IReadOnlyList<Happening> Pending => _pending;

    /// <summary>The events that can happen in this game.</summary>
    public IReadOnlyList<EventDef> EventList { get; set; } = EventBook.All;

    /// <summary>Once a day: each faction's next event, when its time comes, and the next step of its story.</summary>
    private void HappenDay()
    {
        // A faction that has fallen has nothing left to decide.
        _pending.RemoveAll(h => StateOf(h.Faction).IsOut);
        if (!Events) return;
        foreach (var f in Factions)
        {
            var state = StateOf(f);
            if (state.IsOut || f.IsRebel) continue;
            if (state.NextEvent == 0) state.NextEvent = 15 + Dice(f, 1) * 25;
            // A story goes on at its own pace, whatever else happens.
            var story = EventList.FirstOrDefault(e => e.Kind == EventKind.Story && e.Faction == f.Id && !state.Seen.Contains(e.Id) && StoryDue(f, e));
            if (story is not null && Fire(f, story)) continue;
            if (Days < state.NextEvent) continue;
            state.NextEvent = (float)Days + Rules.EventEvery * (0.7f + 0.6f * Dice(f, 2));
            var pick = Pick(f);
            if (pick is not null) Fire(f, pick.Value.Def, pick.Value.County, pick.Value.Other);
        }
    }

    private bool StoryDue(Faction f, EventDef e)
    {
        var flags = StateOf(f).Flags;
        if (e.After is not null && !(flags.TryGetValue(e.After, out var since) && Days >= since + e.Delay)) return false;
        if (e.After is null && Days < e.Delay) return false;
        return e.When(new EventContext(this, f, null, null, 1));
    }

    /// <summary>A number from 0 to 1 that depends only on the day, the faction and what it is for.</summary>
    private float Dice(Faction f, int salt) => (Mix((uint)(int)Days * 2654435761u ^ (uint)(f.Index + 1) * 40503u ^ (uint)salt * 2246822519u) & 0xFFFFFF) / (float)0x1000000;

    /// <summary>A hash of a name that is the same in every run (string.GetHashCode is not).</summary>
    private static uint Stable(string text)
    {
        var h = 2166136261u;
        foreach (var ch in text) h = (h ^ ch) * 16777619u;
        return h;
    }

    private static uint Mix(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352d;
        x ^= x >> 15;
        x *= 0x846ca68b;
        x ^= x >> 16;
        return x;
    }

    /// <summary>Which event it is to be: every one that can happen now, by weight.</summary>
    private (EventDef Def, County? County, Faction? Other)? Pick(Faction f)
    {
        var state = StateOf(f);
        var options = new List<(EventDef Def, County? County, Faction? Other, float Weight)>();
        var salt = 10;
        foreach (var e in EventList)
        {
            if (e.Kind == EventKind.Story || (e.Faction is not null && e.Faction != f.Id) || (e.Once && state.Seen.Contains(e.Id))) continue;
            // Not the same thing twice in a row.
            if (state.Last == e.Id) continue;
            var plain = new EventContext(this, f, null, null, 1);
            County? county = null;
            Faction? other = null;
            if (e.Where is not null)
            {
                var places = e.Where(plain).OrderBy(c => c.Province.Index).ToArray();
                if (places.Length == 0) continue;
                county = places[(int)(Dice(f, salt++) * places.Length) % places.Length];
            }
            if (e.With is not null)
            {
                var others = e.With(plain).Where(o => o != f && !StateOf(o).IsOut).OrderBy(o => o.Index).ToArray();
                if (others.Length == 0) continue;
                other = others[(int)(Dice(f, salt++) * others.Length) % others.Length];
            }
            if (!e.When(new EventContext(this, f, county, other, 1))) continue;
            options.Add((e, county, other, e.Weight));
        }
        if (options.Count == 0) return null;
        var roll = Dice(f, 3) * options.Sum(o => o.Weight);
        foreach (var o in options)
        {
            if ((roll -= o.Weight) <= 0) return (o.Def, o.County, o.Other);
        }
        return (options[^1].Def, options[^1].County, options[^1].Other);
    }

    /// <summary>Make an event happen to a faction: the player gets a card, a computer faction answers at once.</summary>
    public bool Fire(Faction f, EventDef e, County? county = null, Faction? other = null)
    {
        var state = StateOf(f);
        if (state.IsOut) return false;
        if (f == Player && _pending.Any(h => h.Faction == f && h.Def == e)) return false;
        state.Seen.Add(e.Id);
        state.Last = e.Id;
        var seed = Mix((uint)(_steps + 1) * 2654435761u ^ (uint)(f.Index + 7) * 97u ^ Stable(e.Id));
        var h = Describe(new Happening(e, f, county, other, (float)Days, seed));
        if (f == Player)
        {
            _pending.Add(h);
            return true;
        }
        if (ComputerChoice(h) is not { } pick)
        {
            Say($"{f.Name}: {e.Title} (nothing it could do)", f);
            return true;
        }
        Carry(h, pick);
        return true;
    }

    /// <summary>
    /// The answer the computer would take: the one it likes best, and some luck; null if it can take none. Its own
    /// dice for choosing, so that what it picks says nothing about its luck afterwards.
    /// </summary>
    public int? ComputerChoice(Happening h)
    {
        var e = h.Def;
        var ctx = new EventContext(this, h.Faction, h.County, h.Other, Mix(h.Seed ^ 0xA5A5A5A5u));
        var weights = e.Choices.Select((ch, i) => h.Choices[i].Cannot is null ? Math.Max(0, ch.Ai(ctx)) : 0).ToArray();
        var total = weights.Sum();
        if (total <= 0) return null;
        var pick = 0;
        var roll = ctx.Roll() * total;
        for (; pick < weights.Length - 1 && (roll -= weights[pick]) > 0; pick++) { }
        while (weights[pick] <= 0) pick++;
        return pick;
    }

    /// <summary>How an event would look for a faction, without it happening.</summary>
    public Happening Preview(Faction f, EventDef e, County? county = null, Faction? other = null) =>
        Describe(new Happening(e, f, county, other, (float)Days, 12345));

    /// <summary>Write the card: title, text, and each answer with what it does and whether it can be afforded.</summary>
    private Happening Describe(Happening h)
    {
        var read = new EventContext(this, h.Faction, h.County, h.Other, h.Seed);
        h.Title = h.Def.Title;
        h.Text = h.Def.Text(read);
        h.Choices = h.Def.Choices.Select(ch =>
        {
            var lines = new List<string>();
            ch.Does(new EventContext(this, h.Faction, h.County, h.Other, h.Seed, EventContext.Mode.Describe, lines));
            var check = new EventContext(this, h.Faction, h.County, h.Other, h.Seed, EventContext.Mode.Check);
            ch.Does(check);
            return new ChoiceView(ch.Label, lines, check.Cannot);
        }).ToArray();
        return h;
    }

    /// <summary>The player's answer to an event card.</summary>
    public bool Answer(Happening h, int choice)
    {
        if (!_pending.Contains(h) || choice < 0 || choice >= h.Choices.Count) return false;
        // The world may have moved on since the card came up: read it again.
        var now = Describe(h);
        if (now.Choices[choice].Cannot is not null) return false;
        _pending.Remove(h);
        Carry(h, choice);
        return true;
    }

    private void Carry(Happening h, int choice)
    {
        h.Def.Choices[choice].Does(new EventContext(this, h.Faction, h.County, h.Other, h.Seed));
        var what = $"{h.Def.Title}{(h.County is { } c ? $" ({c.Province.Name})" : "")}: {h.Def.Choices[choice].Label}";
        if (h.Def.Kind is EventKind.Politics or EventKind.Story or EventKind.Disaster) Announce($"{h.Faction.Name}: {what}", h.Faction);
        else Say($"{h.Faction.Name}: {what}", h.Faction);
    }

    // ---- What effects reach into ----

    internal IEnumerable<County> CountiesOf(Faction f) => _counties.Where(c => c.Owner == f);

    internal void Spend(Faction f, Goods cost) => StateOf(f).Stock -= cost;

    internal void Give(Faction f, Goods goods)
    {
        var s = StateOf(f).Stock + goods;
        StateOf(f).Stock = new Goods(Math.Max(0, s.Food), Math.Max(0, s.Fuel), Math.Max(0, s.Scrap));
    }

    internal void ChangePeople(County c, float share)
    {
        for (var k = 0; k < c.Folk.Length; k++) c.Folk[k] = Math.Max(0, c.Folk[k] * (1 + share));
    }

    internal void AddNewcomers(County c, float people) => c.Folk[Jobless] += people;

    internal void Remember(County c, float points, string why)
    {
        c.Lately = Math.Clamp(c.Lately + points, -40, 40);
        c.LatelyWhy = why;
    }

    internal void Stir(County c, float points) => c.Anger = Math.Clamp(c.Anger + points, 0, 100);

    internal void ChangeOpinion(Faction of, Faction about, float points) => Feel(of, about, points);

    internal void RaiseFor(Faction f, Province p, UnitKind kind, int men) => Raise(f, p, kind, men);

    internal void ThinArmies(Faction f, float share)
    {
        foreach (var a in _armies.Where(a => a.Faction == f))
            for (var k = 0; k < a.Men.Length; k++) a.Men[k] *= 1 - share;
    }

    internal void SetRoad(County c, bool works) => c.RoadRepaired = works;

    internal void Sway(County c, Faction f, float points) => AddInfluence(c, f, points);

    internal void RiseNow(County c)
    {
        if (c.Owner is not { } o || IsCapital(c)) return;
        c.Anger = Math.Max(c.Anger, Rules.JoinAnger);
        Rise(c, o);
    }

    internal void MakePeace(Faction a, Faction b)
    {
        if (Between(a, b).Stance == Stance.War) Agree(a, b, OfferKind.Peace);
    }

    internal void MakeAlliance(Faction a, Faction b)
    {
        if (Between(a, b).Stance == Stance.Peace) Agree(a, b, OfferKind.Alliance);
    }

    internal void OpenTrade(Faction a, Faction b)
    {
        if (Between(a, b).Stance != Stance.War && !Between(a, b).Trade) Agree(a, b, OfferKind.Trade);
    }
}
