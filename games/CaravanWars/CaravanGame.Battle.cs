using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>Everything about battles on screen: squads on the map, the separate battlefield, and the battle window.</summary>
public sealed partial class CaravanGame
{
    private static readonly (BattleStyle Style, string Name, string About)[] Styles =
    [
        (BattleStyle.Map, "On the map", "Squads fight where the armies meet. You can command each one, and armies need supply lines"),
        (BattleStyle.Field, "Battlefield", "The map waits while you command every soldier on a field of their own"),
        (BattleStyle.Front, "Battle window", "Fronts, reserves, bonuses and dice. You pick the tactic, the numbers do the rest"),
    ];

    private BattleView _battles = null!;
    private readonly StrategyCamera _fieldCamera = new() { MinDistance = 45, MaxDistance = 900, NearPitch = 0.26f, FarPitch = 0.80f };
    private readonly HashSet<Squad> _squads = new();
    private Battle? _fieldShown, _closed;
    private bool _fieldBegun, _boxing, _frontShown;
    private float _panelRight;
    private float _clock;

    private Battle? Field => _campaign.Field;
    private StrategyCamera Cam => Field is null ? _camera : _fieldCamera;

    /// <summary>The player's battle, if there is one.</summary>
    private Battle? MyBattle => _campaign.Player is { } me ? Field ?? _campaign.Battles.FirstOrDefault(b => b.SideOf(me) >= 0) : null;

    private void TryBattle()
    {
        Lead(_campaign.Factions.First(f => f.Id == "nashville"));
        _campaign.StageBattle(_campaign.Player!);
        _selected = _campaign.Armies.First(a => a.Faction == _campaign.Player).Province;
        _campaign.Advance(0.01);
        if (_campaign.Style == BattleStyle.Map && MyBattle is { } b) LookAt(b);
        else _camera.MoveTo(_selected.Center - new Vector2(0, 30), 105, NorthUp); // clear of the battle window
    }

    /// <summary>See a battle on the map from behind the player's own line.</summary>
    private void LookAt(Battle b)
    {
        var ahead = b.SideOf(_campaign.Player!) == 1 ? -b.From : b.From;
        _camera.MoveTo(b.Province.Center + ahead * 3f, 46, MathF.Atan2(ahead.X, ahead.Y));
    }

    /// <summary>Where a battle lies in the world.</summary>
    private Ground GroundOf(Battle b) => Field == b
        ? new Ground(Vector2.Zero, new Vector2(0, 1), 1f, 2.3f, 1f, p => b.Skirmish!.HeightAt(p))
        : _view.GroundOf(b);

    private void UpdateBattles(float seconds)
    {
        if (!_paused) _clock += seconds * _speed;
        if (Field != _fieldShown)
        {
            _squads.Clear();
            _fieldShown = Field;
            if (Field is { } b)
            {
                _fieldBegun = false;
                _fieldCamera.Bounds = (-Skirmish.Half, Skirmish.Half);
                var side = b.SideOf(_campaign.Player!);
                _fieldCamera.Snap(new Vector2(0, side == 0 ? -170 : 170), 330, side == 0 ? 0 : MathF.PI);
                _battles.PrepareLand(b.Skirmish!, MapView.ColorOf(b.Province.Terrain));
                Log.Info($"Battlefield: {b.Province.Name}, {b.Skirmish!.Squads.Count} squads");
            }
            else _battles.Forget();
        }
        _squads.RemoveWhere(s => !s.IsActive || MyBattle?.Skirmish is not { } fight || !fight.Squads.Contains(s));
    }

    private void StepBattles(float seconds)
    {
        if (Field is not null && _fieldBegun && !_paused && Field.Winner is null) _campaign.StepField(seconds * _speed);
    }

    private Squad? SquadAt(Vector2 pointer, Func<Squad, bool> which, int w, int h)
    {
        if (MyBattle is not { Skirmish: { } fight } b) return null;
        var ground = GroundOf(b);
        return fight.Squads.Where(s => s.IsActive && which(s))
            .Select(s => (Squad: s, Away: Vector2.Distance(pointer, _renderer.Camera.WorldToScreen(ground.At(s.Position) + new Vector3(0, ground.Figure, 0), w, h))))
            .Where(x => x.Away < 34).OrderBy(x => x.Away).FirstOrDefault().Squad;
    }

