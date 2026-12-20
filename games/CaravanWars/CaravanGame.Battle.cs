using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>Battles on the map: zoom in and there they are. This part finds them, shows them and reports on them.</summary>
public sealed partial class CaravanGame
{
    private BattleView _battles = null!;
    /// <summary>The squad picked up while planning: one or none. A set, because that is what drawing a battle takes.</summary>
    private readonly HashSet<Squad> _squads = new();
    private Battle? _known;
    /// <summary>The pointer is dragging something across the field, not clicking.</summary>
    private bool _dragging;
    private float _clock;

    /// <summary>The player's battle, if there is one: first of all one that waits for a plan.</summary>
    private Battle? MyBattle => _campaign.Player is { } me ? _campaign.Planning ?? _campaign.Battles.FirstOrDefault(b => b.SideOf(me) >= 0) : null;

    /// <summary>The player's battle when the camera is close to it, or while it is being planned. Then the screen is about nothing else.</summary>
    private Battle? Viewing => MyBattle is { } b && (b == _campaign.Planning || (_camera.Distance < 60 && Vector2.Distance(_camera.Focus, b.Zone.Center) < b.Skirmish.Field.Half.X * b.Scale + 4)) ? b : null;

    private void TryBattle(bool inCity)
    {
        Lead(_campaign.Factions.First(f => f.Id == "nashville"));
        _firstStepsSeen = true;
        _campaign.StageBattle(_campaign.Player!, inCity);
        _campaign.Advance(0.01);
        _selected = _campaign.Planning?.Province;
    }

    private Ground GroundOf(Battle b) => _view.GroundOf(b, b == MyBattle || b == _visiting ? _camera.Distance : 100);

    /// <summary>See a battle from behind the player's own line.</summary>
    private void LookAt(Battle b, float distance, float back)
    {
        var ahead = _campaign.Player is null || b.SideOf(_campaign.Player) == 1 ? -b.From : b.From;
        _camera.MoveTo(Aim(b, b.Zone.Center - ahead * back, ahead), distance, MathF.Atan2(ahead.X, ahead.Y));
    }

    /// <summary>The camera looks at height 0, so to get a place on raised land in the middle it has to look past it.</summary>
    private Vector2 Aim(Battle b, Vector2 place, Vector2 ahead) => place + ahead * (_view.Heights[b.Province.Index] / MathF.Tan(_camera.Pitch));

    /// <summary>Behind the player's own places, far enough back that the panels at the sides cover none.</summary>
    private void LookAtPlaces(Battle b)
    {
        const float back = 10;
        var (w, h) = _renderer.Viewport;
        var side = b.SideOf(_campaign.Player!);
        var corner = Vector2.Abs(b.Skirmish.SlotAt(side, 0, Skirmish.Rows - 1)) * b.Scale + new Vector2(3);
        var room = Math.Max(150f, w / 2f - PlanPanel - 20);
        var depth = corner.X * h / 2 / (room * MathF.Tan(_renderer.Camera.FieldOfViewY / 2));
        LookAt(b, depth + (corner.Y - back) * 0.8f + _view.Heights[b.Province.Index] * 0.6f, back);
    }

    /// <summary>The best seat for a fight that is under way. City streets want a closer look.</summary>
    private void Watch(Battle b)
    {
        if (b.Skirmish.IsCity) LookAt(b, 28 * b.Skirmish.Field.Shrink, b.Skirmish.Field.TownMiddle.Y * b.Scale);
        else LookAt(b, 27, 2);
        _watched = null;
        _following = true;
    }

    /// <summary>The camera keeps the fighting in the middle until the player moves it.</summary>
    private bool _following;
    /// <summary>The place on the field it looks at now.</summary>
    private Vector2? _watched;

