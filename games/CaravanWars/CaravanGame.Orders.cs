using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// Everything the player clicks: choosing a faction, stores and speed, the orders for a county, offers
/// and news. Panels are laid out again every frame; a click is tested against the frame on screen.
/// </summary>
public sealed partial class CaravanGame
{
    private sealed record UiButton((Vector2 Corner, Vector2 Size) Box, Action? Press);

    private static readonly Vector4 Bright = new(0.26f, 0.19f, 0.15f, 0.95f);
    private static readonly Vector4 Dim = new(0.58f, 0.50f, 0.43f, 1f);
    private static readonly Vector4 Gain = new(0.62f, 0.80f, 0.46f, 1f);
    private static readonly Vector4 Bad = new(0.95f, 0.52f, 0.38f, 1f);

    private readonly List<(Vector2 Corner, Vector2 Size)> _blocks = new();
    private readonly List<UiButton> _buttons = new();
    /// <summary>Explains the row under the pointer.</summary>
    private string? _hint;
    private string? _toast;
    private double _toastUntil;
    /// <summary>Real time, which goes on while the game is paused.</summary>
    private double _seconds;
    private bool _endSeen;

    private void Toast(string text) => (_toast, _toastUntil) = (text, _seconds + 5);

    private void Lead(Faction f)
    {
        _campaign.Player = f;
        _campaign.ComputerPlays = true;
        _paused = true; // time to look around first
        _selected = f.Capital;
        _camera.MoveTo(f.Capital.Center, 330f, NorthUp);
        Log.Info($"Playing {f.Name}");
    }

    /// <summary>A panel that keeps clicks from reaching the map.</summary>
    private void Block(Renderer renderer, Vector2 corner, Vector2 size)
    {
        _blocks.Add((corner, size));
        HudFont.Panel(renderer, _font, corner, size, PanelColor);
    }

    private bool Button(Renderer renderer, Vector2 corner, Vector2 size, string text, Action? press, bool on = false, string? right = null)
    {
        var hot = _input.HasPointer && Inside((corner, size), _input.Pointer);
        _blocks.Add((corner, size));
        _buttons.Add(new UiButton((corner, size), press));
        HudFont.Panel(renderer, _font, corner, size, on ? Rust : hot && press is not null ? Bright with { X = 0.42f, Y = 0.28f, Z = 0.20f } : Bright, layer: 1);
        var font = HudFont.Size17;
        var y = corner.Y + (size.Y - font.Height) / 2;
        var indent = right is null ? (size.X - font.Measure(text)) / 2 : 10;
        font.Draw(renderer, _font, text, new Vector2(corner.X + indent, y), press is null ? Dim : Paper, layer: 2);
        if (right is not null) font.Draw(renderer, _font, right, new Vector2(corner.X + size.X - 10 - font.Measure(right), y), press is null ? Dim : Faded, layer: 2);
        return hot;
    }

