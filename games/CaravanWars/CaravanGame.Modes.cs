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
        _ordered = army;
        _followed = army.Province;
        _selected = army.Province;
        if (_campaign.March(army, to) && army.IsMarching)
            Log.Info($"{army.Name} marches to {to.Name}, {_campaign.DaysLeft(army):0.0} days");
    }

    private void DrawModeBar(Renderer renderer, int w)
    {
        var font = HudFont.Size17;
        var widths = Modes.Select((m, i) => font.Measure($"{i + 1}  {m}") + 28).ToArray();
        var x = MathF.Round(Math.Max(256f, (w - widths.Sum() - 4 * (Modes.Length - 1)) / 2));
        for (var i = 0; i < Modes.Length; i++)
        {
            var box = (Corner: new Vector2(x, 20), Size: new Vector2(widths[i], font.Height + 14));
            var mode = Modes[i];
            Button(renderer, box.Corner, box.Size, $"{i + 1}  {mode}", () => SetMode(mode), on: mode == _mode);
            x += widths[i] + 4;
        }
    }

    private void DrawLegend(Renderer renderer)
    {
        var rows = _mode switch
        {
            MapMode.Terrain => Enum.GetValues<Terrain>().Select(t => (MapView.ColorOf(t), Capital(Describe(t)), "")).ToArray(),
            MapMode.Infrastructure =>
            [
                (MapView.RoadColor, "Interstate, repaired", ""), (MapView.BrokenRoadColor, "Interstate, ruined", ""), (MapView.RailColor * new Vector4(1.9f, 1.9f, 1.9f, 1), "Railroad", ""), (MapView.RiverColor, "River", ""),
            ],
            MapMode.Diplomacy =>
            [
                (MapView.OwnColor, "You", ""), (MapView.AllyColor, "Ally", ""), (MapView.TradeColor, "Trading", ""), (MapView.PeaceColor, "Peace", ""), (MapView.WarColor, "War", ""),
            ],
            MapMode.Troops => _campaign.Factions.Select(f => (MapView.ColorOf(f), f.Name, _campaign.TroopsOf(f).ToString("N0", CultureInfo.InvariantCulture))).ToArray(),
            _ => _campaign.Factions.Select(f => (MapView.ColorOf(f), f.Name, _campaign.CountProvinces(f).ToString(CultureInfo.InvariantCulture))).ToArray(),
        };
        var font = HudFont.Size17;
        var row = font.Height + 6;
        var size = new Vector2(220, (rows.Length + 1) * row + 18);
        Block(renderer, new Vector2(20, 20), size);
        var title = _mode switch { MapMode.Factions => "Counties held", MapMode.Influence => "Counties held", MapMode.Troops => "Troops", _ => _mode.ToString() };
        font.Draw(renderer, _font, title, new Vector2(34, 30), Faded);
        var y = 30f + row;
        foreach (var (color, name, value) in rows)
        {
            HudFont.Panel(renderer, _font, new Vector2(34, y + 3), new Vector2(14, 14), color, layer: 1);
            font.Draw(renderer, _font, name, new Vector2(58, y), Paper);
            font.Draw(renderer, _font, value, new Vector2(226 - font.Measure(value), y), Faded);
            y += row;
        }
    }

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

    private void DrawSites(Renderer renderer, int w, int h)
    {
        foreach (var site in _campaign.Infrastructure.Sites.OrderBy(s => s.Kind == SiteKind.Dam))
        {
            // From far away only the rarer works get a name; the dams come in as you lean closer.
            if (site.Kind == SiteKind.Dam && _camera.Distance > 330 && site.Province != _selected) continue;
            DrawTag(renderer, _view.OnLand(site.Position) + new Vector3(0, 9f, 0), site.Name, Paper, Ink, w, h);
        }
    }

    private void DrawArmies(Renderer renderer, int w, int h)
    {
        foreach (var army in _campaign.Armies)
        {
            var text = army.Troops.ToString("N0", CultureInfo.InvariantCulture);
            var county = _campaign.CountyOf(army.Province);
            if (army.IsFighting) text = "Battle!  " + text;
            else if (army.IsRetreating) text += "  retreating";
            else if (!army.IsMarching && county.Capturer == army.Faction) text += $"  taking {county.CaptureProgress * 100:0}%";
            // Other factions' plans are not yours to read.
            else if (army.IsMarching && army.Faction == _campaign.Player) text += $"  {Math.Max(0.1f, _campaign.DaysLeft(army)).ToString("0.0", CultureInfo.InvariantCulture)} days";
            DrawTag(renderer, _view.Stand(army) + new Vector3(0, 11.5f * MarkScale, 0), text, MapView.ColorOf(army.Faction) * new Vector4(0.82f, 0.82f, 0.82f, 1), Vector4.One, w, h, always: true);
        }
    }

    /// <summary>What the county panel says: bright lines, then a fainter note that depends on the mode.</summary>
    private (string[] Lines, string Note) About(Province p)
    {
        var county = _campaign.CountyOf(p);
        var lines = new List<string>
        {
            county.Owner is { } owner ? (_campaign.StateOf(owner).Capital == p ? $"Capital of {owner.Name}" : $"Held by {owner.Name}") : "Unclaimed",
            $"{p.Region} Tennessee, {Describe(p.Terrain)}",
        };
        if (county.Owner is not null) lines.Add($"Gives {Daily(_campaign.YieldOf(p))} a day");
        if (county.Buildings.Count > 0) lines.Add(string.Join(", ", county.Buildings.Select(b => Rules.Of(b).Name)));
        if (ArmyIn(p) is { } army)
            lines.Add($"{army.Name}: " + string.Join(", ", Enum.GetValues<UnitKind>().Where(k => army.Count(k) > 0).Select(k => $"{army.Count(k)} {Rules.Of(k).Name.ToLowerInvariant()}")));

        var works = _campaign.Infrastructure;
        var note = _mode switch
        {
            MapMode.Infrastructure => string.Join(", ", works.InterstatesIn(p).Select(r => r + (county.RoadRepaired ? " (repaired)" : " (ruined)"))
                .Concat(works.HasRailroad(p) ? ["railroad"] : []).Concat(works.SitesIn(p).Select(s => s.Name + (county.IsRestored(s) ? " (working)" : " (ruined)"))).DefaultIfEmpty("No roads or works here")),
            MapMode.Terrain => "Borders " + string.Join(", ", p.Neighbors.Select(i => _map.Provinces[i].Name).Order()),
            _ => "Influence: " + string.Join(", ", _campaign.Factions.Where(f => county.InfluenceOf(f) >= 1).OrderByDescending(county.InfluenceOf).Select(f => $"{f.Name} {county.InfluenceOf(f):0}").DefaultIfEmpty("nobody")),
        };
        return (lines.ToArray(), note);
    }

    private static string Daily(Goods g)
    {
        var parts = new[] { (g.Food, "food"), (g.Fuel, "fuel"), (g.Scrap, "scrap") }.Where(x => MathF.Abs(x.Item1) > 0.04f)
            .Select(x => x.Item1.ToString("0.#", CultureInfo.InvariantCulture) + " " + x.Item2).ToArray();
        return parts.Length == 0 ? "nothing" : string.Join(", ", parts);
    }
}