    private bool IsMine(Squad s) => s.Army.Faction == _campaign.Player;

    /// <summary>Left button released. True if it was about squads, so the map should not react.</summary>
    private bool PickSquads(Vector2 from, Vector2 to, int w, int h)
    {
        if (MyBattle is not { Skirmish: { } fight } b) return false;
        if (Vector2.Distance(from, to) > ClickSlop)
        {
            var (min, max) = (Vector2.Min(from, to), Vector2.Max(from, to));
            var ground = GroundOf(b);
            _squads.Clear();
            foreach (var s in fight.Squads)
            {
                var at = _renderer.Camera.WorldToScreen(ground.At(s.Position), w, h);
                if (IsMine(s) && s.IsActive && at.X > min.X && at.X < max.X && at.Y > min.Y && at.Y < max.Y) _squads.Add(s);
            }
            return true;
        }
        var hit = SquadAt(to, IsMine, w, h);
        _squads.Clear();
        if (hit is not null) _squads.Add(hit);
        return hit is not null || Field is not null;
    }

    /// <summary>Right-click with squads selected: go there, or attack that squad.</summary>
    private bool OrderSquads(Vector2 pointer, int w, int h)
    {
        if (_squads.Count == 0 || MyBattle is not { Skirmish: { } fight } b) return Field is not null;
        var chosen = _squads.OrderBy(s => s.Id).ToArray();
        if (SquadAt(pointer, s => s.Side != chosen[0].Side, w, h) is { } enemy && (Field is null || _fieldBegun))
        {
            fight.Attack(chosen, enemy);
            return true;
        }
        var ground = GroundOf(b);
        var ray = _renderer.Camera.ScreenToRay(pointer, w, h);
        if (!ray.TryHitHeight(Field is null ? _view.Heights[b.Province.Index] : 0, out var far)) return true;
        var hit = ray.At(far);
        var to = ground.Back(new Vector2(hit.X, hit.Z));
        if (Field is not null && !_fieldBegun) fight.Place(chosen, to);
        else fight.Order(chosen, to);
        return true;
    }

    private void DrawBattles3D()
    {
        var mine = MyBattle;
        foreach (var b in _campaign.Battles)
        {
            if (b.Skirmish is { } fight && _campaign.Style == BattleStyle.Map) (b == mine ? _battles : _others).Draw(fight, GroundOf(b), _squads, _clock);
            if (b.Front is { } front) _battles.DrawPair(GroundOf(b), b.Sides[0], b.Sides[1], _clock, front.OrderOf(0), front.OrderOf(1));
        }
    }

    /// <summary>Battles between others, so that the fallen of one are not swept away by drawing the next.</summary>
    private BattleView _others = null!;

    // --- Screen.

    private void RenderField(Renderer renderer, int w, int h)
    {
        var b = Field!;
        _battles.DrawLand();
        _battles.Draw(b.Skirmish!, GroundOf(b), _squads, _clock);
        if (w == 0) return;
        ClearUi();
        DrawSquadBars(renderer, b, w, h);
        DrawSides(renderer, b, w);
        DrawCards(renderer, b, w, h);
        DrawBox(renderer);
        if (b.Winner is { } winner)
        {
            var mine = b.SideOf(_campaign.Player!) == winner;
            Ask(renderer, w, $"{(mine ? "Victory" : "Defeat")}. {b.Sides[0].Name} lost {Math.Max(0, b.StartMen[0] - b.MenOf(0)):N0}, {b.Sides[1].Name} lost {Math.Max(0, b.StartMen[1] - b.MenOf(1)):N0}", ("Back to the map", () => _campaign.EndField()));
        }
        else if (!_fieldBegun) Ask(renderer, w, "Place your squads: click or drag to select, right-click to move. Then begin", ("Begin", () => _fieldBegun = true), ("Auto-resolve", () => { _fieldBegun = true; _campaign.SettleField(); }));
    }