    private void DrawFactionPick(Renderer renderer, int w, int h)
    {
        var big = HudFont.Size32;
        var font = HudFont.Size17;
        var size = new Vector2(Math.Min(1080, w - 40), 190 + _campaign.Factions.Count * 42);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), MathF.Round(Math.Max(70, h - size.Y - 14)));
        Block(renderer, corner, size);
        big.Draw(renderer, _font, "Who will you lead?", corner + new Vector2(24, 12), Paper);
        var y = corner.Y + 60;
        foreach (var f in _campaign.Factions)
        {
            Button(renderer, new Vector2(corner.X + 24, y), new Vector2(size.X - 48, 36), "", () => Lead(f), right: "");
            HudFont.Panel(renderer, _font, new Vector2(corner.X + 24, y), new Vector2(8, 36), MapView.ColorOf(f), layer: 2);
            font.Draw(renderer, _font, f.FullName, new Vector2(corner.X + 46, y + 8), Paper, layer: 2);
            font.Draw(renderer, _font, $"{f.City}. {f.Situation}", new Vector2(corner.X + 300, y + 8), Faded, layer: 2);
            y += 42;
        }
        Button(renderer, new Vector2(corner.X + 24, y), new Vector2(size.X - 48, 36), "", () => WatchGame(Environment.TickCount & 0xFFFF), right: "");
        font.Draw(renderer, _font, "Nobody", new Vector2(corner.X + 46, y + 8), Paper, layer: 2);
        font.Draw(renderer, _font, "Just watch: the computer plays all five until one is left", new Vector2(corner.X + 300, y + 8), Faded, layer: 2);
        y += 42;
        DrawBattleIntro(renderer, new Vector2(corner.X + 24, y + 8), size.X - 48);
    }

    private void DrawStores(Renderer renderer, int w)
    {
        var font = HudFont.Size17;
        List<(string Text, Vector4 Color)> parts = [($"Day {(int)_campaign.Days + 1}", Paper)];
        if (_campaign.Player is { } me)
        {
            var (stock, income) = (_campaign.StateOf(me).Stock, _campaign.IncomeOf(me));
            parts.AddRange([.. Pair("Food", stock.Food, income.Food), .. Pair("Fuel", stock.Fuel, income.Fuel), .. Pair("Scrap", stock.Scrap, income.Scrap)]);
        }
        const float gap = 9;
        var width = parts.Sum(p => font.Measure(p.Text) + gap) + 18;
        // Beside the mode buttons if there is room, otherwise under them.
        var bar = _buttons.Where(b => b.Box.Corner.Y < 100 && b.Box.Corner.X > 250).ToArray();
        var y = w - 20 - width > bar.Select(b => b.Box.Corner.X + b.Box.Size.X).DefaultIfEmpty(0).Max() + 10 ? 16f : bar.Max(b => b.Box.Corner.Y + b.Box.Size.Y) + 8;
        Block(renderer, new Vector2(w - 20 - width, y), new Vector2(width, font.Height + 14));
        var x = w - 20 - width + 12;
        foreach (var (text, color) in parts)
        {
            font.Draw(renderer, _font, text, new Vector2(x, y + 7), color, layer: 1);
            x += font.Measure(text) + gap;
        }

        y += font.Height + 18;
        x = w - 20;
        foreach (var (label, on, press) in new (string, bool, Action)[]
        {
            ("4x", !_paused && _campaign.Planning is null && _speed == 4, () => Run(4)), ("2x", !_paused && _campaign.Planning is null && _speed == 2, () => Run(2)), ("1x", !_paused && _campaign.Planning is null && _speed == 1, () => Run(1)), ("Pause", _paused || _campaign.Planning is not null, TogglePause),
        })
        {
            var size = new Vector2(font.Measure(label) + 22, font.Height + 10);
            x -= size.X;
            Button(renderer, new Vector2(x, y), size, label, press, on);
            x -= 4;
        }
        _actionsTop = y + font.Height + 18;

        static (string, Vector4)[] Pair(string name, float stock, float change) =>
            [($"  {name} {stock:0}", Paper), (change.ToString("+0.0;-0.0", CultureInfo.InvariantCulture), change < 0 ? Bad : Gain)];
    }

    private float _actionsTop;

    private void Run(int speed)
    {
        (_paused, _speed) = (false, speed);
        if (_campaign.Planning is { } b) Begin(b);
    }

    private void TogglePause()
    {
        if (_campaign.Planning is null) _paused = !_paused;
        else Run(_speed);
    }

    /// <summary>What the player can do with the selected county, with prices, or the reason it cannot be done.</summary>
    private void DrawActions(Renderer renderer, int w, int h)
    {
        if (_selected is not { } p || _campaign.StateOf(_campaign.Player!).IsOut) return;
        var me = _campaign.Player!;
        var county = _campaign.CountyOf(p);
        var rows = new List<(string Text, string Right, Action? Press, string? Hint, float Bar)>();

        void Title(string text) => rows.Add((text, "", null, null, -1));
        void Order(string text, string? why, string price, string hint, Action act) => rows.Add((text, why ?? price, why is null ? act : null, hint, -2));
        void Progress(string text, float done, float days) => rows.Add((text, $"{MathF.Ceiling(Math.Max(0, days)):0} days", null, null, Math.Clamp(done, 0, 1)));

        if (county.Owner == me)
        {
            if (county.Has(BuildingKind.Barracks))
            {
                // Progress takes the title's place, and refused orders stay listed: if rows vanished, the next click would hit something else.
                if (county.Recruiting is { } unit) Progress($"Training {Rules.Of(unit).Name.ToLowerInvariant()}", 1 - county.RecruitDaysLeft / Rules.Of(unit).Days, county.RecruitDaysLeft);
                else Title("Recruit");
                foreach (var kind in Enum.GetValues<UnitKind>())
                {
                    var rule = Rules.Of(kind);
                    Order($"{rule.Men} {rule.Name.ToLowerInvariant()}", _campaign.CannotRecruit(me, p, kind), rule.Cost.ToString(), $"{rule.Effect}. {rule.Days:0} days, then uses {Daily(rule.Upkeep)} a day", () => _campaign.Recruit(me, p, kind));
                }
            }
            if (county.Project is { } job) Progress((job.Kind == ProjectKind.Building ? "Building " : "Repairing ") + job.Name, job.Done, job.DaysLeft);
            else Title($"Build ({county.Buildings.Count} of {_campaign.SlotsIn(p)} places used)");
            if (county.Buildings.Count < _campaign.SlotsIn(p))
                foreach (var kind in Enum.GetValues<BuildingKind>().Where(k => !county.Has(k)))
                    Order(Rules.Of(kind).Name, _campaign.CannotBuild(me, p, kind), Rules.Of(kind).Cost.ToString(), $"{Rules.Of(kind).Effect}. {Rules.Of(kind).Days:0} days", () => _campaign.Build(me, p, kind));
            var ruins = _campaign.Infrastructure.SitesIn(p).Where(s => !county.IsRestored(s)).ToArray();
            var road = _campaign.Infrastructure.InterstatesIn(p).Count > 0 && !county.RoadRepaired;
            Order("Send relief", _campaign.CannotSendRelief(me, p), Rules.ReliefCost.ToString(), $"Up to +{Rules.ReliefHappiness:0} happiness here, fading over a few weeks. Also softens the anger of a conquered county", () => _campaign.SendRelief(me, p));
            if (county.SelfRule) Order("End self-rule", null, "", "Full taxes again, and people who will not forget it soon", () => _campaign.EndSelfRule(me, p));
            else if (p != _campaign.StateOf(me).Capital)
                Order("Grant self-rule", _campaign.CannotGrantSelfRule(me, p), $"-{(1 - Rules.SelfRuleShare) * 100:0}% taxes", "They run their own affairs. Nobody minds being ruled by strangers or from far away any more", () => _campaign.GrantSelfRule(me, p));
            if (ruins.Length > 0 || road) Title("Restore");
            foreach (var site in ruins)
                Order(site.Name, _campaign.CannotRestore(me, site), Rules.Of(site.Kind).Cost.ToString(), $"{Rules.Of(site.Kind).Effect}. {Rules.Of(site.Kind).Days:0} days", () => _campaign.Restore(me, site));
            if (road) Order(string.Join(", ", _campaign.Infrastructure.InterstatesIn(p).Take(3)), _campaign.CannotRepairRoad(me, p), Rules.RoadCost.ToString(), $"Faster marching between repaired counties, {Rules.RoadYield.Gain()}. {Rules.RoadDays:0} days", () => _campaign.RepairRoad(me, p));
        }
        else if (county.Owner is { } them)
        {
            var r = _campaign.Between(me, them);
            var truce = r.Stance == Stance.Peace && r.TruceUntil > _campaign.Days;
            Title($"{them.Name}: {(r.Stance == Stance.War ? "at war with you" : r.Stance == Stance.Alliance ? "your ally" : truce ? "truce" : "at peace")}{(r.Trade ? ", trading" : "")}");
            Title($"Their opinion of you: {_campaign.Opinion(them, me):0}");
            if (r.Stance == Stance.War) Order("Offer peace", _campaign.WhyRefuse(me, them, OfferKind.Peace), "They will accept", $"Ends the war with a truce of {Rules.TruceDays:0} days", () => _campaign.Propose(me, them, OfferKind.Peace));
            else
            {
                if (!r.Trade) Order("Offer trade", _campaign.WhyRefuse(me, them, OfferKind.Trade), "They will accept", "Both sides get " + Daily(Rules.TradeYield) + " a day, and your people may trade across the border", () => _campaign.Propose(me, them, OfferKind.Trade));
                if (r.Stance != Stance.Alliance) Order("Offer alliance", _campaign.WhyRefuse(me, them, OfferKind.Alliance), "They will accept", "Armies may pass, and they defend you when attacked", () => _campaign.Propose(me, them, OfferKind.Alliance));
                Order("Send a gift", _campaign.StateOf(me).Stock.Covers(Rules.GiftCost) ? null : "Cannot afford it", Rules.GiftCost.ToString(), $"+{Rules.GiftOpinion:0} opinion", () => _campaign.SendGift(me, them));
                Order("Declare war", _campaign.CannotDeclareWar(me, them), "", r.Stance == Stance.Alliance ? "Betrayal: every faction will hold it against you" : "Opens their land to your armies. The others will think less of you", () => _campaign.DeclareWar(me, them));
            }
        }
        else
        {
            Title($"Your influence: {county.InfluenceOf(me):0}");
            Order("Send envoys", _campaign.CannotSendEnvoy(me, p), _campaign.EnvoyCostFor(me).ToString(), $"+{Rules.EnvoyInfluence:0} influence, every {Rules.EnvoyWait:0} days", () => _campaign.SendEnvoy(me, p));
            Order("Annex peacefully", _campaign.CannotAnnex(me, p), "Ready to join", $"Needs {Rules.AnnexInfluence:0} influence and a clear lead", () => _campaign.Annex(me, p));
            Title($"Or march in: {_campaign.DaysToTake(me, p).ToString("0.0", CultureInfo.InvariantCulture)} days to take{(county.Zones.Count > 1 ? $", {county.Zones.Count} zones" : "")}");
        }

        // The army goes last, so its rows do not push the others around when it comes or goes.
        if (ArmyIn(p) is { } army && army.Faction == me)
        {
            Title($"{army.Name}: {(army.IsCutOff ? "cut off, " : "")}supplies {army.Supply:0}%");
            var why = _campaign.CannotSignUp(army);
            rows.Add(($"Sign up locals: {(army.SignsUp ? "on" : "off")}", !army.SignsUp ? "" : why ?? $"{_campaign.VolunteersFor(army).ToString("0.#", CultureInfo.InvariantCulture)} a day", () => _campaign.SetSignUp(army, !army.SignsUp),
                $"Where it stands, people without work or in need join as militia, for {Daily(Rules.Of(UnitKind.Militia).Cost)} per {Rules.Of(UnitKind.Militia).Men}. They leave the county's population. Stops while you have less than {Rules.SignUpSpare:0} food a day to spare", -2));
            Order($"Send {Rules.SentHome} home", _campaign.CannotSendHome(army), "", "They become ordinary people of this county again, militia first. Also stops signing up", () => _campaign.SendHome(army));
        }

        var font = HudFont.Size17;
        const float width = 350, pad = 10;
        // Long lists squeeze a little to keep clear of the help line in a small window.
        var rowHeight = Math.Clamp(MathF.Floor((h - _actionsTop - 120) / Math.Max(1, rows.Count)), 22, 28);
        var size = new Vector2(width, rows.Count * rowHeight + pad * 2);
        var corner = new Vector2(w - 20 - width, _actionsTop);
        Block(renderer, corner, size);
        _ordersEnd = corner.Y + size.Y;
        var y = corner.Y + pad;
        foreach (var row in rows)
        {
            var box = new Vector2(corner.X + pad, y);
            var rowSize = new Vector2(width - pad * 2, rowHeight - 3);
            if (row.Bar == -1) font.Draw(renderer, _font, row.Text, box + new Vector2(0, 3), Faded, layer: 1);
            else if (row.Bar >= 0)
            {
                HudFont.Panel(renderer, _font, box, rowSize, Bright, layer: 1);
                HudFont.Panel(renderer, _font, box, rowSize with { X = rowSize.X * row.Bar }, Rust, layer: 1);
                font.Draw(renderer, _font, row.Text, box + new Vector2(10, 2), Paper, layer: 2);
                font.Draw(renderer, _font, row.Right, box + new Vector2(rowSize.X - 10 - font.Measure(row.Right), 2), Paper, layer: 2);
            }
            else if (Button(renderer, box, rowSize, row.Text, row.Press, right: row.Right)) _hint = row.Hint;
            y += rowHeight;
        }
        if (_hint is null || _hintInLegend) return;
        var lines = Wrap(font, _hint, width - pad * 2);
        var hintSize = new Vector2(width, lines.Count * (font.Height + 2) + 12);
        Block(renderer, new Vector2(corner.X, corner.Y + size.Y + 4), hintSize);
        for (var i = 0; i < lines.Count; i++) font.Draw(renderer, _font, lines[i], new Vector2(corner.X + pad, corner.Y + size.Y + 10 + i * (font.Height + 2)), Paper, layer: 1);
    }

    /// <summary>How far down the orders reach in this frame.</summary>
    private float _ordersEnd;

    /// <summary>The latest news that concerns the player or everyone, above the help line.</summary>
    private void DrawNews(Renderer renderer, int w, int h)
    {
        var font = HudFont.Size17;
        var me = _campaign.Player;
        bool Mine(Message m) => me is null || m.About.Contains(me);
        var news = _campaign.Log.Where(m => _campaign.Days - m.Day < 8 && (m.Major || (me is not null && Mine(m)))).TakeLast(5).Select(m => (m.Text, Color: Mine(m) ? Paper : Faded)).ToList();
        if (_toast is not null && _seconds < _toastUntil) news.Add((_toast, Bad));
        else _toast = null;
        var y = h - 64f - news.Count * (font.Height + 4);
        var right = _ordersEnd > y ? w - 378f : w - 20f; // beside a long list of orders, not over it
        _ordersEnd = 0;
        foreach (var (text, color) in news)
        {
            var width = font.Measure(text);
            HudFont.Panel(renderer, _font, new Vector2(right - width - 16, y), new Vector2(width + 16, font.Height + 3), PanelColor);
            font.Draw(renderer, _font, text, new Vector2(right - 8 - width, y + 1), color, layer: 1);
            y += font.Height + 4;
        }
    }

    private bool _firstStepsSeen;

    /// <summary>For the first days: how a faction grows.</summary>
    private void DrawFirstSteps(Renderer renderer)
    {
        if (_firstStepsSeen || _campaign.Days > 10 || MyBattle is not null || _result is not null || _campaign.Offers.Count > 0) return;
        var font = HudFont.Size17;
        const float wide = 440;
        List<string> lines =
        [
            .. Wrap(font, "1. Click a county next to yours and send envoys. Do it again until you can annex it: that is how you grow without a fight.", wide - 32),
            .. Wrap(font, "2. Click your capital and build a farm. Armies eat a lot.", wide - 32),
            .. Wrap(font, "3. Recruit there, before a neighbor finds you weak.", wide - 32),
        ];
        var corner = new Vector2(284, _underModes + 12);
        var size = new Vector2(wide, 90 + lines.Count * (font.Height + 2));
        Block(renderer, corner, size);
        HudFont.Panel(renderer, _font, corner, new Vector2(wide, 3), Rust, layer: 1);
        HudFont.Size32.Draw(renderer, _font, "What to do first", corner + new Vector2(16, 4), Paper);
        for (var i = 0; i < lines.Count; i++) font.Draw(renderer, _font, lines[i], corner + new Vector2(16, 46 + i * (font.Height + 2)), Paper);
        if (_paused) font.Draw(renderer, _font, "The game is paused. Press 1x to start", corner + new Vector2(16, size.Y - 33), Faded);
        Button(renderer, corner + size - new Vector2(106, 38), new Vector2(90, 28), "Got it", () => _firstStepsSeen = true);
    }

    private void DrawOffers(Renderer renderer, int w, int h)
    {
        var me = _campaign.Player!;
        var won = _campaign.Factions.All(f => f == me || _campaign.StateOf(f).IsOut);
        if ((_campaign.StateOf(me).IsOut || won) && !_endSeen)
        {
            Ask(renderer, w, won ? $"Tennessee is yours. It took {_campaign.Days:0} days." : $"{me.Name} has fallen.", ("Keep watching", () => _endSeen = true));
            return;
        }
        if (_campaign.Offers.Count == 0)
        {
            DrawResult(renderer, w);
            return;
        }
        var offer = _campaign.Offers[0];
        Ask(renderer, w, offer.Kind switch
        {
            OfferKind.Peace => $"{offer.From.Name} asks for peace",
            OfferKind.Trade => $"{offer.From.Name} offers to trade: {Daily(Rules.TradeYield)} a day for each of you",
            OfferKind.Join => $"{offer.From.Name} wants to join you. Whoever it rose against will hold it against you",
            _ => $"{offer.From.Name} offers an alliance",
        }, ("Accept", () => _campaign.Answer(offer, true)), ("Refuse", () => _campaign.Answer(offer, false)));
    }

    private void Ask(Renderer renderer, int w, string text, params (string Label, Action Press)[] answers)
    {
        var font = HudFont.Size17;
        var size = new Vector2(Math.Max(300, font.Measure(text) + 48), 92);
        var corner = new Vector2(MathF.Round((w - size.X) / 2), 110);
        Block(renderer, corner, size);
        HudFont.Panel(renderer, _font, corner, new Vector2(size.X, 3), Rust, layer: 1);
        font.Draw(renderer, _font, text, corner + new Vector2((size.X - font.Measure(text)) / 2, 18), Paper, layer: 1);
        var x = corner.X + (size.X - answers.Length * 130 + 10) / 2;
        foreach (var (label, press) in answers)
        {
            Button(renderer, new Vector2(x, corner.Y + 50), new Vector2(120, 28), label, press);
            x += 130;
        }
    }
}
