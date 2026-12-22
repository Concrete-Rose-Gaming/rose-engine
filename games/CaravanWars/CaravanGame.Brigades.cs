using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// The brigades menu (B, or the button beside the stores): your brigades, how strong and how effective each is,
/// and a designer for new ones. A brigade is raised as one squad and recruits the rest by itself; how well it fights
/// depends on its supply line and on your stores.
/// </summary>
public sealed partial class CaravanGame
{
    private bool _brigadesOpen;
    /// <summary>The brigade being designed: squads of each kind.</summary>
    private readonly int[] _draft = new int[Enum.GetValues<UnitKind>().Length];
    private float _stripRight;

    private void ToggleBrigades() => _brigadesOpen = !_brigadesOpen;

    /// <summary>The button that opens the menu, beside the stores at the top.</summary>
    private void DrawBrigadesButton(Renderer renderer)
    {
        if (_campaign.Player is null) return;
        var font = HudFont.Display20;
        const string label = "BRIGADES";
        var corner = new Vector2(_stripRight + 10, 4);
        var size = new Vector2(font.Measure(label) + 64, 36);
        var hot = _input.HasPointer && Inside((corner, size), _input.Pointer);
        _blocks.Add((corner, size));
        _buttons.Add(new UiButton((corner, size), ToggleBrigades));
        Pill(renderer, corner, size, _brigadesOpen ? Rust : hot ? Hot : PanelColor);
        DrawIcon(renderer, Icon.Disc, corner + new Vector2(6, 4), new Vector2(28), FlagBlue, layer: 1);
        DrawIcon(renderer, Icon.Rifle, corner + new Vector2(10, 8), new Vector2(20), Vector4.One, layer: 2);
        font.Draw(renderer, _font, label, new Vector2(corner.X + 42, corner.Y + (size.Y - font.Height) / 2 + 1), _brigadesOpen ? Vector4.One : Paper, layer: 2);
        Tip(corner, size, "\u0001Brigades (B)\u0002Your standing formations, and a designer for new ones. A [Brigade|brigade] recruits itself; how well it fights depends on [Supply|supply] and your stores.");
    }

    private void DrawBrigades(Renderer renderer, int w, int h)
    {
        if (!_brigadesOpen || _campaign.Player is not { } me) return;
        if (_campaign.Planning is not null || _campaign.Pending.Any(e => e.Faction == me)) return; // a decision comes first
        DrawYourBrigades(renderer, me, h);
        if (_brigade is { } b && _campaign.Armies.Contains(b) && b.Faction == me) DrawBrigade(renderer, me, b);
        else
        {
            _brigade = null;
            DrawDesigner(renderer, me, h);
        }
    }

    /// <summary>The brigade whose details and commander are shown on the right; null for the designer.</summary>
    private Army? _brigade;