    private void DrawBox(Renderer renderer)
    {
        if (!_boxing) return;
        var (min, max) = (Vector2.Min(_select.PressedAt, _input.Pointer), Vector2.Max(_select.PressedAt, _input.Pointer));
        var line = new Vector4(1f, 0.95f, 0.75f, 0.9f);
        HudFont.Panel(renderer, _font, min, max - min, line with { W = 0.12f }, layer: 3);
        HudFont.Panel(renderer, _font, min, new Vector2(max.X - min.X, 2), line, layer: 3);
        HudFont.Panel(renderer, _font, new Vector2(min.X, max.Y), new Vector2(max.X - min.X, 2), line, layer: 3);
        HudFont.Panel(renderer, _font, min, new Vector2(2, max.Y - min.Y), line, layer: 3);
        HudFont.Panel(renderer, _font, new Vector2(max.X, min.Y), new Vector2(2, max.Y - min.Y), line, layer: 3);
    }

    private static Vector4 MoraleColor(float m) => m > 60 ? new(0.50f, 0.76f, 0.36f, 1) : m > 35 ? new(0.95f, 0.76f, 0.30f, 1) : new(0.92f, 0.34f, 0.24f, 1);

    /// <summary>Two thin bars over each squad: how many are left, and their morale.</summary>
    private void DrawSquadBars(Renderer renderer, Battle b, int w, int h)
    {
        var ground = GroundOf(b);
        var font = HudFont.Size17;
        foreach (var s in b.Skirmish!.Squads)
        {
            if (s.IsGone) continue;
            var top = ground.At((b == MyBattle ? _battles : _others).Where(s)) + new Vector3(0, ground.Figure * (ground.MenPerFigure > 2 ? 5.9f : 9.8f), 0);
            if (!renderer.Camera.IsInFront(top)) continue;
            var at = renderer.Camera.WorldToScreen(top, w, h);
            var wide = ground.MenPerFigure > 2 ? 34f : 46f;
            var corner = new Vector2(MathF.Round(at.X - wide / 2), MathF.Round(at.Y - 12));
            HudFont.Panel(renderer, _font, corner - Vector2.One, new Vector2(wide + 2, 11), Ink, layer: -2);
            HudFont.Panel(renderer, _font, corner, new Vector2(wide * s.Men / s.StartMen, 5), MapView.ColorOf(s.Army.Faction), layer: -1);
            HudFont.Panel(renderer, _font, corner + new Vector2(0, 6), new Vector2(wide * s.Morale / 100f, 3), MoraleColor(s.Morale), layer: -1);
            var note = s.IsRouting ? "Routed" : s.IsFlanked ? "Flanked!" : null;
            if (note is null) continue;
            font.Draw(renderer, _font, note, corner + new Vector2((wide - font.Measure(note)) / 2 + 1, -font.Height + 1), Ink, layer: -2);
            font.Draw(renderer, _font, note, corner + new Vector2((wide - font.Measure(note)) / 2, -font.Height), s.IsRouting ? Paper : new Vector4(1, 0.62f, 0.36f, 1), layer: -1);
        }
    }

    /// <summary>Names, strength and a tug-of-war bar across the top of a battlefield.</summary>
    private void DrawSides(Renderer renderer, Battle b, int w)
    {
        var big = HudFont.Size32;
        var font = HudFont.Size17;
        const float wide = 720;
        var corner = new Vector2(MathF.Round((w - wide) / 2), 16);
        Block(renderer, corner, new Vector2(wide, 78));
        var me = b.SideOf(_campaign.Player!);
        for (var k = 0; k < 2; k++)
        {
            var side = k == 0 ? me : 1 - me;
            var color = Vector4.Lerp(MapView.ColorOf(b.Sides[side]), Vector4.One, 0.35f);
            var men = $"{b.MenOf(side):N0} of {b.StartMen[side]:N0}";
            var name = b.Sides[side].Name;
            big.Draw(renderer, _font, name, corner + new Vector2(k == 0 ? 16 : wide - 16 - big.Measure(name), 4), color);
            font.Draw(renderer, _font, men, corner + new Vector2(k == 0 ? 22 + big.Measure(name) : wide - 22 - big.Measure(name) - font.Measure(men), 18), Faded);
        }
        var (a, e) = (b.Skirmish!.PowerOf(me), b.Skirmish.PowerOf(1 - me));
        var share = a + e < 1 ? 0.5f : a / (a + e);
        HudFont.Panel(renderer, _font, corner + new Vector2(16, 54), new Vector2(wide - 32, 10), MapView.ColorOf(b.Sides[1 - me]), layer: 1);
        HudFont.Panel(renderer, _font, corner + new Vector2(16, 54), new Vector2((wide - 32) * share, 10), MapView.ColorOf(b.Sides[me]), layer: 2);
        var x = w - 20f;
        foreach (var (label, on, press) in new (string, bool, Action)[]
        {
            ("4x", !_paused && _speed == 4, () => Run(4)), ("2x", !_paused && _speed == 2, () => Run(2)), ("1x", !_paused && _speed == 1, () => Run(1)), ("Pause", _paused, () => _paused = !_paused),
        })
        {
            var size = new Vector2(font.Measure(label) + 22, font.Height + 10);
            x -= size.X;
            Button(renderer, new Vector2(x, 16), size, label, press, on);
            x -= 4;
        }
    }

