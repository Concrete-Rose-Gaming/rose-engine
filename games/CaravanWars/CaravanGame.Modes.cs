using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>The map modes: their buttons, their legends and what they label.</summary>
public sealed partial class CaravanGame
{
    private static readonly MapMode[] Modes = Enum.GetValues<MapMode>();

    private MapMode _mode;
    private readonly InputButton[] _modeKeys = new InputButton[Modes.Length];
    private readonly List<(Vector2 Corner, Vector2 Size)> _tags = new();

    private void SetMode(MapMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        Log.Info($"Map mode: {mode}");
    }

    private bool IsCapital(Province p) => _campaign.Factions.Any(f => _campaign.StateOf(f).Capital == p);

    /// <summary>The player's own army here if there is one, otherwise anybody's.</summary>
    private Army? ArmyIn(Province? p) => p is null ? null
        : _campaign.Armies.Where(a => a.Province == p).OrderBy(a => a.Faction == _campaign.Player ? 0 : 1).FirstOrDefault();

    /// <summary>Right-click: the player's army in the selected county marches there.</summary>
    private void OrderMarch(Province? to)
    {
        if (to is null || ArmyIn(_selected) is not { } army || (_campaign.Player is { } me && army.Faction != me)) return;
        if (_campaign.CannotMarch(army, to) is { } why)
        {
            Toast(why);
            return;
        }
        _toast = null;
        _ordered = army;
        _followed = army.Province;
        _selected = army.Province;
        if (_campaign.March(army, to) && army.IsMarching)
            Log.Info($"{army.Name} marches to {to.Name}, {_campaign.DaysLeft(army):0.0} days");
    }

    /// <summary>Where the tabs of the map modes end.</summary>
    private float _underModes = 54;

    /// <summary>The map modes in the bar; the rest open from its small button.</summary>
    private static readonly MapMode[] MainModes = [MapMode.Terrain, MapMode.Infrastructure, MapMode.Factions, MapMode.Troops, MapMode.Population, MapMode.Trade];
    private bool _moreModes;

    private static Icon IconOf(MapMode mode) => mode switch
    {
        MapMode.Terrain => Icon.Terrain,
        MapMode.Infrastructure => Icon.Roads,
        MapMode.Factions => Icon.Factions,
        MapMode.Population => Icon.People,
        MapMode.Trade => Icon.Trade,
        MapMode.Troops => Icon.Rifle,
        MapMode.Influence => Icon.Influence,
        MapMode.Diplomacy => Icon.Diplomacy,
        MapMode.Wealth => Icon.Wealth,
        MapMode.Cultures => Icon.Cultures,
        MapMode.Happiness => Icon.Happiness,
        _ => Icon.Info,
    };

    private static string KeyOf(MapMode mode)
    {
        var i = Array.IndexOf(Modes, mode);
        return i < 9 ? (i + 1).ToString(CultureInfo.InvariantCulture) : i == 9 ? "0" : "M";
    }

    private static string Explain(MapMode mode) => mode switch
    {
        MapMode.Terrain => "The land: river bottoms, basin, plateau, ridges and mountains. Woods hide ambushers; mountains slow armies.",
        MapMode.Infrastructure => "Interstates, railroads, rivers, dams and plants: what works and what is ruined. Repaired roads speed up vehicles.",
        MapMode.Factions => "Who holds each county, and the capitals.",
        MapMode.Population => "How many people live where, and the families on the road looking for something better.",
        MapMode.Trade => "Goods on the move between counties, and the prices of each good.",
        MapMode.Troops => "Every army and how strong it is.",
        MapMode.Influence => "Who people trust, county by county. See [Influence].",
        MapMode.Diplomacy => "Who you are at war with, at peace with, trading with and allied to. See [Opinion].",
        MapMode.Wealth => "What people have saved.",
        MapMode.Cultures => "The peoples of Tennessee, county by county, and what each wants.",
        MapMode.Happiness => "How content people are. Below 35 they grow restless; see [Happiness] and [Anger].",
        _ => "",
    };

