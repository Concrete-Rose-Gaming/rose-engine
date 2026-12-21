using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>Planning a battle: set the formation and the plan, then watch, send reserves and call a retreat.</summary>
public sealed partial class CaravanGame
{
    private (int Column, int Row)? _hoveredPlace;
    /// <summary>How wide the panels on both sides are while planning.</summary>
    private const float PlanPanel = 290;

    /// <summary>The squad picked up, to be put somewhere.</summary>
    private Squad? Held => _campaign.Planning is not null && _squads.Count == 1 ? _squads.First() : null;

    private (int Column, int Row)? PlaceAt(Vector2 pointer, int w, int h)
    {
        if (_campaign.Planning is not { } b) return null;
        var ray = _renderer.Camera.ScreenToRay(pointer, w, h);
        if (!ray.TryHitHeight(_view.Heights[b.Province.Index], out var far)) return null;
        var hit = ray.At(far);
        var at = b.ToField(new Vector2(hit.X, hit.Z));
        var side = b.SideOf(_campaign.Player!);
        for (var row = 0; row < Skirmish.Rows; row++)
            for (var column = 0; column < Skirmish.Columns; column++)
            {
                var off = b.Skirmish.SlotAt(side, column, row) - at;
                if (MathF.Abs(off.X) < b.Skirmish.Field.ColumnGap * 0.47f && MathF.Abs(off.Y) < 33) return (column, row);
            }
        return null;
    }

    /// <summary>Drag a squad from place to place, or click it and then a place.</summary>
    private void PickPlaces(Vector2 from, Vector2 to, int w, int h)
    {
        if (_campaign.Planning is not { Skirmish: var fight } b) return;
        var side = b.SideOf(_campaign.Player!);
        var dragged = Vector2.Distance(from, to) > ClickSlop;
        var start = PlaceAt(from, w, h) is { } p ? fight.InSlot(side, p.Column, p.Row) : null;
        var squad = dragged ? start : Held;
        _squads.Clear();
        if (squad is null)
        {
            if (!dragged && start is not null) _squads.Add(start);
            return;
        }
        if (dragged && OverPanel(to)) fight.ToReserve(squad);
        else if (PlaceAt(to, w, h) is { } place && squad.Slot != place) fight.Put(squad, place.Column, place.Row);
    }

    /// <summary>Everything on screen while the player is at a battle.</summary>
    private void RenderBattle(Renderer renderer, Battle b, int w, int h)
    {
        var me = b.SideOf(_campaign.Player!);
        var planning = b == _campaign.Planning;
        _hoveredPlace = planning && _input.HasPointer && !OverPanel(_input.Pointer) ? PlaceAt(_input.Pointer, w, h) : null;
        DrawSquadBars(renderer, b, w, h);
        DrawSides(renderer, b, w);
        DrawStores(renderer, w);
        if (planning) DrawPlanning(renderer, b, b.Skirmish, me, w, h);
        else DrawFight(renderer, b, b.Skirmish, me, w, h);
    }

    private static string Kind(Squad s) => Rules.Of(s.Kind).Name;

