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
    private readonly (Vector2 Corner, Vector2 Size)[] _modeButtons = new (Vector2, Vector2)[Modes.Length];
    private readonly List<(Vector2 Corner, Vector2 Size)> _tags = new();

    private void SetMode(MapMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        Log.Info($"Map mode: {mode}");
    }

    private bool ClickMode(Vector2 p)
    {
        var i = Array.FindIndex(_modeButtons, b => Inside(b, p));
        if (i < 0) return false;
        SetMode(Modes[i]);
        return true;
    }

    private Army? ArmyIn(Province? p) => p is null ? null : _campaign.Armies.FirstOrDefault(a => a.Province == p);

    /// <summary>Right-click in Troops mode: the army in the selected county marches there.</summary>
    private void OrderMarch(Province? to)
    {
        if (_mode != MapMode.Troops || to is null || ArmyIn(_selected) is not { } army) return;
        _ordered = army;
        _followed = army.Province;
        if (_campaign.March(army, to) && army.IsMarching)
            Log.Info($"{army.Name} marches to {to.Name}, {_campaign.DaysLeft(army):0.0} days");
    }

    private void DrawModeBar(Renderer renderer, int w)
    {
        var font = HudFont.Size17;
        var widths = Modes.Select((m, i) => font.Measure($"{i + 1}  {m}") + 28).ToArray();
        var x = MathF.Round(Math.Max(260f, (w - widths.Sum() - 4 * (Modes.Length - 1)) / 2));
        for (var i = 0; i < Modes.Length; i++)
        {
            var box = (Corner: new Vector2(x, 20), Size: new Vector2(widths[i], font.Height + 14));
            _modeButtons[i] = box;
            var on = Modes[i] == _mode;
            var hot = _input.HasPointer && Inside(box, _input.Pointer);
            HudFont.Panel(renderer, _font, box.Corner, box.Size, on ? Rust : hot ? PanelColor with { X = 0.26f, Y = 0.19f, Z = 0.15f } : PanelColor);
            font.Draw(renderer, _font, $"{i + 1}  {Modes[i]}", box.Corner + new Vector2(14, 7), on || hot ? Paper : Faded);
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
                (MapView.RoadColor, "Interstate", ""), (MapView.RailColor * new Vector4(1.9f, 1.9f, 1.9f, 1), "Railroad", ""), (MapView.RiverColor, "River", ""),
            ],
            MapMode.Troops => _campaign.Factions.Select(f => (MapView.ColorOf(f), f.Name, _campaign.Armies.Where(a => a.Faction == f).Sum(a => a.Troops).ToString("N0", CultureInfo.InvariantCulture))).ToArray(),
            _ => _campaign.Factions.Select(f => (MapView.ColorOf(f), f.Name, _campaign.CountProvinces(f).ToString(CultureInfo.InvariantCulture))).ToArray(),
        };
        var font = HudFont.Size17;
        var row = font.Height + 6;
        var size = new Vector2(220, (rows.Length + 1) * row + 18);
        _legend = (new Vector2(20, 20), size);
        HudFont.Panel(renderer, _font, _legend.Corner, size, PanelColor);
        var day = $"Day {(int)_campaign.Days + 1}" + (_paused ? "  (paused)" : "");
        var title = _mode switch { MapMode.Factions => "Counties held", MapMode.Troops => "Troops", _ => _mode.ToString() };
        font.Draw(renderer, _font, title, new Vector2(34, 30), Faded);
        if (_mode == MapMode.Troops) font.Draw(renderer, _font, day, new Vector2(226 - font.Measure(day), 30), Paper);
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
        if (!always && Covered(corner - new Vector2(4, 2), size + new Vector2(8, 4))) return;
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
            if (army.IsMarching) text += $"  to {army.Destination!.Name}, {Math.Max(0.1f, _campaign.DaysLeft(army)).ToString("0.0", CultureInfo.InvariantCulture)} d";
            DrawTag(renderer, _view.Stand(army) + new Vector3(0, 11.5f * MarkScale, 0), text, MapView.ColorOf(army.Faction) * new Vector4(0.82f, 0.82f, 0.82f, 1), Vector4.One, w, h, always: true);
        }
    }

    /// <summary>What the county panel says in each mode: bright lines, then a fainter note.</summary>
    private (string[] Lines, string Note) About(Province p)
    {
        var holder = _campaign.OwnerOf(p) is { } owner ? $"Held by {owner.Name}" : "Unclaimed";
        var place = $"{p.Region} Tennessee, {Describe(p.Terrain)}";
        switch (_mode)
        {
            case MapMode.Infrastructure:
                var works = _campaign.Infrastructure;
                var ways = works.InterstatesIn(p).Concat(works.HasRailroad(p) ? ["railroad"] : []).ToArray();
                var sites = works.SitesIn(p).Select(s => s.Name).ToArray();
                return ([holder, ways.Length == 0 ? "No interstate or railroad" : Capital(string.Join(", ", ways))], sites.Length == 0 ? "Nothing else of note" : string.Join(", ", sites));
            case MapMode.Troops:
                var army = ArmyIn(p);
                if (army is null) return ([holder, "No troops here"], "Select a county with troops to give orders");
                return ([$"{army.Name}, {army.Troops} troops", army.IsMarching ? $"Marching to {army.Destination!.Name}" : "Standing guard"], "Right-click a county to march there");
            default:
                return ([holder, place, $"{p.Area.ToString("N0", CultureInfo.InvariantCulture)} sq km"], "Borders " + string.Join(", ", p.Neighbors.Select(i => _map.Provinces[i].Name).Order()));
        }
    }
}
