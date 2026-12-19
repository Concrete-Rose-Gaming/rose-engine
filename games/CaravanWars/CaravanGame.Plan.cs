using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>Planned battles: set the formation and the plan, then watch, send reserves and call a retreat.</summary>
public sealed partial class CaravanGame
{
    private (int Column, int Row)? _hoveredPlace;

    /// <summary>The squad picked up, to be put somewhere.</summary>
    private Squad? Held => Field is not null && !_fieldBegun && _squads.Count == 1 ? _squads.First() : null;

    /// <summary>Without scouts only the enemy's front row shows until the fight starts.</summary>
    private bool Seen(Squad s) => Field is not { Skirmish: { } fight } b || _fieldBegun || b.SideOf(_campaign.Player!) is var me && (s.Side == me || fight.Scouted[me] || s.Slot?.Row == 0);

    private (int Column, int Row)? PlaceAt(Vector2 pointer, int w, int h)
    {
        if (Field is not { Skirmish: { } fight } b) return null;
        var ray = _renderer.Camera.ScreenToRay(pointer, w, h);
        if (!ray.TryHitHeight(0, out var far)) return null;
        var hit = ray.At(far);
        var side = b.SideOf(_campaign.Player!);
        for (var row = 0; row < Skirmish.Rows; row++)
            for (var column = 0; column < Skirmish.Columns; column++)
            {
                var off = fight.SlotAt(side, column, row) - new Vector2(hit.X, hit.Z);
                if (MathF.Abs(off.X) < 52 && MathF.Abs(off.Y) < 33) return (column, row);
            }
        return null;
    }

