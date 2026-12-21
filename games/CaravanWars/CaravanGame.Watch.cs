using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>Watching a whole game: the computer plays all five factions, and the camera visits the fights for the capitals.</summary>
public sealed partial class CaravanGame
{
    /// <summary>Real seconds the camera stays with a fight, and at least that it shows the map in between.</summary>
    private const double VisitTime = 10, MapTime = 8;

    private bool _watching;
    private Battle? _visiting;
    private double _visitEnds;
    private readonly HashSet<Battle> _visited = new();

    private bool IsVisiting => _visiting is not null && _camera.Distance < 60;

    /// <param name="seed">Each number is another game: it decides what the factions have in store at the start. 0 is the usual start.</param>
    private void WatchGame(int seed)
    {
        var luck = new Random(seed);
        if (seed != 0) foreach (var f in _campaign.Factions) _campaign.Grant(f, new Goods(luck.Next(60), luck.Next(20), luck.Next(60)));
        _campaign.ComputerPlays = true;
        (_watching, _paused, _speed, _selected) = (true, false, 4, null);
        _camera.MoveTo(Middle, Overview, NorthUp);
        Log.Info($"Watching game {seed}");
    }

    private void UpdateVisit(float seconds)
    {
        if (!_watching) return;
        if (_visiting is { } b)
        {
            if (!IsVisiting) _visitEnds = _seconds + VisitTime; // it counts from when the camera gets there
            if (_seconds < _visitEnds && _campaign.Battles.Contains(b))
            {
                FollowFight(b, seconds);
                return;
            }
            (_visiting, _visitEnds, _following) = (null, _seconds + MapTime, false);
            _camera.MoveTo(Middle, Overview, NorthUp);
        }
        // Once the shooting has started.
        if (_seconds < _visitEnds || _campaign.Battles.FirstOrDefault(x => x.Zone.Size == TownSize.City && !_visited.Contains(x) && x.Skirmish.Squads.Count(s => s.Target is not null) > 3) is not { } next) return;
        _visited.Add(next);
        (_visiting, _visitEnds) = (next, _seconds + VisitTime);
        Watch(next);
    }

    /// <summary>The screen while watching.</summary>
    private void RenderWatch(Renderer renderer, int w, int h)
    {
        if (!IsVisiting) DrawHud(renderer, w, h);
        DrawStores(renderer, w);
        if (IsVisiting) DrawVisit(renderer, _visiting!, w);
        else DrawNews(renderer, w, h);
        if (!_endSeen && _campaign.Factions.Where(f => !_campaign.StateOf(f).IsOut).ToArray() is [var winner])
            Ask(renderer, w, $"{winner.Name} rules all of Tennessee. It took {_campaign.Days:0} days", ("Look around", () => _endSeen = true));
    }

    private void DrawVisit(Renderer renderer, Battle b, int w)
    {
        var big = HudFont.Display26;
        var font = HudFont.Size17;
        var title = $"The battle for {b.Zone.Name}";
        string Side(int side) => $"{b.Sides[side].Name} {b.MenOf(side).ToString("N0", CultureInfo.InvariantCulture)}";
        var size = new Vector2(Math.Max(440, big.Measure(title) + 40), 80);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), 16);
        Block(renderer, corner, size);
        big.Draw(renderer, _font, title, corner + new Vector2((size.X - big.Measure(title)) / 2, 4), Paper);
        font.Draw(renderer, _font, Side(1), corner + new Vector2(20, 46), Vector4.Lerp(MapView.ColorOf(b.Sides[1]), Vector4.One, 0.4f));
        font.Draw(renderer, _font, "attacks", corner + new Vector2((size.X - font.Measure("attacks")) / 2, 46), Faded);
        font.Draw(renderer, _font, Side(0), corner + new Vector2(size.X - 20 - font.Measure(Side(0)), 46), Vector4.Lerp(MapView.ColorOf(b.Sides[0]), Vector4.One, 0.4f));
    }
}