    private void DrawPlanning(Renderer renderer, Battle b, Skirmish fight, int me, int w, int h)
    {
        var font = HudFont.Size17;
        var big = HudFont.Display26;
        var line = font.Height + 4;
        const float wide = PlanPanel, pad = 14;

        // Left: the plan.
        var about = Wrap(font, Skirmish.About(fight.Plans[me]), wide - pad * 2);
        var size = new Vector2(wide, 44 + 5 * 34 + 8 + 3 * line + 8 + line + 34 + 2 * line + 10);
        var corner = new Vector2(20, 110);
        Block(renderer, corner, size);
        big.Draw(renderer, _font, "Battle plan", corner + new Vector2(pad, 4), Paper);
        var y = corner.Y + 44;
        foreach (var plan in Enum.GetValues<BattlePlan>())
        {
            Button(renderer, new Vector2(corner.X + pad, y), new Vector2(wide - pad * 2, 30), Skirmish.NameOf(plan), () => fight.Plans[me] = plan, on: fight.Plans[me] == plan);
            y += 34;
        }
        y += 6;
        for (var i = 0; i < about.Count; i++) font.Draw(renderer, _font, about[i], new Vector2(corner.X + pad, y + i * line), Paper);
        y += 3 * line + 8;
        font.Draw(renderer, _font, "Fall back when", new Vector2(corner.X + pad, y), Faded);
        y += line;
        var x = corner.X + pad;
        foreach (var (resolve, label) in new[] { (Resolve.Careful, "Hurt"), (Resolve.Steady, "Beaten"), (Resolve.LastMan, "Never") })
        {
            Button(renderer, new Vector2(x, y), new Vector2(84, 28), label, () => fight.Resolves[me] = resolve, on: fight.Resolves[me] == resolve);
            x += 89;
        }
        y += 34;
        var lost = Wrap(font, fight.Resolves[me] is Resolve.LastMan ? "They fight until nobody is left standing" : $"When {Rules.Percent(1 - Rules.GivesUpAt(fight.Resolves[me]))} of your strength is dead or running", wide - pad * 2);
        for (var i = 0; i < lost.Count; i++) font.Draw(renderer, _font, lost[i], new Vector2(corner.X + pad, y + i * line), Faded);

        // Right: what the formation gives, and what is known.
        var notes = new List<(string Text, Vector4 Color)>();
        foreach (var bond in new[] { Bond.Line, Bond.Overwatch, Bond.Spotters, Bond.Escort })
        {
            var count = fight.Squads.Count(s => s.Side == me && s.Bonds.HasFlag(bond));
            notes.Add((count > 0 ? $"{Skirmish.NameOf(bond)}: {count} squad{(count == 1 ? "" : "s")}" : Skirmish.NameOf(bond), count > 0 ? new(0.98f, 0.78f, 0.28f, 1) : Faded));
            foreach (var t in Wrap(font, Skirmish.About(bond), wide - pad * 2 - 12)) notes.Add(("  " + t, count > 0 ? Paper : Dim));
        }
        notes.Add(("", Paper));
        foreach (var t in Wrap(font, $"{b.Sides[1 - me].Name} is setting up too. You will not see how until you press Play", wide - pad * 2)) notes.Add((t, Bad));
        if (_hoveredPlace is { } hot)
        {
            notes.Add(("", Paper));
            var at = fight.SlotAt(me, hot.Column, hot.Row);
            var who = fight.InSlot(me, hot.Column, hot.Row);
            notes.Add((who is null ? "Empty place" : $"{Kind(who)}, {who.Men / (who.Flies ? Rules.Of(who.Kind).Crew : 1):0}{(who.Flies ? "" : " men")}", Paper));
            foreach (var t in Wrap(font, GroundAt(fight, at), wide - pad * 2)) notes.Add((t, Faded));
        }
        var tall = 46 + notes.Count * line + 8;
        corner = new Vector2(w - 20 - wide, 150);
        Block(renderer, corner, new Vector2(wide, tall));
        big.Draw(renderer, _font, "Formation", corner + new Vector2(pad, 4), Paper);
        for (var i = 0; i < notes.Count; i++) font.Draw(renderer, _font, notes[i].Text, corner + new Vector2(pad, 46 + i * line), notes[i].Color);

        // Bottom: the reserve, and off we go.
        var reserves = fight.ReservesOf(me).ToArray();
        var held = Held;
        var can = fight.PlacedCount(me) < fight.MostPlaced;
        var tell = held is null ? "Drag squads to rearrange them, or click a squad and then a place" : held.IsReserve && !can ? "The field is full: click a squad to swap with" : $"{Kind(held)} picked up: click a place";
        var each = Math.Min(116f, (w - 560f) / Math.Max(1, reserves.Length));
        var room = Math.Max(1, reserves.Length) * each + 4;
        var placed = $"On the field {fight.PlacedCount(me)} of {fight.MostPlaced}. {(reserves.Length == 0 ? "No reserves: drag a squad here to keep it back" : "In reserve:")}";
        size = new Vector2(Math.Max(room + 24, Math.Max(font.Measure(tell), font.Measure(placed)) + 28), 112);
        corner = new Vector2(MathF.Round((w - size.X) / 2) - 100, h - 20 - size.Y);
        Block(renderer, corner, size);
        font.Draw(renderer, _font, tell, corner + new Vector2(14, 6), Paper);
        font.Draw(renderer, _font, placed, corner + new Vector2(14, 28), Faded);
        x = corner.X + 14;
        foreach (var s in reserves)
        {
            DrawCard(renderer, s, new Vector2(x, corner.Y + 52), () => { _squads.Clear(); _squads.Add(s); }, held == s, each - 4);
            x += each;
        }
        var right = corner.X + size.X + 8;
        Button(renderer, new Vector2(right, corner.Y), new Vector2(190, 50), "Play", () => Run(_speed), on: true);
        Button(renderer, new Vector2(right, corner.Y + 56), new Vector2(93, 26), "Auto-resolve", () => _campaign.Settle(b));
        if (Button(renderer, new Vector2(right + 97, corner.Y + 56), new Vector2(93, 26), "Fall back", () => _campaign.FallBack(b, me))) DrawTip(renderer, GivingUp(b, me), right + 190, corner.Y - 8);
        Button(renderer, new Vector2(right, corner.Y + 86), new Vector2(190, 26), "Arrange for this plan", () => { _squads.Clear(); fight.Arrange(me); });
    }