    private void FollowFight(Battle b, float seconds)
    {
        if (!_following || b.Skirmish is not { HasBegun: true } fight) return;
        var me = _campaign.Player is { } p ? b.SideOf(p) : -1;
        var seen = fight.Squads.Where(s => s.IsActive && (s.Side == me || me < 0 || !s.IsHidden)).ToArray(); // not towards an ambush the player cannot know of
        var busy = seen.Where(s => s.Target is not null).ToArray();
        if (busy.Length > 0) seen = busy;
        if (seen.Length == 0) return;
        var (min, max) = (seen.Select(s => s.Position).Aggregate(Vector2.Min), seen.Select(s => s.Position).Aggregate(Vector2.Max));
        var t = 1 - MathF.Exp(-1.2f * seconds);
        _watched = Vector2.Lerp(_watched ?? (min + max) / 2, (min + max) / 2, t);
        // Far enough back for all of them, but near enough to see every soldier.
        var reach = (max - min) / 2 * b.Scale;
        var distance = Math.Clamp(14 + Math.Max(reach.X * 1.5f, reach.Y * 2.5f), 24 * fight.Field.Shrink, 41 * fight.Field.Shrink);
        var ahead = new Vector2(MathF.Sin(_camera.Yaw), MathF.Cos(_camera.Yaw));
        _camera.MoveTo(Aim(b, b.ToMap(_watched.Value), ahead), _camera.Distance > 70 ? distance : float.Lerp(_camera.Distance, distance, t)); // still on its way there: go on
    }

    private void UpdateBattles(float seconds)
    {
        if (!_paused) _clock += seconds * _speed;
        var now = MyBattle;
        if (now is not null) FollowFight(now, seconds);
        if (now == _known) return;
        _squads.Clear();
        if (_known is { Outcome: not null } over)
        {
            _result = ResultOf(over);
            // Step back from the empty field to see what it changed.
            if (_camera.Distance < 60 && Vector2.Distance(_camera.Focus, over.Zone.Center) < 40) _camera.MoveTo(over.Zone.Center, 150, NorthUp);
        }
        _known = now;
        if (now is null) return;
        if (now == _campaign.Planning) _result = null;
        Log.Info($"Battle: {now.Zone.Name}, {now.Skirmish.Squads.Count} squads");
        if (now == _campaign.Planning) LookAtPlaces(now);
    }

    private void DrawBattles3D()
    {
        var mine = MyBattle;
        foreach (var b in _campaign.Battles)
        {
            var me = _campaign.Player is { } p ? b.SideOf(p) : -1;
            _battles.Draw(b.Skirmish, GroundOf(b), _squads, _clock, s => s.Side == me || (b.Skirmish.HasBegun && (me < 0 || !s.IsHidden)));
        }
        if (_campaign.Planning is { } plan) _battles.DrawPlan(plan.Skirmish, GroundOf(plan), plan.SideOf(_campaign.Player!), _hoveredPlace, _clock);
    }

    // --- Screen.

    /// <summary>How the last battle ended, until the player closes it.</summary>
    private (string Title, Vector4 Color, List<string> Lines)? _result;

    private (string, Vector4, List<string>) ResultOf(Battle b)
    {
        var me = _campaign.Player!;
        var won = b.Victor == b.Sides[b.SideOf(me)];
        var county = _campaign.CountyOf(b.Province);
        var where = $"{b.Province.Name} County";
        var lines = b.Outcome!.Split(". ").SelectMany(s => Wrap(HudFont.Size17, s, 420)).ToList();
        var army = _campaign.Armies.FirstOrDefault(a => a.Faction == me && a.Province == b.Province && !a.IsRetreating);
        var held = county.Zones.Count(z => z.Owner == me);
        if (county.Zones.Count > 1 && held > 0) lines.Add($"You hold {(held == county.Zones.Count ? "all" : held)} of {county.Zones.Count} zones in {where}");
        // What comes next.
        var regroup = $"after {Campaign.RegroupDays:0} days to regroup";
        lines.AddRange(Wrap(HudFont.Size17, b.Victor is null ? "Both sides stand down"
            : army is null ? held > 0 ? "Your army is gone from here, so the zones you hold will not last" : $"You have no army left in {where}"
            : won && _campaign.NextZone(county, me) is { } next ? $"Next: {next.Name}, {regroup}"
            : won && held == county.Zones.Count ? $"{where} is yours"
            : won ? "Your army stays on guard"
            : $"Next: they come again, {regroup}. Recruit or bring another army", 420));
        return b.Victor is null ? ($"{b.Zone.Name}: called off", Paper, lines) : won ? ($"Victory at {b.Zone.Name}", Gain, lines) : ($"Defeat at {b.Zone.Name}", Bad, lines);
    }

