using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// The battalions menu (B, or the button beside the stores): your battalions, how strong and how effective each is,
/// and a designer for new ones. A battalion is raised as one squad and recruits the rest by itself; how well it fights
/// depends on its supply line and on your stores.
/// </summary>
public sealed partial class CaravanGame
{
    private bool _battalionsOpen;
    /// <summary>The battalion being designed: squads of each kind.</summary>
    private readonly int[] _draft = new int[Enum.GetValues<UnitKind>().Length];
    private float _stripRight;

    private void ToggleBattalions() => _battalionsOpen = !_battalionsOpen;

    /// <summary>The button that opens the menu, beside the stores at the top.</summary>
    private void DrawBattalionsButton(Renderer renderer)
    {
        if (_campaign.Player is null) return;
        var font = HudFont.Display20;
        const string label = "BATTALIONS";
        var corner = new Vector2(_stripRight + 10, 4);
        var size = new Vector2(font.Measure(label) + 64, 36);
        var hot = _input.HasPointer && Inside((corner, size), _input.Pointer);
        _blocks.Add((corner, size));
        _buttons.Add(new UiButton((corner, size), ToggleBattalions));
        Pill(renderer, corner, size, _battalionsOpen ? Rust : hot ? Hot : PanelColor);
        DrawIcon(renderer, Icon.Disc, corner + new Vector2(6, 4), new Vector2(28), FlagBlue, layer: 1);
        DrawIcon(renderer, Icon.Rifle, corner + new Vector2(10, 8), new Vector2(20), Vector4.One, layer: 2);
        font.Draw(renderer, _font, label, new Vector2(corner.X + 42, corner.Y + (size.Y - font.Height) / 2 + 1), _battalionsOpen ? Vector4.One : Paper, layer: 2);
        Tip(corner, size, "\u0001Battalions (B)\u0002Your standing formations, and a designer for new ones. A [Battalion|battalion] recruits itself; how well it fights depends on [Supply|supply] and your stores.");
    }

    private void DrawBattalions(Renderer renderer, int w, int h)
    {
        if (!_battalionsOpen || _campaign.Player is not { } me) return;
        DrawYourBattalions(renderer, me, h);
        DrawDesigner(renderer, me, h);
    }

    private void DrawYourBattalions(Renderer renderer, Faction me, int h)
    {
        var small = HudFont.Size17;
        var corner = new Vector2(16, LegendTop);
        const float wide = 380, pad = 18, row = 34;
        var mine = _campaign.Armies.Where(a => a.Faction == me && a.Plan is not null).ToArray();
        var stores = _campaign.StateOf(me).Stores;
        var height = 56 + Math.Max(1, mine.Length) * (row + 6) + 2 * HudFont.Size17.Height + 16;
        var y = Banner(renderer, corner, new Vector2(wide, height), "Your battalions");
        if (mine.Length == 0)
        {
            small.Draw(renderer, _font, "None yet. Design one on the right.", new Vector2(corner.X + pad, y + 8), Faded, layer: 1);
            y += row + 6;
        }
        foreach (var a in mine)
        {
            var plan = a.Plan!;
            var effect = _campaign.EffectivenessOf(a);
            var status = a.IsFull ? "at full strength" : _campaign.CannotReinforce(a) is { } stop ? $"not filling up: {stop.ToLowerInvariant()}" : "filling up";
            var at = a.Province;
            Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(wide - 2 * pad + 12, row), a.Name, () => { _selected = at; _camera.MoveTo(at.Center); }, right: $"{a.Troops}/{plan.Men}, {effect * 100:0}%",
                tip: "\u0001" + a.Name + "\u0002" + $"In {at.Name}, {status}. {Capital(plan.Describe())}. Effectiveness {effect * 100:0}%: supply line {a.Supply:0}%, stores {stores * 100:0}%{(_campaign.StateOf(me).Starving ? ", hungry" : "")}. Click to go there.",
                icon: Icon.Rifle);
            y += row + 6;
        }
        var line = $"Stores {stores * 100:0}%: {(stores >= 0.999f ? "ten days of upkeep put by" : "running low, so every army fights worse")}.";
        foreach (var l in Wrap(small, line, wide - 2 * pad))
        {
            small.Draw(renderer, _font, l, new Vector2(corner.X + pad, y + 6), stores >= 0.999f ? Faded : Bad, layer: 1);
            y += small.Height + 2;
        }
        Tip(new Vector2(corner.X, y - 30), new Vector2(wide, 34), "How well an army fights: its [Supply|supply] line, times your stores (full with ten days of upkeep in hand), and less again when you are out of food.");
    }

    private void DrawDesigner(Renderer renderer, Faction me, int h)
    {
        var small = HudFont.Size17;
        var corner = new Vector2(16 + 380 + 14, LegendTop);
        const float wide = 420, pad = 18, row = 30;
        var kinds = Enum.GetValues<UnitKind>().Where(me.Doctrine.CanRaise).ToArray();
        var height = (row + 10) + kinds.Length * (row + 4) + small.Height + 14 + 36 + 12;
        var y = Banner(renderer, corner, new Vector2(wide, height), "New battalion");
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
        Button(renderer, new Vector2(corner.X + pad - 6, y), new Vector2(inner + 12, 36), muster is null ? "Raise battalion" : $"Raise at {muster.Name}", why is null ? () => { _campaign.Form(me, muster!, draft); Array.Clear(_draft); } : null,
            right: first, on: why is null,
            tip: why is { } no ? $"Not now: {no}." : $"It starts as one squad, paid for now, in {muster!.Name}, and recruits the rest by itself from your [Manpower|manpower] as fast as each squad trains, wherever it stands on your land in [Supply|supply]. Select one of your counties with a barracks first to raise it there.");
    }

    /// <summary>The battalion being designed, in the order its kinds were added: line first, so it starts as foot.</summary>
    private BattalionPlan Draft() => new("Battalion", Enum.GetValues<UnitKind>().Where(k => _draft[(int)k] > 0).OrderBy(k => Rules.Of(k).Role).ThenBy(k => Rules.Of(k).IsDrone).Select(k => (k, _draft[(int)k])).ToArray());

    /// <summary>Where a new battalion musters: the selected county if it can, otherwise the capital, otherwise any barracks.</summary>
    private Province? MusterFor(Faction me)
    {
        bool Can(Province p) => _campaign.CountyOf(p) is { } c && c.Owner == me && c.Has(BuildingKind.Barracks);
        if (_selected is { } s && Can(s)) return s;
        if (_campaign.StateOf(me).Capital is { } cap && Can(cap)) return cap;
        return _map.Provinces.FirstOrDefault(Can);
    }
}