    /// <summary>Drag a squad from place to place, or click it and then a place.</summary>
    private void PickPlaces(Vector2 from, Vector2 to, int w, int h)
    {
        if (_fieldBegun || Field is not { Skirmish: { } fight } b) return;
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

    private void RenderField(Renderer renderer, int w, int h)
    {
        var b = Field!;
        var fight = b.Skirmish!;
        var me = b.SideOf(_campaign.Player!);
        _battles.DrawLand();
        _battles.Draw(fight, GroundOf(b), _squads, _clock, Seen);
        if (!_fieldBegun) _battles.DrawPlan(fight, GroundOf(b), me, _hoveredPlace, _clock);
        if (w == 0) return;
        _hoveredPlace = !_fieldBegun && _input.HasPointer && !OverPanel(_input.Pointer) ? PlaceAt(_input.Pointer, w, h) : null;
        ClearUi();
        DrawSquadBars(renderer, b, w, h);
        DrawSides(renderer, b, w);
        if (_fieldBegun) DrawFight(renderer, b, fight, me, w, h);
        else DrawPlanning(renderer, b, fight, me, w, h);
        if (b.Winner is not { } winner) return;
        var how = fight.FellBack == me ? "Your army falls back" : fight.FellBack is not null ? "They fall back. Victory" : winner == me ? "Victory" : "Defeat";
        Ask(renderer, w, $"{how}. {b.Sides[0].Name} lost {Math.Max(0, b.StartMen[0] - b.MenOf(0)):N0}, {b.Sides[1].Name} lost {Math.Max(0, b.StartMen[1] - b.MenOf(1)):N0}", ("Back to the map", () => _campaign.EndField()));
    }

    private static string Kind(Squad s) => s.Kind == UnitKind.Trucks ? "Gun trucks" : s.Kind.ToString();

    private void DrawPlanning(Renderer renderer, Battle b, Skirmish fight, int me, int w, int h)
    {
        var font = HudFont.Size17;
        var big = HudFont.Size32;
        var line = font.Height + 4;
        const float wide = 290, pad = 14;

        // Left: the plan.
        var about = Wrap(font, Skirmish.About(fight.Plans![me]), wide - pad * 2);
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
        var lost = Wrap(font, fight.Resolves[me] switch { Resolve.Careful => "After losing a third of your strength", Resolve.Steady => "After losing most of your strength", _ => "They fight until nobody is left standing" }, wide - pad * 2);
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
        var unseen = fight.Squads.Count(s => s.Side != me && !Seen(s));
        foreach (var t in Wrap(font, unseen == 0 ? "Your scouts see their whole formation" : $"{unseen} of their squads are out of sight. Rangers in your army would scout them", wide - pad * 2)) notes.Add((t, unseen == 0 ? Gain : Bad));
        if (_hoveredPlace is { } hot)
        {
            notes.Add(("", Paper));
            var at = fight.SlotAt(me, hot.Column, hot.Row);
            var who = fight.InSlot(me, hot.Column, hot.Row);
            notes.Add((who is null ? "Empty place" : $"{Kind(who)}, {who.Men:0} men", Paper));
            notes.Add((GroundAt(fight, at), Faded));
        }
        var tall = 46 + notes.Count * line + 8;
        corner = new Vector2(w - 20 - wide, 110);
        Block(renderer, corner, new Vector2(wide, tall));
        big.Draw(renderer, _font, "Formation", corner + new Vector2(pad, 4), Paper);
        for (var i = 0; i < notes.Count; i++) font.Draw(renderer, _font, notes[i].Text, corner + new Vector2(pad, 46 + i * line), notes[i].Color);

        // Bottom: the reserve, and off we go.
        var reserves = fight.ReservesOf(me).ToArray();
        var held = Held;
        var can = fight.PlacedCount(me) < Skirmish.MostPlaced;
        var tell = held is null ? "Drag squads to rearrange them, or click a squad and then a place" : held.IsReserve && !can ? "The field is full: click a squad to swap with" : $"{Kind(held)} picked up: click a place";
        var room = Math.Max(1, reserves.Length) * 100f + 4;
        size = new Vector2(Math.Max(room + 24, font.Measure(tell) + 28), 112);
        corner = new Vector2(MathF.Round((w - size.X) / 2) - 100, h - 20 - size.Y);
        Block(renderer, corner, size);
        font.Draw(renderer, _font, tell, corner + new Vector2(14, 6), Paper);
        font.Draw(renderer, _font, $"On the field {fight.PlacedCount(me)} of {Skirmish.MostPlaced}. {(reserves.Length == 0 ? "No reserves: drag a squad here to keep it back" : "In reserve:")}", corner + new Vector2(14, 28), Faded);
        x = corner.X + 14;
        foreach (var s in reserves)
        {
            DrawCard(renderer, s, new Vector2(x, corner.Y + 52), () => { _squads.Clear(); _squads.Add(s); }, held == s);
            x += 100;
        }
        var right = corner.X + size.X + 8;
        Button(renderer, new Vector2(right, corner.Y), new Vector2(190, 50), "Begin the battle", () => Begin(fight), on: true);
        Button(renderer, new Vector2(right, corner.Y + 56), new Vector2(93, 26), "Auto-resolve", () => { Begin(fight); _campaign.SettleField(); });
        Button(renderer, new Vector2(right + 97, corner.Y + 56), new Vector2(93, 26), "Fall back", () => _campaign.EndField());
        Button(renderer, new Vector2(right, corner.Y + 86), new Vector2(190, 26), "Arrange for this plan", () => { _squads.Clear(); fight.Arrange(me); });
    }

    private static string GroundAt(Skirmish fight, Vector2 at)
    {
        foreach (var p in fight.Patches)
            if (p.Holds(at)) return p.Kind switch { PatchKind.Hill => "On a hill: shoots 25% farther", PatchKind.Woods => "In woods: harder to hit, slower", PatchKind.Ruins => "In ruins: much harder to hit", _ => "In the fort: very hard to hit" };
        return "Open ground";
    }

    private void Begin(Skirmish fight)
    {
        _squads.Clear();
        _hoveredPlace = null;
        _fieldBegun = true;
        _fieldCamera.MoveTo(_fieldCamera.Focus * 0.5f, 430);
        fight.Begin();
    }

    private void DrawCard(Renderer renderer, Squad s, Vector2 box, Action? press, bool on)
    {
        var font = HudFont.Size17;
        const float wide = 96;
        var off = s.IsGone || s.IsRouting;
        if (press is not null) Button(renderer, box, new Vector2(wide, 52), "", press, on);
        else HudFont.Panel(renderer, _font, box, new Vector2(wide, 52), Bright, layer: 1);
        font.Draw(renderer, _font, Kind(s), box + new Vector2(8, 2), off ? Dim : Paper, layer: 3);
        font.Draw(renderer, _font, s.IsGone ? "left the field" : s.IsRouting ? "running" : s.IsReserve ? $"{s.Men:0} waiting" : $"{s.Men:0} {(s.Target is not null ? "firing" : s.IsMoving ? "moving" : "")}", box + new Vector2(8, 20), off ? Dim : Faded, layer: 3);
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
        var each = Math.Min(100f, (w - 60f) / Math.Max(1, mine.Length));
        var x = MathF.Round((w - mine.Length * each + 4) / 2);
        Block(renderer, new Vector2(x - 8, h - 80), new Vector2(mine.Length * each + 12, 68));
        foreach (var s in mine)
        {
            DrawCard(renderer, s, new Vector2(x, h - 72), null, false);
            x += each;
        }
        if (b.Winner is not null) return;
        var why = fight.CannotReinforce(me);
        var waiting = fight.ReservesOf(me).ToArray();
        var label = waiting.Length == 0 ? "No reserves left" : why ?? $"Send in reserves ({waiting.Length} left):";
        var labelWidth = Math.Max(210, font.Measure(label));
        var plan = $"Plan: {Skirmish.NameOf(fight.Plans![me]).ToLowerInvariant()}";
        var size = new Vector2(font.Measure(plan) + labelWidth + 3 * 84 + 130 + 60, 46);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), h - 132);
        Block(renderer, corner, size);
        font.Draw(renderer, _font, plan, corner + new Vector2(14, 13), Faded);
        x = corner.X + font.Measure(plan) + 36;
        font.Draw(renderer, _font, label, new Vector2(x, corner.Y + 13), why is null ? Paper : Dim);
        x += labelWidth + 10;
        foreach (var (lane, name) in new[] { (Lane.Left, "Left"), (Lane.Center, "Center"), (Lane.Right, "Right") })
        {
            Button(renderer, new Vector2(x, corner.Y + 8), new Vector2(80, 30), name, why is null ? () => fight.Reinforce(me, lane) : null);
            x += 84;
        }
        Button(renderer, new Vector2(x + 14, corner.Y + 8), new Vector2(104, 30), "Retreat", _campaign.RetreatFromField);
    }
}