    private void DrawResult(Renderer renderer, int w)
    {
        if (_result is not var (title, color, lines)) return;
        var big = HudFont.Size32;
        var font = HudFont.Size17;
        var size = new Vector2(Math.Max(460, big.Measure(title) + 40), 100 + lines.Count * (font.Height + 2));
        var corner = new Vector2(MathF.Round((w - size.X) / 2), 110);
        Block(renderer, corner, size);
        HudFont.Panel(renderer, _font, corner, new Vector2(size.X, 3), color, layer: 1);
        big.Draw(renderer, _font, title, corner + new Vector2(20, 8), color);
        for (var i = 0; i < lines.Count; i++) font.Draw(renderer, _font, lines[i], corner + new Vector2(20, 50 + i * (font.Height + 2)), Paper);
        Button(renderer, corner + new Vector2(size.X - 120, size.Y - 40), new Vector2(100, 28), "Close", () => _result = null);
    }

    /// <summary>On the wide map: there is a battle, and the way to it.</summary>
    private void DrawBattleNote(Renderer renderer, int w)
    {
        if (MyBattle is not { } b) return;
        var font = HudFont.Size17;
        var me = b.SideOf(_campaign.Player!);
        var text = $"Battle for {b.Zone.Name}: your {b.MenOf(me):N0} against {b.MenOf(1 - me):N0}";
        var size = new Vector2(font.Measure(text) + 150, 40);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), 66);
        Block(renderer, corner, size);
        font.Draw(renderer, _font, text, corner + new Vector2(14, 10), Paper);
        Button(renderer, corner + new Vector2(size.X - 118, 6), new Vector2(110, 28), "Show battle", () => Watch(b), on: true);
    }

    private static Vector4 MoraleColor(float m) => m > 60 ? new(0.50f, 0.76f, 0.36f, 1) : m > 35 ? new(0.95f, 0.76f, 0.30f, 1) : new(0.92f, 0.34f, 0.24f, 1);

    /// <summary>Two thin bars over each squad: how many are left, and their morale.</summary>
    private void DrawSquadBars(Renderer renderer, Battle b, int w, int h)
    {
        var ground = GroundOf(b);
        var font = HudFont.Size17;
        var me = _campaign.Player is { } p ? b.SideOf(p) : -1;
        var seen = b.Skirmish.Squads.Where(s => s.IsOnField && (s.Side == me || me < 0 || (b.Skirmish.HasBegun && !s.IsHidden))).ToArray();
        if (_camera.Distance > 70)
        {
            // Too small for squads: one bar for each side.
            foreach (var side in seen.GroupBy(s => s.Side))
            {
                var middle = ground.At(side.Select(_battles.Where).Aggregate(Vector2.Add) / side.Count());
                if (!renderer.Camera.IsInFront(middle)) continue;
                var spot = renderer.Camera.WorldToScreen(middle, w, h);
                var left = new Vector2(MathF.Round(spot.X - 35), MathF.Round(spot.Y - 40));
                HudFont.Panel(renderer, _font, left - Vector2.One, new Vector2(72, 9), Ink, layer: -2);
                HudFont.Panel(renderer, _font, left, new Vector2(70 * Math.Min(1, side.Sum(s => s.Men) / side.Sum(s => s.StartMen)), 7), MapView.ColorOf(b.Sides[side.Key]), layer: -1);
            }
            return;
        }
        var notes = new List<(int Weight, string Text, Vector4 Color, Vector2 Corner)>();
        foreach (var s in seen)
        {
            var top = ground.At(_battles.Where(s)) + new Vector3(0, ground.FlagSize * 5.8f + (s.Block >= 0 ? 1.1f * ground.Shrink : 0), 0);
            if (!renderer.Camera.IsInFront(top)) continue;
            var at = renderer.Camera.WorldToScreen(top, w, h);
            var wide = ground.IsNear ? 46f : 34f;
            var corner = new Vector2(MathF.Round(at.X - wide / 2), MathF.Round(at.Y - 12));
            HudFont.Panel(renderer, _font, corner - Vector2.One, new Vector2(wide + 2, 11), Ink, layer: -2);
            HudFont.Panel(renderer, _font, corner, new Vector2(wide * Math.Min(1, s.Men / s.StartMen), 5), MapView.ColorOf(s.Army.Faction), layer: -1);
            HudFont.Panel(renderer, _font, corner + new Vector2(0, 6), new Vector2(wide * Math.Max(0, s.Morale) / 100f, 3), MoraleColor(s.Morale), layer: -1);
            (int, string, Vector4)? note = s.IsRouting ? (0, "Routed", Paper) : s.IsFlanked ? (1, "Flanked!", new(1, 0.62f, 0.36f, 1)) : s.IsAmbushing ? (2, "Ambush!", new(0.72f, 0.92f, 0.45f, 1)) : s.IsHidden ? (3, "Hidden", Paper) : null;
            if (note is var (weight, text, color)) notes.Add((weight, text, color, corner + new Vector2((wide - font.Measure(text)) / 2, -font.Height)));
        }
        // Where squads crowd together, only the worst news is written.
        var written = new List<(Vector2 Corner, Vector2 Size)>();
        foreach (var (_, text, color, corner) in notes.OrderBy(n => n.Weight))
        {
            var size = new Vector2(font.Measure(text), font.Height);
            if (written.Any(o => MathF.Abs(o.Corner.X - corner.X) < (o.Size.X + size.X) / 2 + 4 && MathF.Abs(o.Corner.Y - corner.Y) < size.Y)) continue;
            written.Add((corner, size));
            font.Draw(renderer, _font, text, corner + Vector2.One, Ink, layer: -1);
            font.Draw(renderer, _font, text, corner, color, layer: 0);
        }
    }

    /// <summary>Names, strength and a tug-of-war bar across the top.</summary>
    private void DrawSides(Renderer renderer, Battle b, int w)
    {
        var big = HudFont.Size32;
        var font = HudFont.Size17;
        var wide = Math.Min(700f, w - 880f);
        wide = Math.Max(400f, wide);
        var corner = new Vector2(MathF.Round((w - wide) / 2) - 40, 16);
        Block(renderer, corner, new Vector2(wide, 78));
        var me = b.SideOf(_campaign.Player!);
        for (var k = 0; k < 2; k++)
        {
            var side = k == 0 ? me : 1 - me;
            var color = Vector4.Lerp(MapView.ColorOf(b.Sides[side]), Vector4.One, 0.35f);
            var name = b.Sides[side].Name;
            big.Draw(renderer, _font, name, corner + new Vector2(k == 0 ? 16 : wide - 16 - big.Measure(name), 2), color);
            var men = $"{b.MenOf(side):N0}";
            font.Draw(renderer, _font, men, corner + new Vector2(k == 0 ? 16 : wide - 16 - font.Measure(men), 36), Faded);
        }
        // Counted the way the attacker goes: the one it needs next after those it holds.
        var zones = _campaign.CountyOf(b.Province).Zones;
        var what = (zones.Count > 1 ? $"{b.Zone.Name}, zone {Math.Min(zones.Count, zones.Count(z => z.Owner == b.Sides[1]) + 1)} of {zones.Count}" : $"Battle for {b.Zone.Name}")
            + (b == _campaign.Planning ? "" : $", day {(int)(_campaign.Days - b.StartDay) + 1}");
        font.Draw(renderer, _font, what, corner + new Vector2((wide - font.Measure(what)) / 2, 36), Paper);
        var (a, e) = ((float)b.MenOf(me), (float)b.MenOf(1 - me));
        var share = a + e < 1 ? 0.5f : a / (a + e);
        HudFont.Panel(renderer, _font, corner + new Vector2(16, 60), new Vector2(wide - 32, 8), MapView.ColorOf(b.Sides[1 - me]), layer: 1);
        HudFont.Panel(renderer, _font, corner + new Vector2(16, 60), new Vector2((wide - 32) * share, 8), MapView.ColorOf(b.Sides[me]), layer: 2);
    }

    /// <summary>How battles work, and a way to see one at once, on the first screen.</summary>
    private void DrawBattleIntro(Renderer renderer, Vector2 corner, float wide)
    {
        var font = HudFont.Size17;
        font.Draw(renderer, _font, "Battles: the world waits while you place squads and pick a plan.", corner + new Vector2(0, 2), Faded);
        font.Draw(renderer, _font, "Then press Play, and your officers fight it out on the map.", corner + new Vector2(0, 24), Faded);
        font.Draw(renderer, _font, "Try one now:", new Vector2(corner.X + wide - 214, corner.Y + 2), Faded);
        Button(renderer, new Vector2(corner.X + wide - 214, corner.Y + 24), new Vector2(104, 28), "In the open", () => TryBattle(false));
        Button(renderer, new Vector2(corner.X + wide - 106, corner.Y + 24), new Vector2(106, 28), "In a city", () => TryBattle(true));
    }
}
