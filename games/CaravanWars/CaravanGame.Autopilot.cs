using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;

namespace CaravanWars;

/// <summary>
/// --autoplay faction: the computer plays that faction as the player would, at 2x, and shows every decision it makes
/// before making it: an event card with its answer lit up, a battle plan, an offer. For demos and for watching how a
/// faction plays. With the AUTOPILOT_LOG variable set, each decision is written to that file with the frame it shows on.
/// </summary>
public sealed partial class CaravanGame
{
    private bool _autopilot;
    /// <summary>What it is deciding now, when it will act, and the answer it shows it will take.</summary>
    private object? _deciding;
    private double _decideAt, _nextShot;
    private int? _autoPick;
    private int _shot;
    private long _frame;
    private StreamWriter? _decisions;
    /// <summary>Seconds a decision stays on screen: long enough to read what it is and see the answer.</summary>
    private const double DecisionTime = 4.0;

    private void AutoPlay(Faction f)
    {
        Lead(f);
        _autopilot = _firstStepsSeen = true;
        (_paused, _speed) = (false, 2);
        _campaign.ComputerPlays = _campaign.Autopilot = true;
        if (Environment.GetEnvironmentVariable("AUTOPILOT_LOG") is { Length: > 0 } path) _decisions = new StreamWriter(path) { AutoFlush = true };
        Log.Info($"Autopilot: {f.Name}");
    }

    private void Decided(string what)
    {
        Log.Info($"Decision at frame {_frame}, day {_campaign.Days:0.0}: {what}");
        _decisions?.WriteLine($"{_frame}\t{_campaign.Days:0.0}\t{what}");
    }

    private void UpdateAutopilot()
    {
        if (!_autopilot || _campaign.Player is not { } me) return;
        _paused = false;
        var card = _campaign.Pending.FirstOrDefault(e => e.Faction == me);
        var ended = (_campaign.StateOf(me).IsOut || _campaign.Factions.All(f => f == me || _campaign.StateOf(f).IsOut)) && !_endSeen;
        object? now = ended ? "end" : (object?)card ?? _campaign.Planning ?? (object?)_campaign.Offers.FirstOrDefault() ?? (_result is not null ? "result" : null);
        if (now != _deciding)
        {
            (_deciding, _autoPick, _decideAt) = (now, null, _seconds + DecisionTime);
            if (now is "end") Decided(_campaign.StateOf(me).IsOut ? $"{me.Name} has fallen" : $"{me.Name} holds all Tennessee");
        }
        if (now is null)
        {
            Tour(me);
            return;
        }
        // Halfway through, it shows its answer; at the end it takes it.
        if (_autoPick is null && _seconds > _decideAt - DecisionTime / 2)
        {
            switch (now)
            {
                case Happening h:
                    _autoPick = _campaign.ComputerChoice(h) ?? -1;
                    Decided($"Event \"{h.Title}\": {(_autoPick >= 0 ? h.Choices[_autoPick.Value].Label : "nothing it can do")}");
                    break;
                case Battle b:
                    var side = b.SideOf(me);
                    _autoPick = 0;
                    Decided($"Battle for {b.Zone.Name} ({b.Province.Name}): plan {b.Skirmish.Plans[side]} against {b.Sides[1 - side].Name}");
                    break;
                case Offer o:
                    _autoPick = _campaign.WouldAccept(o) ? 0 : 1;
                    Decided($"{o.From.Name} offers {o.Kind.ToString().ToLowerInvariant()}: {(_autoPick == 0 ? "accepted" : "refused")}");
                    break;
                default:
                    _autoPick = 0;
                    break;
            }
        }
        if (_seconds < _decideAt) return;
        switch (now)
        {
            case Happening h when _autoPick >= 0: Choose(h, _autoPick!.Value); break;
            case Happening h: _campaign.Answer(h, 0); break;
            case Battle b: Begin(b); break;
            case Offer o: _campaign.Answer(o, _autoPick == 0); break;
            case "result": _result = null; break;
            case "end":
                _endSeen = true;
                if (Environment.GetEnvironmentVariable("AUTOPILOT_EXIT") is { Length: > 0 }) Environment.Exit(0);
                break;
        }
        _deciding = null;
    }

    /// <summary>Between decisions the camera goes round what matters: home, the biggest army, the whole state.</summary>
    private void Tour(Faction me)
    {
        if (MyBattle is not null || _seconds < _nextShot) return;
        _nextShot = _seconds + 14;
        var army = _campaign.Armies.Where(a => a.Faction == me).OrderByDescending(a => a.Troops).FirstOrDefault();
        switch (_shot++ % 3)
        {
            case 0 when _campaign.StateOf(me).Capital is { } home:
                (_selected, _mode) = (home, MapMode.Factions);
                _camera.MoveTo(home.Center, 330f, NorthUp);
                break;
            case 1 when army is not null:
                (_selected, _mode) = (army.Province, MapMode.Troops);
                _camera.MoveTo(army.Province.Center, 240f, NorthUp);
                break;
            default:
                (_selected, _mode) = (null, MapMode.Factions);
                _camera.MoveTo(Middle, Overview, NorthUp);
                break;
        }
    }
}
