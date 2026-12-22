using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// Everything the player clicks on the map: stores and speed, the orders for a county, offers
/// and news. Panels are laid out again every frame; a click is tested against the frame on screen.
/// </summary>
public sealed partial class CaravanGame
{
    private sealed record UiButton((Vector2 Corner, Vector2 Size) Box, Action? Press);

    /// <summary>A row or button on a panel, and the same under the pointer.</summary>
    private static readonly Vector4 Bright = new(0.725f, 0.757f, 0.796f, 1f), Hot = new(0.655f, 0.694f, 0.741f, 1f);
    /// <summary>Text of what cannot be done now.</summary>
    private static readonly Vector4 Dim = new(0.50f, 0.54f, 0.59f, 1f);
    private static readonly Vector4 Gain = new(0.10f, 0.52f, 0.36f, 1f);
    private static readonly Vector4 Bad = new(0.75f, 0.14f, 0.16f, 1f);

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

    private bool Button(Renderer renderer, Vector2 corner, Vector2 size, string text, Action? press, bool on = false, string? right = null, string? tip = null, Icon? icon = null)
    {
        var hot = _input.HasPointer && Inside((corner, size), _input.Pointer);
        _blocks.Add((corner, size));
        _buttons.Add(new UiButton((corner, size), press));
        PointedRow(renderer, corner, size, on ? Rust : hot && press is not null ? Hot : Bright);
        var ink = on ? Vector4.One : press is null ? Dim : Paper;
        var font = HudFont.Size17;
        var y = MathF.Round(corner.Y + (size.Y - font.Height) / 2);
        var left = corner.X + 12;
        if (icon is { } picture)
        {
            var d = size.Y - 4;
            DrawIcon(renderer, Icon.Disc, new Vector2(left - 2, corner.Y + 2), new Vector2(d), new Vector4(0.95f, 0.96f, 0.98f, 1), layer: 2);
            DrawIcon(renderer, picture, new Vector2(left - 2 + d * 0.14f, corner.Y + 2 + d * 0.14f), new Vector2(d * 0.72f), press is null ? new Vector4(1, 1, 1, 0.55f) : Vector4.One, layer: 3);
            left += d + 4;
        }
        var indent = right is null && icon is null ? (size.X - font.Measure(text)) / 2 : left - corner.X;
        font.Draw(renderer, _font, text, new Vector2(corner.X + indent, y), ink, layer: 2);
        if (right is not null) font.Draw(renderer, _font, right, new Vector2(corner.X + size.X - 14 - font.Measure(right), y), on ? Vector4.One : press is null ? Dim : Faded, layer: 2);
        Tip(corner, size, tip);
        return hot;
    }

    /// <summary>The strip at the top left: what is in store, and recruits. Green while it grows, red while it shrinks.</summary>
    private void DrawStores(Renderer renderer, int w)
    {
        _actionsTop = 128;
        if (_campaign.Player is not { } me) return;
        var (stock, income) = (_campaign.StateOf(me).Stock, _campaign.IncomeOf(me));
        var (ready, pool) = _campaign.RecruitsOf(me);
        var font = HudFont.Display26;
        var items = new (Icon Icon, string Text, Vector4 Color, string Tip)[]
        {
            (Icon.Food, $"{stock.Food:0}", income.Food < 0 ? Bad : Gain, $"Food: {stock.Food:0} in store, {Signed(income.Food)} a day. [Food] feeds your people and your armies."),
            (Icon.Fuel, $"{stock.Fuel:0}", income.Fuel < 0 ? Bad : Gain, $"Fuel: {stock.Fuel:0} in store, {Signed(income.Fuel)} a day. [Fuel] runs vehicles and aircraft."),
            (Icon.Scrap, $"{stock.Scrap:0}", income.Scrap < 0 ? Bad : Gain, $"Scrap: {stock.Scrap:0} in store, {Signed(income.Scrap)} a day. [Scrap] pays for buildings and repairs."),
            (Icon.Recruits, $"{ready}({pool})", ready > 0 ? Gain : Bad, $"[Manpower]: {ready} ready to serve now, out of a pool of {pool} who could fight for you. About {pool * Rules.ManpowerRefill * me.Doctrine.Volunteers:0} more become ready each day. Every soldier you recruit, sign up or send to a [Battalion|battalion] comes out of it."),
        };
        const float h = 40, icon = 34;
        var width = 14 + items.Sum(i => icon + 6 + font.Measure(i.Text) + 18);
        _blocks.Add((Vector2.Zero, new Vector2(width, h + 10)));
        HudFont.Panel(renderer, _font, Vector2.Zero, new Vector2(width, h), PanelColor);
        DrawIcon(renderer, Icon.Slant, new Vector2(0, h), new Vector2(width, 14), PanelColor, layer: 0);
        var x = 14f;
        foreach (var (pic, text, color, tip) in items)
        {
            var start = x;
            DrawIcon(renderer, pic, new Vector2(x, 3), icon);
            x += icon + 6;
            font.Draw(renderer, _font, text, new Vector2(x, MathF.Round((h - font.Height) / 2) + 2), color, layer: 1);
            x += font.Measure(text) + 18;
            Tip(new Vector2(start, 0), new Vector2(x - start, h), tip);
        }

        static string Signed(float v) => v.ToString("+0.0;-0.0", CultureInfo.InvariantCulture);
    }