    /// <summary>A card for each of the player's squads, and the orders that concern all of them.</summary>
    private void DrawCards(Renderer renderer, Battle b, int w, int h)
    {
        var fight = b.Skirmish!;
        var mine = fight.Squads.Where(IsMine).ToArray();
        if (mine.Length == 0) return;
        var font = HudFont.Size17;
        var left = Field is null ? _panelRight + 12 : 20f;
        var room = w - left - 20;
        var wide = Math.Min(92, (room - 4 * mine.Length) / mine.Length);
        var total = mine.Length * (wide + 4) - 4;
        var x = Field is null ? left : MathF.Round((w - total) / 2);
        var y = h - 84f;
        var start = x;
        foreach (var s in mine)
        {
            var gone = s.IsGone || s.IsRouting;
            var box = new Vector2(x, y);
            Button(renderer, box, new Vector2(wide, 64), "", gone ? null : () => { _squads.Clear(); _squads.Add(s); }, on: _squads.Contains(s));
            var name = s.Kind == UnitKind.Trucks ? "Trucks" : s.Kind.ToString();
            font.Draw(renderer, _font, name, box + new Vector2(7, 4), gone ? Dim : Paper, layer: 3);
            font.Draw(renderer, _font, s.IsRouting ? "routed" : s.IsGone ? "left" : $"{s.Men:0}{(s.Target is not null ? " fire" : s.IsMoving ? " move" : "")}", box + new Vector2(7, 24), gone ? Dim : Faded, layer: 3);
            HudFont.Panel(renderer, _font, box + new Vector2(7, 47), new Vector2(wide - 14, 4), Ink, layer: 2);
            HudFont.Panel(renderer, _font, box + new Vector2(7, 47), new Vector2((wide - 14) * s.Men / s.StartMen, 4), MapView.ColorOf(s.Army.Faction), layer: 3);
            HudFont.Panel(renderer, _font, box + new Vector2(7, 54), new Vector2(wide - 14, 4), Ink, layer: 2);
            if (!gone) HudFont.Panel(renderer, _font, box + new Vector2(7, 54), new Vector2((wide - 14) * s.Morale / 100f, 4), MoraleColor(s.Morale), layer: 3);
            x += wide + 4;
        }
        var active = mine.Where(s => s.IsActive).ToArray();
        var side = b.SideOf(_campaign.Player!);
        var auto = active.Length > 0 && active.All(s => s.Auto);
        x = start;
        foreach (var (label, on, press) in new (string, bool, Action)[]
        {
            ("Select all", false, () => { _squads.Clear(); _squads.UnionWith(active); }),
            ("Officers decide", auto, () => fight.SetAuto(_squads.Count > 0 ? _squads : active, true)),
            ("Hold here", false, () => fight.SetAuto(_squads.Count > 0 ? _squads : active, false)),
            ("Withdraw", false, () => _campaign.Withdraw(b, side)),
            ("Show battle", false, () => LookAt(b)),
        }.Where(o => Field is null || o.Item1 != "Show battle"))
        {
            var size = new Vector2(font.Measure(label) + 22, 26);
            Button(renderer, new Vector2(x, y - 32), size, label, b.Winner is null ? press : null, on);
            x += size.X + 4;
        }
        if (Field is null) font.Draw(renderer, _font, "Time runs slower while your army fights", new Vector2(x + 12, y - 28), Ink);
    }

    // --- The battle window.