    private void DrawYourBrigades(Renderer renderer, Faction me, int h)
    {
        var small = HudFont.Size17;
        var corner = new Vector2(16, LegendTop);
        const float wide = 380, pad = 18, row = 34;
        // Every army of yours is an enlisted brigade; tribal bands are allies, listed apart.
        var mine = _campaign.Armies.Where(a => a.Faction == me && !a.IsTribal).OrderByDescending(a => a.Plan is not null).ThenByDescending(a => a.Troops).Take(8).ToArray();
        var bands = _campaign.Armies.Where(a => a.Faction == me && a.IsTribal).Take(4).ToArray();
        var stores = _campaign.StateOf(me).Stores;
        var height = 56 + Math.Max(1, mine.Length) * (row + 6) + (bands.Length > 0 ? 34 + bands.Length * (row + 6) : 0) + 2 * small.Height + 60;
        var y = Banner(renderer, corner, new Vector2(wide, height), "Your brigades");
        if (mine.Length == 0)
        {
            small.Draw(renderer, _font, "None yet. Design one on the right.", new Vector2(corner.X + pad, y + 8), Faded, layer: 1);
            y += row + 6;
        }
        foreach (var a in mine)
        {
            var effect = _campaign.EffectivenessOf(a) * _campaign.CommandOf(a);
            var target = a.Plan is { } plan ? $"/{plan.Men}" : "";
            var army = a;
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(wide - 2 * pad + 12, row), a.Name, () => { _brigade = army; _selected = army.Province; _camera.MoveTo(army.Province.Center); },
                on: _brigade == a, right: $"{a.Troops}{target}, {effect * 100:0}%",
                tip: "\u0001" + a.Name + "\u0002" + $"In {a.Province.Name}. {(a.Commander is { } c ? $"Led by {c.Title}." : "No commander.")} Effectiveness {effect * 100:0}%. Click for its commander and details.",
                icon: Icon.Rifle);
            y += row + 6;
        }
        if (bands.Length > 0)
        {
            Heading(renderer, "Allied bands", new Vector2(corner.X + pad, y + 4), wide - 2 * pad);
            y += 34;
            foreach (var a in bands)
            {
                var band = a;
                Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(wide - 2 * pad + 12, row), a.Name, () => { _brigade = band; _selected = band.Province; _camera.MoveTo(band.Province.Center); },
                    on: _brigade == a, right: $"{a.Troops}, loyal {a.Commander?.Loyalty ?? 0:0}",
                    tip: "\u0001" + a.Name + "\u0002" + $"A [Band|tribal band] under {a.Commander?.Title}: allies, not subordinates. They go where their chief decides, and leave when their loyalty runs out.",
                    icon: Icon.Factions);
                y += row + 6;
            }
        }
        var line = $"Stores {stores * 100:0}%: {(stores >= 0.999f ? "ten days of upkeep put by" : "running low, so every army fights worse")}.";
        foreach (var l in Wrap(small, line, wide - 2 * pad))
        {
            small.Draw(renderer, _font, l, new Vector2(corner.X + pad, y + 6), stores >= 0.999f ? Faded : Bad, layer: 1);
            y += small.Height + 2;
        }
        Tip(new Vector2(corner.X, y - 30), new Vector2(wide, 34), "How well an army fights: its [Supply|supply] line, times your stores (full with ten days of upkeep in hand), times its [Commander|commander], and less again when you are out of food.");
        y += 10;
        Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(wide - 2 * pad + 12, row), "Design a new brigade", () => _brigade = null, on: _brigade is null, tip: "Show the designer.");
    }

    /// <summary>One brigade: where it is, how it does, and its commander, with the officers who could take over.</summary>
    private void DrawBrigade(Renderer renderer, Faction me, Army a)
    {
        var small = HudFont.Size17;
        var corner = new Vector2(16 + 380 + 14, LegendTop);
        const float wide = 440, pad = 18, row = 30;
        var free = a.IsTribal ? [] : _campaign.FreeCommanders(me).Take(6).ToArray();
        var c = a.Commander;
        var height = 52 + 3 * (small.Height + 2) + (c is null ? 30 : 8 * (small.Height + 2) + 70) + 44 + (a.IsTribal ? 40 : free.Length * (row + 4) + 40);
        var y = Banner(renderer, corner, new Vector2(wide, height), a.IsTribal ? "Allied band" : "Brigade");
        var inner = wide - 2 * pad;
        void Line(string text, Vector4 color)
        {
            foreach (var l in Wrap(small, text, inner))
            {
                small.Draw(renderer, _font, l, new Vector2(corner.X + pad, y), color, layer: 1);
                y += small.Height + 2;
            }
        }
        void Meter(string label, float value, Vector4 color, string tip)
        {
            small.Draw(renderer, _font, label, new Vector2(corner.X + pad, y), Paper, layer: 1);
            var bar = new Vector2(corner.X + pad + 170, y + 5);
            HudFont.Panel(renderer, _font, bar, new Vector2(inner - 210, 10), Bright, layer: 1);
            HudFont.Panel(renderer, _font, bar, new Vector2((inner - 210) * Math.Clamp(value, 0, 1), 10), color, layer: 2);
            Tip(new Vector2(corner.X + pad, y), new Vector2(inner, small.Height), tip);
            y += small.Height + 4;
        }
        HudFont.Display26.Draw(renderer, _font, a.Name.ToUpperInvariant(), new Vector2(corner.X + pad, y), Paper, layer: 1);
        y += HudFont.Display26.Height + 2;
        Line($"{a.Troops} in {a.Province.Name}{(a.Plan is { } plan ? $", of {plan.Men}" : "")}. Effectiveness {_campaign.EffectivenessOf(a) * _campaign.CommandOf(a) * 100:0}%, training {a.Training * 100:0}%.", Faded);
        y += 6;
        if (c is null)
        {
            Line("No commander. Give it one of the officers below.", Faded);
        }
        else
        {
            Heading(renderer, c.Title, new Vector2(corner.X + pad, y), inner);
            y += 28;
            Line($"{c.Personality}: {Commander.PersonalityWords(c.Personality)}. Knows {Commander.SpecialityWords(c.Speciality)} best. {c.Victories} won, {c.Defeats} lost.", Paper);
            y += 4;
            Meter($"Attack {c.Attack}", c.Attack / 5f, Gain, "How hard their brigade hits when it attacks.");
            Meter($"Defence {c.Defence}", c.Defence / 5f, Gain, "How well their brigade holds when attacked.");
            Meter($"Logistics {c.Logistics}", c.Logistics / 5f, Gain, "Cheaper upkeep, and quicker reinforcement.");
            Meter($"Loyal to you {c.Loyalty:0}", c.Loyalty / 100f, c.Loyalty < 30 ? Bad : FlagBlue, "Rises with victories; falls with defeats, hunger, empty stores, idleness for the ambitious, and dead soldiers for those who care. At 10 they act.");
            Meter($"To themselves {c.Ambition:0}", c.Ambition / 100f, Rust, $"Ambition. Above {Rules.WarlordAmbition:0}, a commander who breaks takes the brigade with them.");
            Meter($"To their soldiers {c.Care:0}", c.Care / 100f, Gain, "Care for their soldiers: better morale, and anger when they are wasted.");
        }
        y += 8;
        if (a.IsTribal)
        {
            Line("Allies, not subordinates: they go where their chief decides.", Faded);
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner + 12, 34), "Honor the chief", _campaign.CannotHonor(a) is null ? () => _campaign.Honor(a) : null, right: Rules.ChiefGift.ToString(),
                tip: $"Gifts and a feast: loyalty +{Rules.ChiefGiftLoyalty:0}. A chief's loyalty runs down by itself, and the band goes home when it is gone.");
            return;
        }
        if (c is not null)
        {
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner + 12, 30), "Relieve of command", () => _campaign.Relieve(a), tip: "They stay with you without a command. The ambitious take it badly.");
            y += 38;
        }
        Heading(renderer, free.Length == 0 ? "No officers free" : "Officers free", new Vector2(corner.X + pad, y), inner);
        y += 30;
        foreach (var o in free)
        {
            var officer = o;
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner + 12, row), officer.Title, () => _campaign.Assign(officer, a), right: $"A{o.Attack} D{o.Defence} L{o.Logistics}, {o.Speciality}",
                tip: "\u0001" + o.Title + "\u0002" + $"{o.Describe()} {Commander.PersonalityWords(o.Personality)}. Click to give them this brigade.");
            y += row + 4;
        }
    }

    private void DrawDesigner(Renderer renderer, Faction me, int h)
    {
        var small = HudFont.Size17;
        var corner = new Vector2(16 + 380 + 14, LegendTop);
        const float wide = 420, pad = 18, row = 30;
        var kinds = Enum.GetValues<UnitKind>().Where(me.Doctrine.CanRaise).ToArray();
        var height = (row + 10) + kinds.Length * (row + 4) + small.Height + 14 + 36 + 12;
        var y = Banner(renderer, corner, new Vector2(wide, height), "New brigade");
        var inner = wide - 2 * pad;

        // Start from one of the usual plans, or from nothing.
        var plans = Campaign.PlansFor(me.Doctrine);
        var each = (inner - 6 * plans.Count) / (plans.Count + 1);
        for (var i = 0; i <= plans.Count; i++)
        {
            var plan = i < plans.Count ? plans[i] : null;
            Button(renderer, new Vector2(corner.X + pad + i * (each + 6), y), new Vector2(each, row), plan?.Name.Split(' ')[0] ?? "Clear", () =>
            {
                Array.Clear(_draft);
                if (plan is not null) foreach (var (kind, squads) in plan.Parts) _draft[(int)kind] += squads;
            }, tip: plan is null ? "Start again from nothing." : $"Start from the usual {plan.Name.ToLowerInvariant()}: {plan.Describe()}.");
        }
        y += row + 10;

        foreach (var kind in kinds)
        {
            var rule = Rules.Of(kind);
            var k = (int)kind;
            var count = rule.Men / (rule.Flies && !rule.IsDrone ? rule.Crew : 1);
            var workshop = _campaign.HasWorkshop(me, kind);
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner - 34, row), rule.Name, _draft[k] < rule.MostSquads ? () => _draft[k]++ : null,
                right: _draft[k] == 0 ? "" : $"{_draft[k]} x {count}",
                tip: "\u0001" + rule.Name + "\u0002" + $"{rule.Effect}. A squad is {count}, costs {rule.Cost} and uses {Daily(rule.Upkeep)} a day." + (workshop ? "" : $" You need {Rules.Of(rule.Workshop).Name.ToLowerInvariant()} somewhere to raise them.") + " Click to add a squad.",
                icon: UnitIcon(kind));
            Button(renderer, new Vector2(corner.X + wide - pad - 34, y), new Vector2(34, row), "-", _draft[k] > 0 ? () => _draft[k]-- : null, tip: "One squad fewer.");
            y += row + 4;
        }

        var draft = Draft();
        var men = draft.Parts.Sum(p => p.Squads * Rules.Of(p.Kind).Men * Rules.Of(p.Kind).Operators);
        var upkeep = draft.Parts.Aggregate(new Goods(), (g, p) => g + Rules.Of(p.Kind).Upkeep * p.Squads);
        small.Draw(renderer, _font, draft.Parts.Count == 0 ? "Click a unit to add a squad." : $"{men:0} manpower, {Daily(upkeep)} a day when full", new Vector2(corner.X + pad, y + 6), Faded, layer: 1);
        y += small.Height + 14;

        var muster = MusterFor(me);
        var why = muster is null ? "Needs a barracks somewhere" : _campaign.CannotForm(me, muster, draft);
        var first = draft.Parts.Count > 0 ? Rules.Of(draft.Parts[0].Kind).Cost.ToString() : "";
        Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner + 12, 36), muster is null ? "Raise brigade" : $"Raise at {muster.Name}", why is null ? () => { _campaign.Form(me, muster!, draft); Array.Clear(_draft); } : null,
            right: first, on: why is null,
            tip: why is { } no ? $"Not now: {no}." : $"It starts as one squad, paid for now, in {muster!.Name}, and recruits the rest by itself from your [Manpower|manpower] as fast as each squad trains, wherever it stands on your land in [Supply|supply]. Select one of your counties with a barracks first to raise it there.");
    }

    /// <summary>The brigade being designed, in the order its kinds were added: line first, so it starts as foot.</summary>
    private BrigadePlan Draft() => new("Brigade", Enum.GetValues<UnitKind>().Where(k => _draft[(int)k] > 0).OrderBy(k => Rules.Of(k).Role).ThenBy(k => Rules.Of(k).IsDrone).Select(k => (k, _draft[(int)k])).ToArray());

    /// <summary>Where a new brigade musters: the selected county if it can, otherwise the capital, otherwise any barracks.</summary>
    private Province? MusterFor(Faction me)
    {
        bool Can(Province p) => _campaign.CountyOf(p) is { } c && c.Owner == me && c.Has(BuildingKind.Barracks);
        if (_selected is { } s && Can(s)) return s;
        if (_campaign.StateOf(me).Capital is { } cap && Can(cap)) return cap;
        return _map.Provinces.FirstOrDefault(Can);
    }
}
