using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose.Render;

namespace CaravanWars;

/// <summary>Population, Wealth and Trade modes: the totals, the levy and what the county panel says about its people.</summary>
public sealed partial class CaravanGame
{
    /// <summary>The hint under the pointer belongs to the panel on the left, not to the orders on the right.</summary>
    private bool _hintInLegend;

    private static string Count(float n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string One(float n) => n.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Plural(Livelihood work) => work == Livelihood.Jobless ? "Without work" : work + "s";

    private static string Short(Need need) => need == Need.Respect ? "other rulers" : need.ToString().ToLowerInvariant();

    /// <summary>People a day coming to and leaving the counties of a faction.</summary>
    private string Moves(Faction f)
    {
        var mine = _map.Provinces.Select(_campaign.CountyOf).Where(c => c.Owner == f).ToArray();
        return $"{mine.Sum(c => c.Arrived):0} / {mine.Sum(c => c.Left):0}";
    }

    /// <summary>Close up, how many are in each group on the road.</summary>
    private void DrawMigrantTags(Renderer renderer, int w, int h)
    {
        if (_camera.Distance > 260) return;
        foreach (var m in _campaign.Migrants.OrderByDescending(m => m.Count))
            DrawTag(renderer, _view.Stand(m) + new Vector3(0, 4.5f * MarkScale, 0), Count(m.Count), PanelColor, MapView.ColorOf(m.Reason), w, h);
    }

    private void DrawPeopleLegend(Renderer renderer)
    {
        var font = HudFont.Size17;
        var row = font.Height + 6;
        const float left = 20, width = 226, pad = 14;
        (Vector4 Color, string Text)[] keys = _mode switch
        {
            MapMode.Population => [(MapView.PeopleColor(2000), "2,000 people"), (MapView.PeopleColor(9000), "9,000"), (MapView.PeopleColor(40000), "40,000"), .. Enum.GetValues<Need>().Select(n => (MapView.ColorOf(n), "Seeking " + Short(n)))],
            MapMode.Wealth => [(MapView.WealthColor(0), "0 caps per 100 people"), (MapView.WealthColor(12), "12"), (MapView.WealthColor(24), "24 or more")],
            MapMode.Happiness => [(MapView.MoodColor(25), "25: ready to rebel"), (MapView.MoodColor(Rules.RestlessHappiness), $"{Rules.RestlessHappiness:0}: restless"), (MapView.MoodColor(50), "50"), (MapView.MoodColor(70), "70: content")],
            MapMode.Cultures => _campaign.Cultures.Select(x => (MapView.ColorOf(x), x.Name)).ToArray(),
            _ when _view.Traded is null => Enum.GetValues<Good>().Select(g => (MapView.ColorOf(g), g.ToString())).Append((MapView.BusyColor, "County: much trade")).Append((MapView.WarColor, "Stopped by troops")).ToArray(),
            _ => [(MapView.PriceColor(0.3f), "Cheap"), (MapView.PriceColor(1), "Usual price"), (MapView.PriceColor(2.5f), "Dear")],
        };
        var me = _campaign.Player;
        var all = me is null ? default : _campaign.CensusOf(me);
        (string Name, string Value)[] totals = me is null ? [] : _mode switch
        {
            MapMode.Population => [("People", Count(all.People)), ("Without work", $"{all.Jobless / Math.Max(1, all.People) * 100:0}%"), ("Living standard", $"{all.Life:0}"), ("Moving in / out", Moves(me))],
            MapMode.Wealth => [("Savings", Count(all.Wealth)), ("Per 100 people", One(all.WealthEach)), ("Living standard", $"{all.Life:0}")],
            MapMode.Happiness => [("Happiness", $"{_campaign.HappinessIn(me):0}"), ("Restless counties", $"{_map.Provinces.Count(p => _campaign.OwnerOf(p) == me && _campaign.CountyOf(p).Happiness < Rules.RestlessHappiness)}")],
            MapMode.Cultures => [("You are", _campaign.StateOf(me).Culture.Name)],
            _ => [("Goods moved a day", Count(all.Trade))],
        };
        var picks = _mode == MapMode.Trade;
        var (levies, creeds) = (_mode != MapMode.Cultures, _mode is MapMode.Cultures or MapMode.Happiness);
        var height = 20 + row * (1 + keys.Length + totals.Length) + (totals.Length > 0 ? 8 : 0) + (picks ? 62 : 0) + (me is null ? 0 : (levies ? 32 + row : 0) + (creeds ? 32 + row : 0));
        Block(renderer, new Vector2(left, 20), new Vector2(width, height));
        var y = 30f;
        font.Draw(renderer, _font, _mode switch { MapMode.Wealth => "Savings", MapMode.Cultures => "Largest culture", MapMode.Happiness => "Happiness", MapMode.Trade => _view.Traded is { } shown ? $"Price of {shown.ToString().ToLowerInvariant()}" : "Goods on the road", _ => "Population" }, new Vector2(left + pad, y), Faded);
        y += row;
        if (picks)
        {
            (string, Good?)[] choices = [("All", null), ("Food", Good.Food), ("Fuel", Good.Fuel), ("Scrap", Good.Scrap), ("Wares", Good.Wares)];
            var x = left + pad;
            foreach (var (label, good) in choices)
            {
                var size = new Vector2(62, 26);
                Button(renderer, new Vector2(x, y), size, label, () => _view.Traded = good, on: _view.Traded == good);
                x += 66;
                if (x + size.X <= left + width - pad + 1) continue;
                x = left + pad;
                y += 30;
            }
            y += 32;
        }
        foreach (var (color, text) in keys)
        {
            HudFont.Panel(renderer, _font, new Vector2(left + pad, y + 3), new Vector2(14, 14), color, layer: 1);
            font.Draw(renderer, _font, text, new Vector2(left + pad + 24, y), Paper);
            y += row;
        }
        if (me is null) return;
        y += 8;
        foreach (var (name, value) in totals)
        {
            font.Draw(renderer, _font, name, new Vector2(left + pad, y), Faded);
            font.Draw(renderer, _font, value, new Vector2(left + width - pad - font.Measure(value), y), Paper);
            y += row;
        }
        if (levies) DrawLevies();
        if (creeds) DrawCreeds();
        if (!_hintInLegend) return;
        var lines = Wrap(font, _hint!, width - pad * 2);
        Block(renderer, new Vector2(left, 24 + height), new Vector2(width, lines.Count * (font.Height + 2) + 12));
        for (var i = 0; i < lines.Count; i++) font.Draw(renderer, _font, lines[i], new Vector2(left + pad, 30 + height + i * (font.Height + 2)), Paper, layer: 1);

        void DrawLevies()
        {
            font.Draw(renderer, _font, $"Your levy: {Rules.Percent(Rules.ShareOf(_campaign.StateOf(me).Levy))} of goods", new Vector2(left + pad, y), Faded);
            y += row;
            var at = left + pad;
            foreach (var levy in Enum.GetValues<Levy>())
            {
                if (Button(renderer, new Vector2(at, y), new Vector2(63, 26), levy.ToString(), () => _campaign.SetLevy(me, levy), on: _campaign.StateOf(me).Levy == levy))
                    (_hint, _hintInLegend) = ($"Takes {Rules.Percent(Rules.ShareOf(levy))}" + levy switch
                    {
                        Levy.Low => ". Less for your stores; people save, live better and grow faster",
                        Levy.High => ". More for your stores; people grow poorer, and counties that live badly break away",
                        _ => "",
                    }, true);
                at += 67;
            }
            y += 32;
        }

        void DrawCreeds()
        {
            font.Draw(renderer, _font, "Other cultures are", new Vector2(left + pad, y), Faded);
            y += row;
            var at = left + pad;
            foreach (var (creed, label) in new[] { (Creed.Equal, "Equal"), (Creed.OwnFirst, "Second") })
            {
                if (Button(renderer, new Vector2(at, y), new Vector2(97, 26), label, () => _campaign.SetCreed(me, creed), on: _campaign.StateOf(me).Creed == creed))
                    (_hint, _hintInLegend) = (creed == Creed.Equal ? "Everyone has the same rights. Others barely mind your rule" : "Your own people come first and are much happier. Everyone else is unhappier for it", true);
                at += 101;
            }
            y += 32;
        }
    }

    /// <summary>How close a county is to a rebellion, and what stands in the way.</summary>
    private string Rising(County c)
    {
        if (c.Anger < 1) return c.Happiness < Rules.RestlessHappiness ? "Restless: people here are turning against their rulers" : "";
        var soldiers = _campaign.IsKeptDown(c) ? "The soldiers here keep them down" : "More soldiers here would keep them down";
        return $"A rising is {c.Anger:0}% organized, and about {_campaign.RebelsIn(c)} would fight. {soldiers}";
    }

    private (string[] Lines, string Note) AboutPeople(County c, string holder)
    {
        var lines = new List<string> { holder };
        if (_mode is MapMode.Cultures or MapMode.Happiness)
        {
            var here = _campaign.Cultures.Where(x => c.ShareOf(x) >= 0.02f).OrderByDescending(c.ShareOf).ToArray();
            lines.Add($"{Count(c.People)} people, happiness {c.Happiness:0}");
            var main = here[0];
            if (_mode == MapMode.Cultures)
            {
                foreach (var x in here.Take(6)) lines.Add($"{x.Name} {c.ShareOf(x) * 100:0}%, happiness {c.HappinessOf(x):0}");
                return (lines.ToArray(), $"{main.Name}: {main.About}. They want {Campaign.Wants(main.Taste)}.");
            }
            lines.Add($"{main.Name}, {c.ShareOf(main) * 100:0}% of them:");
            foreach (var r in _campaign.FeelingsOf(c, main).Skip(1).OrderByDescending(r => MathF.Abs(r.Points)).Take(7)) lines.Add($"   {r.Points.ToString("+0;-0", CultureInfo.InvariantCulture)}  {r.Why}");
            return (lines.ToArray(), c.Owner is null ? "" : Rising(c));
        }
        if (_mode == MapMode.Population)
        {
            lines.Add($"{Count(c.People)} people, living standard {c.Life:0}");
            foreach (var work in Enum.GetValues<Livelihood>())
                lines.Add($"{Plural(work)}: {Count(c.PeopleIn(work))}" + (work == Livelihood.Jobless ? "" : $" in {Count(c.JobsFor(work))} jobs") + (c.PeopleIn(work) >= 1 && c.UnmetOf(work) > Rules.InNeed ? $", need {Short(c.LackOf(work))}" : ""));
            var moves = new List<string>();
            if (c.Left >= 1) moves.Add($"{Count(c.Left)} a day leave {Campaign.Why(c.LeftFor)}");
            if (c.Arrived >= 1) moves.Add($"{Count(c.Arrived)} a day arrive");
            return (lines.ToArray(), moves.Count > 0 ? string.Join(", ", moves) : $"{Count(c.Province.PeopleBefore)} lived here before the collapse");
        }
        if (_mode == MapMode.Wealth)
        {
            lines.Add($"{Count(c.Wealth)} caps saved, {One(c.WealthEach)} per 100 people");
            lines.Add($"Living standard {c.Life:0}");
            foreach (var work in Enum.GetValues<Livelihood>())
                if (c.PeopleIn(work) >= 1) lines.Add($"{Plural(work)}: {One(c.WealthEachOf(work))} caps, living {c.LifeOf(work):0}");
            return (lines.ToArray(), "");
        }
        var routes = _campaign.TradeRoutes.Where(r => r.A == c.Province || r.B == c.Province).ToArray();
        lines.Add($"Trade {One(c.TradeVolume)} goods a day, room for {One(routes.Sum(r => r.Capacity))}");
        foreach (var good in Enum.GetValues<Good>())
        {
            var net = c.NetImport(good);
            lines.Add($"{good} {One(c.PriceOf(good))} caps: makes {One(c.MadeOf(good))}, wants {One(c.WantedOf(good))}" + (MathF.Abs(net) < 0.05f ? "" : net > 0 ? $", buys {One(net)}" : $", sells {One(-net)}"));
        }
        var blocked = routes.Where(r => r.Blocked).Select(r => (r.A == c.Province ? r.B : r.A).Name).ToArray();
        return (lines.ToArray(), blocked.Length > 0 ? "Enemy troops stop the trade with " + string.Join(", ", blocked) : "");
    }
}