    private void DrawFront(Renderer renderer, int w, int h)
    {
        _frontShown = false;
        var me = _campaign.Player!;
        var b = _selected is { } p && _campaign.Battles.FirstOrDefault(x => x.Province == p && x.Front is not null) is { } here ? here : MyBattle;
        if (b?.Front is not { } front || b == _closed) return;
        var big = HudFont.Size32;
        var font = HudFont.Size17;
        _frontShown = true;
        var size = new Vector2(Math.Clamp(w - _panelRight - 380, 640, 780), 440);
        var corner = new Vector2(_panelRight + 10, h - 20 - size.Y);
        Block(renderer, corner, size);
        HudFont.Panel(renderer, _font, corner, new Vector2(size.X, 3), Rust, layer: 1);
        var title = $"Battle in {b.Province.Name}";
        big.Draw(renderer, _font, title, corner + new Vector2((size.X - big.Measure(title)) / 2, 8), Paper);
        var what = $"Day {(int)(_campaign.Days - b.StartDay) + 1}, {(front.Round == 0 ? "taking positions" : front.IsAssaultRound ? "assault" : "shooting")}. Room for {front.Width} companies in line";
        font.Draw(renderer, _font, what, corner + new Vector2((size.X - font.Measure(what)) / 2, 44), Faded);
        Button(renderer, corner + new Vector2(size.X - 34, 10), new Vector2(24, 24), "x", () => _closed = b);

        var mine = b.SideOf(me);
        var left = mine >= 0 ? mine : 1;
        for (var k = 0; k < 2; k++)
        {
            var side = k == 0 ? left : 1 - left;
            var color = MapView.ColorOf(b.Sides[side]);
            float X(float from, float width) => k == 0 ? from : size.X - from - width;
            void Text(string t, float from, float y, Vector4 ink) => font.Draw(renderer, _font, t, corner + new Vector2(X(from, font.Measure(t)), y), ink);
            HudFont.Panel(renderer, _font, corner + new Vector2(X(16, 8), 72), new Vector2(8, 44), color, layer: 1);
            big.Draw(renderer, _font, b.Sides[side].Name, corner + new Vector2(X(32, big.Measure(b.Sides[side].Name)), 66), Paper);
            Text($"{front.MenOf(side):N0} of {front.StartMen[side]:N0} men", 32, 100, Faded);
            var half = size.X / 2 - 70;
            HudFont.Panel(renderer, _font, corner + new Vector2(X(16, half), 126), new Vector2(half, 14), Bright, layer: 1);
            var full = half * front.OrderOf(side) / 100f;
            HudFont.Panel(renderer, _font, corner + new Vector2(X(16, full), 126), new Vector2(full, 14), MoraleColor(front.OrderOf(side)), layer: 2);
            Text($"Morale {front.OrderOf(side):0}", 16, 142, Faded);
            if (front.LastLosses[side] >= 1) Text($"-{front.LastLosses[side]:0} men", 130, 142, Bad);
            DrawDie(renderer, corner + new Vector2(X(size.X / 2 - 48, 36), 120), front.Dice[side], color);

            var y = 300f;
            foreach (var (name, value) in front.Bonuses[side])
            {
                Text($"{name} {value * 100:+0;-0}%", 16, y, value > 0 ? Gain : Bad);
                y += 22;
            }
            if (front.Bonuses[side].Count == 0) Text("No bonuses", 16, y, Faded);
            Text($"In reserve: {front.Reserve[side].Count}   Broken: {front.Spent[side].Count}", 16, 272, Faded);
        }

        // The line: each square is a company, filled by how much fight it has left.
        const float cell = 42;
        var top = corner + new Vector2((size.X - front.Width * (cell + 4) + 4) / 2, 170);
        for (var row = 0; row < 2; row++)
        {
            var side = row == 0 ? 1 - left : left;
            for (var i = 0; i < front.Width; i++)
            {
                var at = top + new Vector2(i * (cell + 4), row * (cell + 6));
                HudFont.Panel(renderer, _font, at, new Vector2(cell), Ink, layer: 1);
                if (i >= front.Front[side].Count) continue;
                var c = front.Front[side][i];
                var fill = (cell - 4) * c.Order / 100f;
                HudFont.Panel(renderer, _font, at + new Vector2(2, cell - 2 - fill), new Vector2(cell - 4, fill), MapView.ColorOf(b.Sides[side]), layer: 2);
                var letter = c.Kind.ToString()[..1];
                font.Draw(renderer, _font, letter, at + new Vector2((cell - font.Measure(letter)) / 2, 3), Paper, layer: 3);
                var men = $"{c.Men:0}";
                font.Draw(renderer, _font, men, at + new Vector2((cell - font.Measure(men)) / 2, 21), Paper, layer: 3);
            }
        }
        var chance = left == 0 ? front.Balance : 1 - front.Balance;
        var bar = corner + new Vector2(16, size.Y - 84);
        HudFont.Panel(renderer, _font, bar, new Vector2(size.X - 32, 12), MapView.ColorOf(b.Sides[1 - left]), layer: 1);
        HudFont.Panel(renderer, _font, bar, new Vector2((size.X - 32) * chance, 12), MapView.ColorOf(b.Sides[left]), layer: 2);
        var says = chance > 0.75f ? $"{b.Sides[left].Name} is winning" : chance > 0.55f ? $"{b.Sides[left].Name} has the upper hand" : chance > 0.45f ? "Could go either way" : chance > 0.25f ? $"{b.Sides[1 - left].Name} has the upper hand" : $"{b.Sides[1 - left].Name} is winning";
        font.Draw(renderer, _font, says, corner + new Vector2((size.X - font.Measure(says)) / 2, size.Y - 108), Paper);
        if (mine < 0) return;
        var x = corner.X + 16;
        foreach (var (tactic, label) in new[] { (Tactic.Balanced, "Balanced"), (Tactic.Assault, "All-out assault"), (Tactic.Hold, "Hold and endure") })
        {
            var box = new Vector2(font.Measure(label) + 26, 30);
            Button(renderer, new Vector2(x, corner.Y + size.Y - 56), box, label, () => front.Tactics[mine] = tactic, on: front.Tactics[mine] == tactic);
            x += box.X + 6;
        }
        Button(renderer, new Vector2(corner.X + size.X - 116, corner.Y + size.Y - 56), new Vector2(100, 30), "Withdraw", () => _campaign.Withdraw(b, mine));
        font.Draw(renderer, _font, front.Tactics[mine] switch { Tactic.Assault => "Deal 30% more, take 25% more", Tactic.Hold => "Deal 25% less, take 30% less", _ => "No change" }, corner + new Vector2(18, size.Y - 24), Faded);
    }