    /// <summary>Top right: the date and hour, and the play button and speed.</summary>
    private void DrawClock(Renderer renderer, int w)
    {
        var font = HudFont.Plain18;
        var date = _campaign.Date.ToString("MMM d, HH:mm yyyy", CultureInfo.InvariantCulture);
        var size = new Vector2(Math.Max(216, font.Measure(date) + 60), 52);
        var corner = new Vector2(w - 16 - size.X, 8);
        _blocks.Add((corner, size));
        Pill(renderer, corner, size, PanelColor);
        font.Draw(renderer, _font, date, new Vector2(MathF.Round(corner.X + (size.X - font.Measure(date)) / 2), corner.Y + (size.Y - font.Height) / 2), Paper, layer: 1);
        Tip(corner, size, $"Day {(int)_campaign.Days + 1} of the campaign. The world moves an hour at a time: see [Ticks].");

        var running = !_paused && _campaign.Planning is null && _campaign.Pending.All(e => e.Faction != _campaign.Player);
        var button = new Vector2(50, 40);
        var speedText = $"{_speed}X";
        var big = HudFont.Display26;
        var speedSize = new Vector2(big.Measure(speedText) + 16, 40);
        var playAt = new Vector2(corner.X + size.X / 2 - (button.X + 8 + speedSize.X) / 2, corner.Y + size.Y + 10);
        var hot = _input.HasPointer && Inside((playAt, button), _input.Pointer);
        _blocks.Add((playAt, button));
        _buttons.Add(new UiButton((playAt, button), TogglePause));
        HudFont.Panel(renderer, _font, playAt, button, hot ? Hot : PanelColor, layer: 0);
        DrawIcon(renderer, running ? Icon.Pause : Icon.Play, playAt + new Vector2((button.X - button.Y) / 2, 0), new Vector2(button.Y), Paper, layer: 1);
        Tip(playAt, button, running ? "Pause (P)" : "Play (P)");
        var speedAt = new Vector2(playAt.X + button.X + 8, playAt.Y);
        var speedHot = _input.HasPointer && Inside((speedAt, speedSize), _input.Pointer);
        _blocks.Add((speedAt, speedSize));
        _buttons.Add(new UiButton((speedAt, speedSize), () => Run(_speed % HoursPerSecond.Length + 1)));
        big.Draw(renderer, _font, speedText, new Vector2(speedAt.X + 8, speedAt.Y + (speedSize.Y - big.Height) / 2 + 2), speedHot ? Rust : Paper, layer: 1);
        Tip(speedAt, speedSize, $"Speed {_speed} of {HoursPerSecond.Length}: {HoursPerSecond[_speed - 1]:0} hours a second. Click for the next speed, or press + and -. [Ticks]");
        _actionsTop = playAt.Y + button.Y + 14;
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
    /// <summary>"Gun trucks" in the middle of a sentence; names like Red Guards keep their capitals.</summary>
    private static string Plain(string name) => name.Split(' ') is { Length: > 1 } words && char.IsUpper(words[1][0]) ? name : name.ToLowerInvariant();

    private void DrawActions(Renderer renderer, int w, int h)
    {
        _ordersIn.Clear();
        if (_selected is not { } p || _campaign.StateOf(_campaign.Player!).IsOut) return;
        var me = _campaign.Player!;
        var county = _campaign.CountyOf(p);
        var rows = new List<(string Text, string Right, Action? Press, string? Hint, float Bar, Icon? Icon)>();
        Icon? next = null;

        void Title(string text) => rows.Add((text, "", null, null, -1, null));
        void Order(string text, string? why, string price, string hint, Action act)
        {
            rows.Add((text, why ?? price, why is null ? act : null, why is null ? hint : $"{hint}. Not now: {why}", -2, next));
            next = null;
        }
        void Progress(string text, float done, float days) => rows.Add((text, Hours(days), null, null, Math.Clamp(done, 0, 1), null));
        // Each kind of order lives in the map mode it belongs to; the others only mark their badges.
        bool In(params MapMode[] modes)
        {
            _ordersIn.UnionWith(modes);
            return modes.Contains(_mode);
        }

        if (county.Owner == me)
        {
            var recruits = me.Doctrine.Roster.Where(k => county.Has(Rules.Of(k).Flies ? BuildingKind.Airfield : BuildingKind.Barracks)).ToArray();
            if (recruits.Length > 0 && In(MapMode.Troops))
            {
                // Progress takes the title's place, and refused orders stay listed: if rows vanished, the next click would hit something else.
                if (county.Recruiting is { } unit) Progress($"Training {Plain(Rules.Of(unit).Name)}", 1 - county.RecruitDaysLeft / Campaign.BatchDays(unit, county.RecruitSquads, me.Doctrine), county.RecruitDaysLeft);
                else Title("Recruit");
                var batch = _campaign.BatchOf(me);
                var more = Rules.Batches[(Array.IndexOf(Rules.Batches, batch) + 1) % Rules.Batches.Length];
                rows.Add(($"Batch: {batch} squad{(batch == 1 ? "" : "s")}", "", () => _campaign.SetBatch(me, more),
                    $"Train one, two or four squads at once. Each costs the same; a batch of {Rules.Batches[^1]} takes {Rules.Percent(Rules.BatchTime * (Rules.Batches[^1] - 1))} longer than one squad", -2, Icon.Recruits));
                foreach (var kind in recruits)
                {
                    var rule = Rules.Of(kind);
                    next = UnitIcon(kind);
                    Order($"{rule.Men * batch / (rule.Flies ? rule.Crew : 1)} {Plain(rule.Name)}", _campaign.CannotRecruit(me, p, kind), (rule.Cost * batch).ToString(), $"{rule.Effect}. {Campaign.BatchDays(kind, batch, me.Doctrine):0.#} days{(me.Doctrine.RecruitTraining > 0 ? $", and they come out [Training|trained]" : "")}, then each squad uses {Daily(rule.Upkeep)} a day{(rule.Flies ? ". Aircraft cannot hold land" : "")}. The men come out of your [Manpower|manpower]", () => _campaign.Recruit(me, p, kind));
                }
            }
            if (county.Has(BuildingKind.Barracks) && In(MapMode.Troops))
            {
                Title("Battalions");
                foreach (var plan in Campaign.PlansFor(me.Doctrine))
                {
                    var first = Rules.Of(plan.Parts[0].Kind);
                    next = UnitIcon(plan.Parts[^1].Kind);
                    Order(plan.Name, _campaign.CannotForm(me, p, plan), first.Cost.ToString(),
                        $"{Capital(plan.Describe())}: {plan.Men} men. It starts with one squad and fills itself from your [Manpower|manpower] wherever it stands on your land in supply, as fast as each squad trains, paying for every man as he comes", () => _campaign.Form(me, p, plan));
                }
            }
            var building = In(MapMode.Infrastructure);
            if (!building) { }
            else if (county.Project is { } job) Progress((job.Kind == ProjectKind.Building ? "Building " : "Repairing ") + job.Name, job.Done, job.DaysLeft);
            else Title($"Build ({county.Buildings.Count} of {_campaign.SlotsIn(p)} places used)");
            if (building && county.Buildings.Count < _campaign.SlotsIn(p))
                foreach (var kind in Enum.GetValues<BuildingKind>().Where(k => !county.Has(k)))
                {
                    next = BuildingIcon(kind);
                    Order(Rules.Of(kind).Name, _campaign.CannotBuild(me, p, kind), Rules.Of(kind).Cost.ToString(), $"{Rules.Of(kind).Effect}. {Rules.Of(kind).Days:0} days", () => _campaign.Build(me, p, kind));
                }
            var ruins = _campaign.Infrastructure.SitesIn(p).Where(s => !county.IsRestored(s)).ToArray();
            var road = _campaign.Infrastructure.InterstatesIn(p).Count > 0 && !county.RoadRepaired;
            if (In(MapMode.Population, MapMode.Happiness))
            {
            next = Icon.Relief;
            Order("Send relief", _campaign.CannotSendRelief(me, p), Rules.ReliefCost.ToString(), $"Up to +{Rules.ReliefHappiness:0} happiness here, fading over a few weeks. Also softens the anger of a conquered county", () => _campaign.SendRelief(me, p));
            if (county.SelfRule) Order("End self-rule", null, "", "Full taxes again, and people who will not forget it soon", () => _campaign.EndSelfRule(me, p));
            else if (p != _campaign.StateOf(me).Capital)
                Order("Grant self-rule", _campaign.CannotGrantSelfRule(me, p), $"-{(1 - Rules.SelfRuleShare) * 100:0}% taxes", "They run their own affairs. Nobody minds being ruled by strangers or from far away any more", () => _campaign.GrantSelfRule(me, p));
            }
            if ((ruins.Length > 0 || road) && In(MapMode.Infrastructure))
            {
            Title("Restore");
            foreach (var site in ruins)
            {
                next = Icon.Restore;
                Order(site.Name, _campaign.CannotRestore(me, site), Rules.Of(site.Kind).Cost.ToString(), $"{Rules.Of(site.Kind).Effect}. {Rules.Of(site.Kind).Days:0} days", () => _campaign.Restore(me, site));
            }
            next = Icon.Roads;
            if (road) Order(string.Join(", ", _campaign.Infrastructure.InterstatesIn(p).Take(3)), _campaign.CannotRepairRoad(me, p), Rules.RoadCost.ToString(), $"Faster marching between repaired counties, {Rules.RoadYield.Gain()}. {Rules.RoadDays:0} days", () => _campaign.RepairRoad(me, p));
            }
        }
        else if (county.Owner is { } them && In(MapMode.Factions, MapMode.Diplomacy))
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
        else if (county.Owner is null && In(MapMode.Factions, MapMode.Influence))
        {
            Title($"Your influence: {county.InfluenceOf(me):0}");
            Order("Send envoys", _campaign.CannotSendEnvoy(me, p), _campaign.EnvoyCostFor(me).ToString(), $"+{Rules.EnvoyInfluence:0} influence, every {Rules.EnvoyWait:0} days", () => _campaign.SendEnvoy(me, p));
            Order("Annex peacefully", _campaign.CannotAnnex(me, p), "Ready to join", $"Needs {Rules.AnnexInfluence:0} influence and a clear lead", () => _campaign.Annex(me, p));
            Title($"Or march in: {_campaign.DaysToTake(me, p).ToString("0.0", CultureInfo.InvariantCulture)} days to take{(county.Zones.Count > 1 ? $", {county.Zones.Count} zones" : "")}");
        }

        // The army goes last, so its rows do not push the others around when it comes or goes.
        if (ArmyIn(p) is { } army && army.Faction == me && In(MapMode.Troops))
        {
            Title($"{army.Name}: {(army.IsCutOff ? "cut off, " : "")}supplies {army.Supply:0}%");
            var why = _campaign.CannotSignUp(army);
            if (me.Doctrine.SignUps) rows.Add(($"Sign up locals: {(army.SignsUp ? "on" : "off")}", !army.SignsUp ? "" : why ?? $"{_campaign.VolunteersFor(army).ToString("0.#", CultureInfo.InvariantCulture)} a day", () => _campaign.SetSignUp(army, !army.SignsUp),
                $"Where it stands, [Manpower|recruits] join as {Plain(Rules.Of(me.Doctrine.Volunteer).Name)}, for {Daily(Rules.Of(me.Doctrine.Volunteer).Cost)} per {Rules.Of(me.Doctrine.Volunteer).Men}. They leave the county's population. Stops while you have less than {Rules.SignUpSpare:0} [Food|food] a day to spare", -2, Icon.Recruits));
            Order($"Send {Rules.SentHome} home", _campaign.CannotSendHome(army), "", "They become ordinary people of this county again, militia first. Also stops signing up", () => _campaign.SendHome(army));
            if (army.Plan is { } plan)
                rows.Add(($"Reinforce: {(army.Reinforces ? "on" : "off")}", $"{army.Troops} of {plan.Men}", () => _campaign.SetReinforce(army, !army.Reinforces),
                    $"A {plan.Name.ToLowerInvariant()}: {plan.Describe()}. " + (army.IsFull ? "It is at full strength." : _campaign.CannotReinforce(army) is { } stop ? $"Not filling up now: {stop}." : "It is filling up from your [Manpower|manpower].") + " It costs more to keep the further it is from your land", -2, Icon.Recruits));
            if (_campaign.HeldAgainst(county, me) is { } held)
                rows.Add(($"Storm {held.Name}: {(army.Storms ? "on" : "off")}", $"{held.Watch:0} militia", () => _campaign.SetStorm(army, !army.Storms),
                    $"{held.Owner!.Name} holds part of this city with a [Watch|watch] of its own. Your army keeps to its own streets until you order it in; then it fights for one zone after another", -2, Icon.Rifle));
        }

        var font = HudFont.Size17;
        const float width = 380, pad = 14;
        if (rows.Count == 0) return;
        var title = _mode switch
        {
            MapMode.Troops => "Army",
            MapMode.Infrastructure => "Build and restore",
            MapMode.Population or MapMode.Happiness => "People",
            _ => county.Owner is { } owner ? owner.Name : "Free land",
        };
        // Long lists squeeze a little to keep clear of the bottom of a small window.
        var rowHeight = Math.Clamp(MathF.Floor((h - _actionsTop - 110) / Math.Max(1, rows.Count)), 24, 32);
        var size = new Vector2(width, rows.Count * rowHeight + pad + HudFont.Display26.Height + 16);
        var corner = new Vector2(w - 16 - width, _actionsTop);
        var y = Banner(renderer, corner, size, title);
        _ordersEnd = corner.Y + size.Y + 28;
        foreach (var row in rows)
        {
            var box = new Vector2(corner.X + pad, y);
            var rowSize = new Vector2(width - pad * 2, rowHeight - 4);
            if (row.Bar == -1) Heading(renderer, row.Text, box + new Vector2(0, (rowHeight - HudFont.Display20.Height) / 2), rowSize.X, centred: true);
            else if (row.Bar >= 0)
            {
                PointedRow(renderer, box, rowSize, Bright);
                PointedRow(renderer, box, rowSize with { X = Math.Max(rowSize.Y, rowSize.X * row.Bar) }, Rust, layer: 1);
                var ty = MathF.Round(box.Y + (rowSize.Y - font.Height) / 2);
                font.Draw(renderer, _font, row.Text, new Vector2(box.X + 14, ty), Paper, layer: 2);
                font.Draw(renderer, _font, row.Right, new Vector2(box.X + rowSize.X - 14 - font.Measure(row.Right), ty), Paper, layer: 2);
            }
            else Button(renderer, box, rowSize, row.Text, row.Press, right: row.Right, tip: row.Hint, icon: row.Icon);
            y += rowHeight;
        }
    }

    /// <summary>A time left, in hours while it is short and days after that.</summary>
    private static string Hours(float days) => days < 2 ? $"{MathF.Ceiling(Math.Max(0, days) * 24):0} hours" : $"{MathF.Ceiling(days):0} days";

    private static Icon UnitIcon(UnitKind kind) => Rules.Of(kind) switch
    {
        { Role: Role.Air, Circles: true } => Icon.Plane,
        { Role: Role.Air } => Icon.Helicopter,
        _ when kind == UnitKind.Tanks => Icon.Tank,
        { IsVehicle: true } => Icon.Truck,
        _ => Icon.Rifle,
    };

    private static Icon BuildingIcon(BuildingKind kind) => kind switch
    {
        BuildingKind.Farm => Icon.Farm,
        BuildingKind.Fort or BuildingKind.Barracks => Icon.Fort,
        BuildingKind.RadioTower => Icon.Tower,
        BuildingKind.Airfield => Icon.Plane,
        BuildingKind.TradingPost => Icon.Trade,
        BuildingKind.Still => Icon.Fuel,
        _ => Icon.Factory,
    };

    /// <summary>How far down the orders reach in this frame.</summary>
    private float _ordersEnd;

    /// <summary>The map modes that hold orders for the selected county, so their badges can say so.</summary>
    private readonly HashSet<MapMode> _ordersIn = [];

    /// <summary>The latest news that concerns the player or everyone, as pills above the map modes.</summary>
    private void DrawNews(Renderer renderer, int w, int h)
    {
        var font = HudFont.Size17;
        var me = _campaign.Player;
        bool Mine(Message m) => me is null || m.About.Contains(me);
        var news = _campaign.Log.Where(m => _campaign.Days - m.Day < 3 && (m.Major || (me is not null && Mine(m)))).TakeLast(4).Select(m => (m.Text, Color: Mine(m) ? Paper : Faded)).ToList();
        if (_toast is not null && _seconds < _toastUntil) news.Add((_toast, Bad));
        else _toast = null;
        var y = _underModes - 10 - news.Count * (font.Height + 8);
        _ordersEnd = 0;
        foreach (var (text, color) in news)
        {
            var width = font.Measure(text) + 28;
            Pill(renderer, new Vector2(MathF.Round((w - width) / 2), y), new Vector2(width, font.Height + 4), PanelColor with { W = 0.92f });
            font.Draw(renderer, _font, text, new Vector2(MathF.Round((w - width) / 2) + 14, y + 2), color, layer: 1);
            y += font.Height + 8;
        }
    }

    private bool _firstStepsSeen;

    /// <summary>For the first days: how a faction grows.</summary>
    private void DrawFirstSteps(Renderer renderer)
    {
        if (_firstStepsSeen || _campaign.Days > 10 || MyBattle is not null || _result is not null || _campaign.Offers.Count > 0 || _campaign.Pending.Count > 0) return;
        var font = HudFont.Size17;
        const float wide = 440;
        var board = _campaign.Player?.Id == "nashville";
        string[] steps = board
            ?
            [
                "1. Everyone is at war with you from the first day. Your garrisons hold the state: click one, and send it where the enemy comes.",
                "2. The Communist Party holds the east of Nashville itself. Your army keeps to its side until you order it to storm theirs.",
                "3. Recruit at your bases from the Troops badge while the stores are full. Regulars are slow to train.",
            ]
            :
            [
                "1. You are at war with the Board of Security, and at peace with everyone else. Click your capital, open the Troops badge below and recruit, before its troops arrive.",
                "2. Click another faction's county to offer trade, or an alliance: the Board is too big to fight alone.",
                "3. Build a farm from the Infrastructure badge. Armies eat a lot.",
            ];
        List<string> lines = [.. steps.SelectMany(x => Wrap(font, x, wide - 32))];
        var corner = new Vector2(_mode is MapMode.Factions or MapMode.Influence ? 16 : 286, LegendTop);
        var size = new Vector2(wide, 90 + lines.Count * (font.Height + 2));
        Block(renderer, corner, size);
        HudFont.Panel(renderer, _font, corner, new Vector2(wide, 3), Rust, layer: 1);
        HudFont.Display26.Draw(renderer, _font, "WHAT TO DO FIRST", corner + new Vector2(16, 8), Paper);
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
