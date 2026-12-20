using System.Globalization;
using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>The whole state of a game as text, to tell whether two games are really the same.</summary>
public sealed partial class Campaign
{
    /// <summary>One line for each county, army, faction and so on, with every digit. New state belongs here too, or tests will not see it drift.</summary>
    public string[] Digest()
    {
        var lines = new List<string>();
        void Line(string what, params object?[] values) => lines.Add(what + " " + string.Join(" ", values.Select(Show)));

        Line("time", _steps, _owed, _nextArmy, _risings);
        foreach (var f in Factions)
        {
            var t = StateOf(f);
            Line("faction", f, t.Stock.Food, t.Stock.Fuel, t.Stock.Scrap, t.Levy, t.Creed, t.Grief, t.Capital, t.Starving, t.Aim, t.Held);
            foreach (var o in Factions)
            {
                if (o == f) continue;
                var r = Between(f, o);
                Line("relation", f, o, Opinion(f, o), r.Stance, r.Trade, r.TruceUntil, r.Since);
            }
        }
        foreach (var o in _offers) Line("offer", o.From, o.Kind, o.Expires);
        foreach (var c in _counties)
        {
            Line("county", c.Province, c.Owner, c.Life, c.Arrived, c.Left, c.LeftFor, c.RoadRepaired, c.Recruiting, c.RecruitDaysLeft, c.Capturer, c.CaptureProgress, c.Pressing);
            Line(" people", c.Folk, c.Savings, c.Lives, c.Jobs, c.Unmet, c.Lacks);
            Line(" market", c.Price, c.Store, c.Made, c.Wanted, c.Got, c.In, c.Out);
            Line(" cultures", c.Mix, c.Moods, c.Grudge, c.Relief, c.Drafted, c.Anger, c.QuietUntil, c.Risings, c.SelfRule, c.Ruled);
            Line(" influence", c.Influence, c.EnvoyDay);
            Line(" works", c.BuildingList, c.RestoredSites.Select(s => s.Name).Order(StringComparer.Ordinal), c.Project?.Name, c.Project?.DaysLeft);
            foreach (var z in c.Zones) Line(" zone", z.Name, z.Owner, z.Watch, z.DaysAlone);
        }
        foreach (var e in Edges) Line("trade", e.A, e.B, e.Flow, e.Capacity, e.Blocked);
        foreach (var m in _migrants) Line("migrants", m.From, m.Province, m.Reason, m.Count, m.Savings, m.Mix, m.Progress, m.Path);
        foreach (var a in _armies)
            Line("army", a.Id, a.Name, a.Faction, a.Men, a.Province, a.Path, a.Progress, a.CameFrom, a.ArrivedAt, a.RestUntil, a.Supply, a.IsCutOff, a.IsFighting, a.IsRetreating, a.SignsUp, a.Joined);
        foreach (var b in _battles)
        {
            var s = b.Skirmish;
            Line("battle", b.Province, b.Zone.Name, b.Sides, b.StartDay, b.StartMen, s.Time, s.HasBegun, s.Plans, s.Resolves, s.AutoReserves);
            foreach (var q in s.Squads)
            {
                Line(" squad", q.Id, q.Side, q.Army.Id, q.Kind, q.Men, q.Morale, q.Position, q.Facing, q.Goal, q.IsReserve, q.IsRouting, q.IsGone, q.IsHidden, q.DugIn);
                foreach (var m in q.Soldiers) Line("  soldier", m.Id, m.Position, m.Facing, m.IsDead);
            }
        }
        foreach (var m in _log) Line("news", m.Day, m.Text);
        return lines.ToArray();

        static string Show(object? x) => x switch
        {
            null => "-",
            string s => s,
            Faction f => f.Id,
            Province p => p.Fips.ToString(CultureInfo.InvariantCulture),
            Vector2 v => Show(v.X) + "," + Show(v.Y),
            System.Collections.IEnumerable many => "[" + string.Join(" ", many.Cast<object?>().Select(Show)) + "]",
            _ => Convert.ToString(x, CultureInfo.InvariantCulture)!, // enough digits to tell any two numbers apart
        };
    }
}