    /// <summary>The round map-mode badges at the bottom, in a bar of their own.</summary>
    private void DrawModeBar(Renderer renderer, int w, int h)
    {
        const float r = 33, gap = 92, height = 74;
        var size = new Vector2(MainModes.Length * gap + 26, height);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), h - 14 - size.Y);
        _blocks.Add((corner, size));
        Pill(renderer, corner, size, PanelColor);
        var x = corner.X + 13 + gap / 2;
        foreach (var mode in MainModes)
        {
            ModeBadge(renderer, mode, new Vector2(x, corner.Y + height / 2), r);
            x += gap;
        }
        // The small button opens the other modes above the bar.
        var more = new Vector2(corner.X + size.X - 2, corner.Y - 4);
        var moreBox = (more - new Vector2(16), new Vector2(32));
        var hot = _input.HasPointer && Inside(moreBox, _input.Pointer);
        _blocks.Add(moreBox);
        _buttons.Add(new UiButton(moreBox, () => _moreModes = !_moreModes));
        DrawIcon(renderer, Icon.Disc, more - new Vector2(16), new Vector2(32), Rust, layer: 1);
        DrawIcon(renderer, Icon.Disc, more - new Vector2(11), new Vector2(22), hot || _moreModes ? new Vector4(1, 1, 1, 1) : FlagBlue, layer: 2);
        DrawIcon(renderer, Icon.Dots, more - new Vector2(10), new Vector2(20), hot || _moreModes ? Paper : Vector4.One, layer: 3);
        var others = Modes.Except(MainModes).ToArray();
        if (!_moreModes && others.Any(_ordersIn.Contains)) Marker(renderer, more + new Vector2(8, -14), layer: 4);
        Tip(moreBox.Item1, moreBox.Item2, "More map modes: influence, diplomacy, wealth, cultures and happiness.");
        if (_moreModes || others.Contains(_mode))
        {
            const float small = 25, step = 66;
            var row = new Vector2(others.Length * step + 18, 60);
            var at = new Vector2(MathF.Round((w - row.X) / 2), corner.Y - 12 - row.Y);
            _blocks.Add((at, row));
            Pill(renderer, at, row, PanelColor);
            var cx = at.X + 9 + step / 2;
            foreach (var mode in others)
            {
                ModeBadge(renderer, mode, new Vector2(cx, at.Y + row.Y / 2), small);
                cx += step;
            }
            _underModes = at.Y;
        }
        else _underModes = corner.Y;
    }

    private void ModeBadge(Renderer renderer, MapMode mode, Vector2 centre, float r)
    {
        var box = (centre - new Vector2(r), new Vector2(r * 2));
        var hot = _input.HasPointer && Inside(box, _input.Pointer);
        _buttons.Add(new UiButton(box, () => SetMode(mode)));
        Badge(renderer, centre, r, IconOf(mode), on: mode == _mode, hot: hot);
        var orders = _ordersIn.Contains(mode);
        if (orders && mode != _mode) Marker(renderer, centre + new Vector2(r * 0.72f, -r * 0.72f), layer: 3);
        Tip(box.Item1, box.Item2, "\u0001" + $"{mode} ({KeyOf(mode)})" + "\u0002" + Explain(mode) + (orders ? " The dot: orders for the selected county are here." : ""));
    }

    /// <summary>A small dot on a badge that holds orders for the selected county.</summary>
    private void Marker(Renderer renderer, Vector2 centre, int layer)
    {
        DrawIcon(renderer, Icon.Disc, centre - new Vector2(9), new Vector2(18), Vector4.One, layer);
        DrawIcon(renderer, Icon.Disc, centre - new Vector2(5), new Vector2(10), Rust, layer + 1);
    }

    private void DrawLegend(Renderer renderer)
    {
        if (MapView.ShowsPeople(_mode))
        {
            DrawPeopleLegend(renderer);
            return;
        }
        var rows = _mode switch
        {
            MapMode.Terrain => Enum.GetValues<Terrain>().Select(t => (MapView.ColorOf(t), Capital(Describe(t)), "")).ToArray(),
            MapMode.Infrastructure =>
            [
                (MapView.RuinedColor, "County: nothing works", ""), (MapView.ConditionColor((1, 2)), "County: half works", ""), (MapView.WorkingColor, "County: all works", ""),
                (MapView.RoadColor, "Interstate, repaired", ""), (MapView.BrokenRoadColor, "Interstate, ruined", ""), (MapView.RailColor * new Vector4(1.9f, 1.9f, 1.9f, 1), "Railroad, abandoned", ""), (MapView.RiverColor, "River", ""),
            ],
            MapMode.Diplomacy =>
            [
                (MapView.OwnColor, "You", ""), (MapView.AllyColor, "Ally", ""), (MapView.TradeColor, "Trading", ""), (MapView.PeaceColor, "Peace", ""), (MapView.WarColor, "War", ""),
            ],
            MapMode.Troops => _campaign.FactionsNow.Select(f => (MapView.ColorOf(f), f.Name, _campaign.TroopsOf(f).ToString("N0", CultureInfo.InvariantCulture))).ToArray(),
            _ => [], // the map already shows who holds what
        };
        if (rows.Length == 0) return;
        var font = HudFont.Size17;
        var row = font.Height + 7;
        var title = _mode == MapMode.Troops ? "Troops" : _mode.ToString();
        var corner = new Vector2(16, LegendTop);
        var size = new Vector2(250, rows.Length * row + HudFont.Display26.Height + 22);
        var y = Banner(renderer, corner, size, title) + 4;
        foreach (var (color, name, value) in rows)
        {
            DrawIcon(renderer, Icon.Disc, new Vector2(corner.X + 16, y + 2), new Vector2(16), color, layer: 1);
            font.Draw(renderer, _font, name, new Vector2(corner.X + 40, y), Paper);
            font.Draw(renderer, _font, value, new Vector2(corner.X + size.X - 16 - font.Measure(value), y), Faded);
            y += row;
        }
    }

    /// <summary>Under the resource strip.</summary>
    private const float LegendTop = 66;

    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private bool Covered(Vector2 corner, Vector2 size) => _tags.Any(t =>
        corner.X < t.Corner.X + t.Size.X && t.Corner.X < corner.X + size.X && corner.Y < t.Corner.Y + t.Size.Y && t.Corner.Y < corner.Y + size.Y);

    /// <summary>A small label above a point on the map, left out if it would cover one already there.</summary>
    private void DrawTag(Renderer renderer, Vector3 at, string text, Vector4 color, Vector4 ink, int w, int h, bool always = false)
    {
        if (!renderer.Camera.IsInFront(at)) return;
        var font = HudFont.Size17;
        var size = new Vector2(font.Measure(text) + 12, font.Height + 2);
        var foot = renderer.Camera.WorldToScreen(at, w, h);
        var corner = new Vector2(MathF.Round(foot.X - size.X / 2), MathF.Round(foot.Y - size.Y));
        // A tag that must show climbs above the ones in its way; the others give up.
        for (var tries = 0; Covered(corner - new Vector2(2, 1), size + new Vector2(4, 2)); tries++)
        {
            if (!always) return;
            if (tries == 5) break;
            corner.Y -= size.Y + 3;
        }
        _tags.Add((corner, size));
        HudFont.Panel(renderer, _font, corner - Vector2.One, size + new Vector2(2), Ink, layer: -2);
        HudFont.Panel(renderer, _font, corner, size, color, layer: -1);
        font.Draw(renderer, _font, text, corner + new Vector2(6, 1), ink, layer: -1);
    }

    /// <summary>Close up, what stands in each county and what is being worked on, under its name.</summary>
    private void DrawWorks(Renderer renderer, int w, int h)
    {
        if (_camera.Distance > 300) return;
        var font = HudFont.Size17;
        var right = Vector3.Transform(Vector3.UnitX, renderer.Camera.Rotation);
        foreach (var p in _map.Provinces)
        {
            var county = _campaign.CountyOf(p);
            var lines = county.Buildings.Select(b => (Text: Rules.Of(b).Name, Color: Ink)).ToList();
            if (county.Project is { } job && job.Kind != ProjectKind.Site) lines.Add(($"{job.Name} {job.Done * 100:0}%", new Vector4(0.50f, 0.13f, 0.04f, 1)));
            var center = new Vector3(p.Center.X, _view.Heights[p.Index] + 0.2f, p.Center.Y);
            if (lines.Count == 0 || !renderer.Camera.IsInFront(center)) continue;
            var at = renderer.Camera.WorldToScreen(center, w, h);
            var room = Vector2.Distance(at, renderer.Camera.WorldToScreen(center + right * MathF.Sqrt(p.Area), w, h));
            var y = at.Y + (IsCapital(p) ? 46 : 11);
            foreach (var (text, color) in lines)
            {
                var size = new Vector2(font.Measure(text), font.Height);
                var corner = new Vector2(at.X - size.X / 2, y);
                y += font.Height - 2;
                if (size.X > room * 1.1f || Covered(corner, size with { Y = size.Y - 3 })) continue;
                _tags.Add((corner, size with { Y = size.Y - 3 }));
                font.Draw(renderer, _font, text, corner + Vector2.One, Light with { W = 0.6f }, layer: -2);
                font.Draw(renderer, _font, text, corner, color, layer: -1);
            }
        }
    }

    private void DrawSites(Renderer renderer, int w, int h)
    {
        foreach (var site in _campaign.Infrastructure.Sites.OrderBy(s => s.Kind == SiteKind.Dam))
        {
            // From far away only the rarer works get a name; the dams come in as you lean closer.
            if (site.Kind == SiteKind.Dam && _camera.Distance > 330 && site.Province != _selected) continue;
            var county = _campaign.CountyOf(site.Province);
            var (text, color, ink) = county.IsRestored(site) ? (site.Name, MapView.WorkingColor * new Vector4(0.72f, 0.72f, 0.72f, 1), Vector4.One)
                : county.Project is { Kind: ProjectKind.Site } job && job.Site == site ? ($"{site.Name} {job.Done * 100:0}%", Rust, Vector4.One)
                : ($"{site.Name}, ruined", MapView.RuinedColor * new Vector4(0.62f, 0.62f, 0.62f, 1), Light);
            DrawTag(renderer, _view.OnLand(site.Position) + new Vector3(0, 9f, 0), text, color, ink, w, h);
        }
    }

    private void DrawArmies(Renderer renderer, int w, int h)
    {
        foreach (var army in _campaign.Armies)
        {
            var text = army.Troops.ToString("N0", CultureInfo.InvariantCulture);
            if (army.IsFighting && _camera.Distance < 170) continue; // its squads have their own bars
            var county = _campaign.CountyOf(army.Province);
            if (army.IsFighting) text = "Battle!  " + text;
            if (army.IsCutOff) text += "  cut off";
            else if (army.IsRetreating) text += "  retreating";
            else if (!army.IsMarching && county.Capturer == army.Faction) text += $"  taking {(county.Zones.Count > 1 ? _campaign.NextZone(county, army.Faction)?.Name + " " : "")}{county.CaptureProgress * 100:0}%";
            else if (!army.IsMarching && county.Zones.Any(z => z.Owner != county.Owner) && _campaign.RegroupLeft(army) is > 0 and var rest) text += $"  regrouping {rest.ToString("0.0", CultureInfo.InvariantCulture)} days";
            // Other factions' plans are not yours to read.
            else if (army.IsMarching && army.Faction == _campaign.Player) text += $"  {Math.Max(0.1f, _campaign.DaysLeft(army)).ToString("0.0", CultureInfo.InvariantCulture)} days";
            if (army.Faction == _campaign.Player && army.Joined >= 1) text += $"  +{army.Joined:0}";
            DrawTag(renderer, _view.Stand(army) + new Vector3(0, 11.5f * MarkScale, 0), text, MapView.ColorOf(army.Faction) * new Vector4(0.82f, 0.82f, 0.82f, 1), Vector4.One, w, h, always: true);
        }
    }

    /// <summary>How far a county that is fought over has changed hands.</summary>
    private string HeldZones(County county)
    {
        var holder = county.Zones.Any(z => z.Owner == _campaign.Player) ? _campaign.Player : county.Owner;
        return $"{(holder == _campaign.Player ? "You hold" : holder is null ? "Nobody holds" : $"{holder.Name} holds")} {county.Zones.Count(z => z.Owner == holder)} of {county.Zones.Count} zones";
    }

    /// <summary>What the county panel says: bright lines, then a fainter note that depends on the mode.</summary>
    private (string[] Lines, string Note) About(Province p)
    {
        var county = _campaign.CountyOf(p);
        var lines = new List<string>
        {
            county.Owner is { } owner ? (_campaign.StateOf(owner).Capital == p ? $"Capital of {owner.Name}" : $"Held by {owner.Name}{(county.SelfRule ? ", rules itself" : "")}") : "Unclaimed",
            $"{p.Region} Tennessee, {Describe(p.Terrain)}",
        };
        if (county.Owner is not null) lines.Add($"Gives {Daily(_campaign.YieldOf(p))} a day");
        lines.Add($"{county.People.ToString("N0", CultureInfo.InvariantCulture)} people, living standard {county.Life:0}, happiness {county.Happiness:0}");
        if (county.Zones.Count > 1)
        {
            if (county.Zones.Any(z => z.Owner != county.Owner)) lines.Add(HeldZones(county));
            lines.AddRange(Wrap(HudFont.Size17, $"{county.Zones.Count} zones: {string.Join(", ", county.Zones.Select(z => z.Owner == county.Owner ? z.Name : $"{z.Name} ({z.Owner?.Name ?? "nobody"})"))}", 330));
            if (county.Owner is not null && county.Zones.Sum(z => z.Watch) is >= 1 and var watch) lines.Add($"Town watches: {watch:0} militia");
        }
        if (county.Buildings.Count > 0) lines.Add(string.Join(", ", county.Buildings.Select(b => Rules.Of(b).Name)));
        if (ArmyIn(p) is { } army)
            lines.Add($"{army.Name}: " + string.Join(", ", Enum.GetValues<UnitKind>().Where(k => army.Count(k) > 0).Select(k => $"{army.Count(k) / (Rules.Of(k).Flies ? Rules.Of(k).Crew : 1)} {Plain(Rules.Of(k).Name)}")));

        if (_mode == MapMode.Infrastructure) return Condition(p, lines[0]);
        if (MapView.ShowsPeople(_mode)) return AboutPeople(county, lines[0]);
        var note = _mode switch
        {
            MapMode.Terrain => "Borders " + string.Join(", ", p.Neighbors.Select(i => _map.Provinces[i].Name).Order()),
            _ => "Influence: " + string.Join(", ", _campaign.Factions.Where(f => county.InfluenceOf(f) >= 1).OrderByDescending(county.InfluenceOf).Select(f => $"{f.Name} {county.InfluenceOf(f):0}").DefaultIfEmpty("nobody")),
        };
        return (lines.ToArray(), note);
    }

    /// <summary>Everything in a county and what state it is in, for Infrastructure mode.</summary>
    private (string[] Lines, string Note) Condition(Province p, string holder)
    {
        var county = _campaign.CountyOf(p);
        var works = _campaign.Infrastructure;
        var (working, possible) = _campaign.ConditionOf(p);
        var lines = new List<string> { holder, $"{working} of {possible} working" };
        string State(bool done, bool busy) => done ? "working" : busy ? $"{county.Project!.Done * 100:0}% repaired" : "ruined";

        foreach (var site in works.SitesIn(p)) lines.Add($"{site.Name}: {State(county.IsRestored(site), county.Project?.Site == site)}");
        if (works.InterstatesIn(p) is { Count: > 0 } roads)
            foreach (var line in Wrap(HudFont.Size17, $"{string.Join(", ", roads)}: {State(county.RoadRepaired, county.Project is { Kind: ProjectKind.Road }).Replace("working", "repaired")}", 300)) lines.Add(line);
        foreach (var b in county.Buildings) lines.Add($"{Rules.Of(b).Name}: {(Rules.JobsIn(b) is { } work && county.Staffing(work) < 0.95f ? $"{county.Staffing(work) * 100:0}% of jobs filled" : "working")}");
        if (county.Project is { Kind: ProjectKind.Building } job) lines.Add($"{job.Name}: {job.Done * 100:0}% built");

        var free = _campaign.SlotsIn(p) - county.Buildings.Count - (county.Project is { Kind: ProjectKind.Building } ? 1 : 0);
        var notes = new List<string>();
        if (free > 0) notes.Add(free == 1 ? "Room for 1 more building" : $"Room for {free} more buildings");
        if (works.HasRailroad(p)) notes.Add("Abandoned railroad");
        return (lines.ToArray(), string.Join(". ", notes));
    }

    private static string Daily(Goods g)
    {
        var parts = new[] { (g.Food, "food"), (g.Fuel, "fuel"), (g.Scrap, "scrap") }.Where(x => MathF.Abs(x.Item1) > 0.04f)
            .Select(x => x.Item1.ToString("0.#", CultureInfo.InvariantCulture) + " " + x.Item2).ToArray();
        return parts.Length == 0 ? "nothing" : string.Join(", ", parts);
    }
}