    private static string GroundAt(Skirmish fight, Vector2 at)
    {
        foreach (var p in fight.Patches)
            if (p.Holds(at)) return p.Kind switch { PatchKind.Woods => "In woods: infantry hides here and ambushes, vehicles crawl", PatchKind.Ruins => "In ruins: much harder to hit", _ => "At the fort: it helps every squad of its owner" };
        if (fight.InCity(at)) return "In town: infantry takes over whole blocks, vehicles keep to the streets";
        return fight.OnRoad(at) ? "On the interstate: moves faster" : fight.InRiver(at) ? "In the river: slow and exposed" : "Open ground";
    }

    private void Begin(Battle b)
    {
        _squads.Clear();
        _hoveredPlace = null;
        _campaign.Begin(b);
        Watch(b);
    }

    private void DrawCard(Renderer renderer, Squad s, Vector2 box, Action? press, bool on, float wide)
    {
        var font = HudFont.Size17;
        var off = s.IsGone || s.IsRouting;
        if (press is not null) Button(renderer, box, new Vector2(wide, 52), "", press, on);
        else HudFont.Panel(renderer, _font, box, new Vector2(wide, 52), Bright, layer: 1);
        var count = s.Men / (s.Flies ? Rules.Of(s.Kind).Crew : 1); // aircraft are counted, not their crews
        font.Draw(renderer, _font, Kind(s), box + new Vector2(8, 2), off ? Dim : Paper, layer: 3);
        font.Draw(renderer, _font, s.IsGone ? "left the field" : s.IsRouting ? "running" : s.IsReserve ? $"{count:0} waiting" : $"{count:0} {(s.IsHidden ? "hidden" : s.Block >= 0 ? "in block" : s.Target is not null ? "firing" : s.IsMoving ? "moving" : "")}", box + new Vector2(8, 20), off ? Dim : Faded, layer: 3);
        HudFont.Panel(renderer, _font, box + new Vector2(8, 40), new Vector2(wide - 16, 4), Ink, layer: 2);
        HudFont.Panel(renderer, _font, box + new Vector2(8, 40), new Vector2((wide - 16) * s.Men / s.StartMen, 4), MapView.ColorOf(s.Army.Faction), layer: 3);
        HudFont.Panel(renderer, _font, box + new Vector2(8, 46), new Vector2(wide - 16, 3), Ink, layer: 2);
        if (!off) HudFont.Panel(renderer, _font, box + new Vector2(8, 46), new Vector2((wide - 16) * Math.Max(0, s.Morale) / 100f, 3), MoraleColor(s.Morale), layer: 3);
    }