    private void DrawDie(Renderer renderer, Vector2 at, int value, Vector4 color)
    {
        HudFont.Panel(renderer, _font, at, new Vector2(36), Paper, layer: 2);
        HudFont.Panel(renderer, _font, at + new Vector2(0, 33), new Vector2(36, 3), color, layer: 3);
        (int X, int Y)[] pips = value switch
        {
            1 => [(1, 1)], 2 => [(0, 0), (2, 2)], 3 => [(0, 0), (1, 1), (2, 2)], 4 => [(0, 0), (2, 0), (0, 2), (2, 2)], 5 => [(0, 0), (2, 0), (1, 1), (0, 2), (2, 2)], 6 => [(0, 0), (2, 0), (0, 1), (2, 1), (0, 2), (2, 2)], _ => [],
        };
        foreach (var (px, py) in pips) HudFont.Panel(renderer, _font, at + new Vector2(6 + px * 9, 5 + py * 9), new Vector2(6), Ink, layer: 3);
    }

    /// <summary>The styles to choose from, on the first screen.</summary>
    private void DrawStylePick(Renderer renderer, Vector2 corner, float wide)
    {
        var font = HudFont.Size17;
        font.Draw(renderer, _font, "Battles:", corner + new Vector2(0, 6), Faded);
        var x = corner.X + 70;
        foreach (var (style, name, _) in Styles)
        {
            var size = new Vector2(font.Measure(name) + 26, 30);
            Button(renderer, new Vector2(x, corner.Y), size, name, () => _campaign.Style = style, on: _campaign.Style == style);
            x += size.X + 6;
        }
        Button(renderer, new Vector2(corner.X + wide - 150, corner.Y), new Vector2(150, 30), "Try a battle now", TryBattle);
        font.Draw(renderer, _font, Styles.First(s => s.Style == _campaign.Style).About, corner + new Vector2(70, 37), Faded);
    }
}