    /// <summary>During the fight: how the squads are doing, and the two decisions left.</summary>
    private void DrawFight(Renderer renderer, Battle b, Skirmish fight, int me, int w, int h)
    {
        var font = HudFont.Size17;
        var mine = fight.Squads.Where(s => s.Side == me && !s.IsReserve).ToArray();
        var each = Math.Min(116f, (w - 60f) / Math.Max(1, mine.Length));
        var x = MathF.Round((w - mine.Length * each + 4) / 2);
        Block(renderer, new Vector2(x - 8, h - 80), new Vector2(mine.Length * each + 12, 68));
        foreach (var s in mine)
        {
            DrawCard(renderer, s, new Vector2(x, h - 72), null, false, each - 4);
            x += each;
        }
        var why = fight.CannotReinforce(me);
        var waiting = fight.ReservesOf(me).ToArray();
        var label = waiting.Length == 0 ? "No reserves left" : why ?? $"Send in reserves ({waiting.Length} left):";
        var labelWidth = Math.Max(210, font.Measure(label));
        var plan = $"Plan: {Skirmish.NameOf(fight.Plans[me]).ToLowerInvariant()}";
        var size = new Vector2(font.Measure(plan) + labelWidth + 3 * 84 + 130 + 60, 46);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), h - 132);
        Block(renderer, corner, size);
        font.Draw(renderer, _font, plan, corner + new Vector2(14, 13), Faded);
        x = corner.X + font.Measure(plan) + 36;
        font.Draw(renderer, _font, label, new Vector2(x, corner.Y + 13), why is null ? Paper : Dim);
        x += labelWidth + 10;
        // Once a squad has run, the buttons glow on and off: help is waiting.
        var glow = why is null && mine.Any(s => s.IsRouting || s.IsGone) ? 0.5f + 0.5f * MathF.Sin((float)_seconds * 5) : 0;
        foreach (var (lane, name) in new[] { (Lane.Left, "Left"), (Lane.Center, "Center"), (Lane.Right, "Right") })
        {
            if (glow > 0) HudFont.Panel(renderer, _font, new Vector2(x - 3, corner.Y + 5), new Vector2(86, 36), new Vector4(0.98f, 0.78f, 0.28f, glow), layer: 1);
            Button(renderer, new Vector2(x, corner.Y + 8), new Vector2(80, 30), name, why is null ? () => fight.Reinforce(me, lane) : null);
            x += 84;
        }
        if (Button(renderer, new Vector2(x + 14, corner.Y + 8), new Vector2(104, 30), "Retreat", () => _campaign.FallBack(b, me))) DrawTip(renderer, GivingUp(b, me), x + 118, corner.Y - 8);
    }

    /// <summary>What calling the army back means, which depends on who attacks and what else it holds here.</summary>
    private string GivingUp(Battle b, int me)
    {
        var county = _campaign.CountyOf(b.Province);
        var stays = me == 1 ? county.Owner == _campaign.Player : county.Zones.Any(z => z != b.Zone && z.Owner == _campaign.Player);
        return (me == 1 ? "Gives up the attack. " : $"Gives up {b.Zone.Name}. ")
            + (stays ? "Your army regroups in the zones you still hold here. " : $"Your army leaves {b.Province.Name} County. ")
            + (b.Skirmish.HasBegun ? "Squads under fire lose men as they turn away" : "Nobody is lost, but the enemy does not need to rest");
    }

    /// <summary>A few lines that explain a button, above it and up to its right edge.</summary>
    private void DrawTip(Renderer renderer, string text, float right, float bottom)
    {
        var font = HudFont.Size17;
        const float wide = 330;
        var lines = Wrap(font, text, wide - 24);
        var corner = new Vector2(right - wide, bottom - lines.Count * (font.Height + 2) - 14);
        HudFont.Panel(renderer, _font, corner, new Vector2(wide, bottom - corner.Y), PanelColor, layer: 3);
        for (var i = 0; i < lines.Count; i++) font.Draw(renderer, _font, lines[i], corner + new Vector2(12, 7 + i * (font.Height + 2)), Paper, layer: 4);
    }
}
