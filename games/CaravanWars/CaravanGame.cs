using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Gpu;
using Rose.Render;

[assembly: RoseGame(typeof(CaravanWars.CaravanGame))]

namespace CaravanWars;

/// <summary>
/// Tennessee as a 3D map of 95 counties with the factions in their starting places. Look around,
/// pick one to lead, then build, recruit, win counties over or take them, and deal with the others.
/// Flags for tests and screenshots: --play FACTION, --select COUNTY, --distance KM, --mode NAME, --march FROM:TO, --days N.
/// </summary>
public sealed partial class CaravanGame : IGame
{
    // The interface: steel-grey panels with dark type, in the Tennessee flag's red and blue.
    private static readonly Vector4 Ink = new(0.13f, 0.09f, 0.07f, 1f);
    /// <summary>Text on panels.</summary>
    private static readonly Vector4 Paper = new(0.086f, 0.098f, 0.114f, 1f);
    /// <summary>Quieter text on panels.</summary>
    private static readonly Vector4 Faded = new(0.30f, 0.33f, 0.37f, 1f);
    /// <summary>Light text, for names on the map.</summary>
    private static readonly Vector4 Light = new(0.97f, 0.92f, 0.82f, 1f);
    private static readonly Vector4 PanelColor = new(0.784f, 0.816f, 0.851f, 0.97f);
    /// <summary>The red of selected and busy things.</summary>
    private static readonly Vector4 Rust = new(0.784f, 0.125f, 0.165f, 1f);
    /// <summary>The blue of the flag's disc.</summary>
    private static readonly Vector4 FlagBlue = new(0.255f, 0.40f, 0.86f, 1f);
    /// <summary>The US map grid leans here, because Tennessee is east of its centre line. Turn the view so north is up.</summary>
    private const float NorthUp = -0.105f;
    private const float ClickSlop = 5f;

    private Campaign _campaign = null!;
    private ProvinceMap _map = null!;
    private MapView _view = null!;
    private Handle<Texture> _font;
    private Renderer _renderer = null!;
    private Input _input = null!;
    private readonly StrategyCamera _camera = new() { MinDistance = 10, MaxDistance = 900, NearPitch = 0.54f, FarPitch = 1.0f };
    private InputAxis2D _pan = null!;
    private InputButton _select = null!, _grab = null!, _turn = null!, _left = null!, _right = null!, _home = null!;
    private Vector2 _lastPointer;
    private bool _wasSelecting;
    private Province? _selected, _hovered;
    private (int Width, int Height) _window = (1280, 720);
    private InputButton _pause = null!, _faster = null!, _slower = null!, _brigadesKey = null!;
    private bool _paused, _wasGrabbing;
    /// <summary>The army last given an order: selecting follows it from county to county.</summary>
    private Army? _ordered;
    private Province? _followed;

    public void Init(GameContext context)
    {
        _renderer = context.Renderer;
        _input = context.Input;
        _window = (context.Options.Width, context.Options.Height);
        // Units and doctrines from the content Forge built, so the inspector (F1, Windows, Data) edits what the campaign uses.
        CaravanData.Use(context.Assets.Data);
        _campaign = Campaign.StartTennessee();
        _campaign.Events = true;
        _map = _campaign.Map;
        _view = new MapView(_campaign, _renderer.Meshes);
        _battles = new BattleView(_renderer.Meshes, _renderer.Models, context.Assets);
        _font = context.Assets.LoadTexture(Assets.Ui.Font);
        _icons = context.Assets.LoadTexture(Assets.Ui.Icons);
        LoadFlags(context.Assets);
        Log.Info($"Map: {_map.Provinces.Count} provinces, {_map.Provinces.Sum(p => p.Neighbors.Count) / 2} borders, {_campaign.Factions.Count} factions");

        _pan = _input.Axis2D("Pan").Bind(Key.A, Key.D, Key.S, Key.W).Bind(Key.Left, Key.Right, Key.Down, Key.Up);
        _select = _input.Button("Select").Bind(MouseButton.Left);
        _grab = _input.Button("Grab").Bind(MouseButton.Right);
        _turn = _input.Button("Turn").Bind(MouseButton.Middle);
        _left = _input.Button("TurnLeft").Bind(Key.Q);
        _right = _input.Button("TurnRight").Bind(Key.E);
        _home = _input.Button("Home").Bind(Key.Space);
        _pause = _input.Button("Pause").Bind(Key.P);
        _faster = _input.Button("Faster").Bind(Key.Equals).Bind(Key.KeypadPlus);
        _slower = _input.Button("Slower").Bind(Key.Minus).Bind(Key.KeypadMinus);
        _brigadesKey = _input.Button("Brigades").Bind(Key.B);
        Key[] digits = [Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8, Key.D9, Key.D0, Key.M];
        for (var i = 0; i < Modes.Length; i++) _modeKeys[i] = _input.Button($"Mode{i + 1}").Bind(digits[i]);

        _renderer.ClearColor = new Vector4(MapView.Haze, 1);
        _renderer.Lighting.HazeColor = MapView.Haze;
        _renderer.Lighting.ShadowTint = new(0.58f, 0.46f, 0.50f);
        _renderer.Lighting.MiddleTint = new(0.82f, 0.72f, 0.68f);
        _renderer.Lighting.ToLight = new(-0.55f, 0.75f, -0.30f);
        // The realistic look: materials, a late-morning sun with shadows, sky and dust in the air.
        _renderer.Lighting.Style = context.Options.Arguments.Contains("--toon") ? LightingStyle.Toon : LightingStyle.Realistic;
        _renderer.Lighting.SunColor = new(1f, 0.93f, 0.82f);
        _renderer.Lighting.SunIntensity = 3.1f;
        _renderer.Lighting.SkyColor = new(0.66f, 0.72f, 0.80f);
        _renderer.Lighting.GroundColor = new(0.55f, 0.48f, 0.40f);
        _renderer.Lighting.AmbientIntensity = 0.85f;
        _renderer.Lighting.Exposure = 1.05f;
        _renderer.Lighting.ShadowMapSize = 4096;
        if (_renderer.Lighting.Style == LightingStyle.Realistic)
        {
            // A lower sun from the west-south-west: long shadows that fall across the view, not away from it.
            _renderer.Lighting.ToLight = new(-0.72f, 0.58f, 0.38f);
            _battles.RealShadows = true;
        }

        _camera.Bounds = (_map.Min, _map.Max);
        _camera.Snap(Middle, Overview, NorthUp);
        ReadFlags(context.Options.Arguments);
#if ROSE_DEV
        Rose.Tools.DevTools.Attach(context);
#endif
    }

    private Vector2 Middle => (_map.Min + _map.Max) * 0.5f;
    /// <summary>Far enough back to show the whole state, whatever shape the window is.</summary>
    private float Overview
    {
        get
        {
            var (w, h) = _renderer.Viewport.Width > 0 ? _renderer.Viewport : _window;
            return 480f * Math.Max(1f, 16f / 9f * h / w);
        }
    }

    private void ReadFlags(IReadOnlyList<string> args)
    {
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "--try" && args[i + 1] is "battle" or "city" or "drones") TryBattle(args[i + 1] == "city", args[i + 1] == "drones");
            if (args[i] == "--watch") WatchGame(int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? seed : throw new ArgumentException($"--watch wants the number of a game, 0 for the usual start, got '{args[i + 1]}'"));
            if (args[i] == "--autoplay") AutoPlay(_campaign.Factions.FirstOrDefault(f => f.Id == args[i + 1]) ?? throw new ArgumentException($"--autoplay is one of {string.Join(", ", _campaign.Factions.Select(f => f.Id))}"));
            if (args[i] == "--play") Lead(_campaign.Factions.FirstOrDefault(f => f.Id == args[i + 1]) ?? throw new ArgumentException($"--play is one of {string.Join(", ", _campaign.Factions.Select(f => f.Id))}, got '{args[i + 1]}'"));
            if (args[i] == "--select")
            {
                _selected = _map.Find(args[i + 1]) ?? throw new ArgumentException($"--select: there is no county called '{args[i + 1]}'");
                _camera.Snap(_selected.Center, 260f, NorthUp);
            }
            if (args[i] == "--distance")
            {
                if (!float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var km)) throw new ArgumentException($"--distance wants a number, got '{args[i + 1]}'");
                _camera.Snap(_camera.Focus, km, NorthUp);
            }
            if (args[i] == "--mode")
                _mode = Enum.TryParse<MapMode>(args[i + 1], ignoreCase: true, out var mode) && Enum.IsDefined(mode) ? mode : throw new ArgumentException($"--mode is one of {string.Join(", ", Modes)}, got '{args[i + 1]}'");
            if (args[i] == "--march")
            {
                var ends = args[i + 1].Split(':');
                if (ends.Length != 2 || ArmyIn(_map.Find(ends[0])) is not { } army || _map.Find(ends[1]) is not { } to) throw new ArgumentException($"--march wants a county with troops and a county to go to, like Davidson:Shelby; got '{args[i + 1]}'");
                _campaign.March(army, to);
            }
            if (args[i] == "--days")
                _campaign.Advance(float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var days) && days >= 0 ? days : throw new ArgumentException($"--days wants a number, got '{args[i + 1]}'"));
        }
    }

    /// <summary>Game hours in one real second at each speed, 1 to 5. The world moves in whole hours: one tick is an hour.</summary>
    private static readonly float[] HoursPerSecond = [2, 4, 8, 16, 48];
    /// <summary>A battle takes hours of fighting; the player wants to see it, so it goes smoothly and slower.</summary>
    private const float SlowWhileFighting = 0.6f;
    private int _speed = 1;
    private double _hours;

    public void FixedUpdate(in Time time)
    {
        if (!_paused && (_campaign.Player is not null || _watching))
        {
            var hours = time.Delta * HoursPerSecond[Math.Clamp(_speed, 1, HoursPerSecond.Length) - 1];
            if (MyBattle is not null || _visiting is not null) _campaign.Advance(hours * SlowWhileFighting / 24);
            else
            {
                // Whole hours only: the clock ticks, the world moves an hour at a time.
                _hours += hours;
                var whole = Math.Floor(_hours);
                if (whole >= 1)
                {
                    _hours -= whole;
                    _campaign.Advance(whole / 24);
                }
            }
        }
        Follow();
    }

    private void Follow()
    {
        // Keep hold of a marching army: move the selection along with it.
        if (_ordered is null) return;
        if (_followed != _ordered.Province)
        {
            if (_selected == _followed) _selected = _ordered.Province;
            _followed = _ordered.Province;
        }
        if (!_ordered.IsMarching) _ordered = null;
    }

    public void Update(in Time time)
    {
        var (w, h) = _renderer.Viewport;
        if (w == 0) return; // nothing has been drawn yet, so there is no view to point into

        _seconds += time.Delta;
        UpdateAutopilot();
        LightScene();
        if (IsChoosing)
        {
            UpdateStart(time.Delta, w, h);
            return;
        }
        MoveCamera(time.Delta, w, h);
        UpdateBattles(time.Delta);
        UpdateVisit(time.Delta);
        _camera.Update(time.Delta);
        _camera.Apply(_renderer.Camera);
        _renderer.Lighting.HazeStart = _camera.Distance * 1.15f;
        _renderer.Lighting.HazeEnd = _camera.Distance * 3.2f + 250f;
        // Shadows cover what the camera sees closely: sharp in a battle, broad over the map.
        _renderer.Lighting.ShadowDistance = _camera.Distance * 2.2f;

        // With an event card up, the number keys answer it instead of changing the map.
        if (_campaign.Player is { } player && _campaign.Pending.FirstOrDefault(x => x.Faction == player) is { } card)
        {
            for (var i = 0; i < Modes.Length; i++)
                if (_modeKeys[i].TakePress() && i < card.Choices.Count && card.Choices[i].Cannot is null) Choose(card, i);
        }
        else for (var i = 0; i < Modes.Length; i++) if (_modeKeys[i].TakePress()) SetMode(Modes[i]);
        if (_pause.TakePress()) TogglePause();
        if (_faster.TakePress()) _speed = Math.Min(HoursPerSecond.Length, _speed + 1);
        if (_slower.TakePress()) _speed = Math.Max(1, _speed - 1);
        if (_brigadesKey.TakePress() && _campaign.Player is not null) ToggleBrigades();

        // Right button: a drag moves the map, a click gives an order.
        if (_wasGrabbing && !_grab.IsDown && !OverPanel(_input.Pointer) && Vector2.Distance(_grab.PressedAt, _input.Pointer) <= ClickSlop) RightClick(_input.Pointer, w, h);
        else if (!_wasGrabbing && !_grab.IsDown && _grab.TakePress() && !OverPanel(_grab.PressedAt)) RightClick(_grab.PressedAt, w, h); // pressed and released within one frame
        _wasGrabbing = _grab.IsDown;

        var busy = _grab.IsDown || _turn.IsDown;
        _hovered = Viewing is null && _input.HasPointer && !busy && !OverPanel(_input.Pointer) ? Pick(_input.Pointer, w, h) : null;

        // A click selects when it ends, if the pointer stayed put.
        if (_wasSelecting && !_select.IsDown && (Vector2.Distance(_select.PressedAt, _input.Pointer) <= ClickSlop || _dragging))
            Select(_input.Pointer, w, h);
        else if (!_wasSelecting && !_select.IsDown && _select.TakePress())
            Select(_select.PressedAt, w, h); // pressed and released within one frame
        _wasSelecting = _select.IsDown;
        if (_wasSelecting) _select.TakePress();
        _dragging = _wasSelecting && _campaign.Planning is not null && !OverPanel(_select.PressedAt) && Vector2.Distance(_select.PressedAt, _input.Pointer) > ClickSlop;

        _view.Update(Viewing is null ? _selected : null, _mode == MapMode.Factions, Viewing, time.Delta);
    }

    private bool OverPanel(Vector2 p) => _blocks.Any(b => Inside(b, p));

    private static bool Inside((Vector2 Corner, Vector2 Size) box, Vector2 p) =>
        p.X >= box.Corner.X && p.Y >= box.Corner.Y && p.X <= box.Corner.X + box.Size.X && p.Y <= box.Corner.Y + box.Size.Y;

    private Province? Pick(Vector2 pixel, int w, int h) => MapPicker.Pick(_map, _view.Heights, _renderer.Camera.ScreenToRay(pixel, w, h));

    private void RightClick(Vector2 at, int w, int h)
    {
        if (Viewing is null) OrderMarch(Pick(at, w, h)); // nobody is ordered about in a battle
    }

    private void Select(Vector2 at, int w, int h)
    {
        if (!_dragging && _buttons.FindLast(b => Inside(b.Box, _input.Pointer)) is { Press: { } press })
        {
            _toast = null; // it was about an earlier order
            press();
            return;
        }
        if ((!_dragging && OverPanel(at)) || IsVisiting) return;
        if (Viewing is not null)
        {
            PickPlaces(_dragging ? _select.PressedAt : at, at, w, h);
            return;
        }
        var p = Pick(at, w, h);
        if (_selected == p) return;
        _selected = p;
        if (p is not null) Log.Info($"Selected {p.Name} County ({p.Region}, {p.Terrain}), {p.Neighbors.Count} neighbours");
    }

    private void MoveCamera(float seconds, int w, int h)
    {
        var pointer = _input.Pointer;
        if (_pan.Value != Vector2.Zero) _camera.Pan(_pan.Value, seconds);
        if (_left.IsDown) _camera.Rotate(1.4f * seconds);
        if (_right.IsDown) _camera.Rotate(-1.4f * seconds);
        if (_grab.IsDown && !_grab.TakePress()) _camera.Drag(_lastPointer, pointer, w, h);
        if (_turn.IsDown && !_turn.TakePress()) _camera.Rotate((pointer.X - _lastPointer.X) * 0.005f);
        if (_home.TakePress())
        {
            _camera.MoveTo(Middle, Overview, NorthUp);
            _following = false;
        }
        if (_pan.Value != Vector2.Zero || _left.IsDown || _right.IsDown || ((_grab.IsDown || _turn.IsDown) && pointer != _lastPointer)) _following = false;
        _lastPointer = pointer;

        var wheel = _input.TakeWheel();
        if (wheel == 0) return;
        _following = false;
        _camera.Apply(_renderer.Camera);
        _camera.Zoom(wheel, _input.HasPointer ? StrategyCamera.Ground(_renderer.Camera, pointer, w, h) : null);
    }

    private float MarkScale => Math.Clamp(_camera.Distance / 200f, 1f, 2.2f);

    public void Render(in Time time, Renderer renderer)
    {
        _frame++;
        RenderScene(renderer);
        var (w, h) = renderer.Viewport;
        if (w > 0 && !IsChoosing) DrawTips(renderer, w, h, time.Delta);
    }

    private void RenderScene(Renderer renderer)
    {
        var (w, h) = renderer.Viewport;
        LightScene();
        if (IsChoosing)
        {
            RenderStart(renderer, w, h);
            return;
        }
        if (w == 0) _camera.Apply(renderer.Camera);
        // Close up, a battle shows the land itself: the rivers and roads there decide things.
        if (Viewing is null && !IsVisiting) _view.Draw(_mode, _selected, _hovered, MarkScale);
        else _view.Draw(MapMode.Terrain, null, null, MarkScale, inBattle: true);
        DrawBattles3D();
        if (w == 0) return;
        ClearUi();
        if (Viewing is { } close)
        {
            RenderBattle(renderer, close, w, h);
            return;
        }
        if (_camera.Distance < 170) foreach (var b in _campaign.Battles) DrawSquadBars(renderer, b, w, h);
        if (IsVisiting)
        {
            RenderWatch(renderer, w, h);
            return;
        }
        DrawCapitals(renderer, w, h);
        if (_mode == MapMode.Infrastructure) DrawSites(renderer, w, h);
        if (MapView.ShowsArmies(_mode)) DrawArmies(renderer, w, h);
        if (_mode == MapMode.Population) DrawMigrantTags(renderer, w, h);
        DrawZoneNames(renderer, w, h);
        DrawNames(renderer, w, h); // last, so they can keep clear of the tags
        if (_mode == MapMode.Infrastructure) DrawWorks(renderer, w, h);
        if (!_brigadesOpen) DrawLegend(renderer);
        DrawModeBar(renderer, w, h);
        if (_watching)
        {
            RenderWatch(renderer, w, h);
            return;
        }
        if (!_brigadesOpen) DrawHud(renderer, w, h);
        DrawStores(renderer, w);
        DrawBrigadesButton(renderer);
        DrawBrigades(renderer, w, h);
        DrawClock(renderer, w);
        DrawActions(renderer, w, h);
        DrawNews(renderer, w, h);
        DrawBattleNote(renderer, w);
        if (!_brigadesOpen) DrawFirstSteps(renderer);
        if (!DrawEvent(renderer, w, h)) DrawOffers(renderer, w, h);
    }

    private void ClearUi()
    {
        _tags.Clear();
        _blocks.Clear();
        _buttons.Clear();
        _hint = null;
        _hintInLegend = false;
    }

    /// <summary>The number that goes with a county's name in modes that are about numbers.</summary>
    private string? Figure(Province p) => _mode switch
    {
        MapMode.Infrastructure => Score(p),
        MapMode.Population => Thousands(_campaign.CountyOf(p).People),
        MapMode.Wealth => _campaign.CountyOf(p).WealthEach.ToString("0", CultureInfo.InvariantCulture),
        MapMode.Happiness => _campaign.CountyOf(p).Happiness.ToString("0", CultureInfo.InvariantCulture),
        MapMode.Trade => _view.Traded is { } good ? _campaign.CountyOf(p).PriceOf(good).ToString("0.0", CultureInfo.InvariantCulture) : _campaign.CountyOf(p).TradeVolume.ToString("0", CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string Thousands(float n) => (n / 1000).ToString("0.0", CultureInfo.InvariantCulture) + "k";

    /// <summary>"3/7": how much of what this county could have is working.</summary>
    private string Score(Province p) => _campaign.ConditionOf(p) is var (working, possible) ? $"{working}/{possible}" : "";

    /// <summary>County names, once a county is wide enough on screen to hold its own.</summary>
    private void DrawNames(Renderer renderer, int w, int h)
    {
        var font = HudFont.Size17;
        var camera = renderer.Camera;
        var right = Vector3.Transform(Vector3.UnitX, camera.Rotation);
        foreach (var p in _map.Provinces)
        {
            var center = new Vector3(p.Center.X, _view.Heights[p.Index] + 0.2f, p.Center.Y);
            if (!camera.IsInFront(center) || IsCapital(p) || _campaign.Battles.Any(b => b.Province == p)) continue; // capitals get a tag instead
            var at = camera.WorldToScreen(center, w, h);
            if (at.X < -80 || at.X > w + 80 || at.Y < -20 || at.Y > h + 20) continue;
            var label = p.Name;
            if (_mode == MapMode.Influence && _campaign.Player is { } me && _campaign.CountyOf(p).InfluenceOf(me) is >= 1 and var pull) label += $" {pull:0}";
            if (Figure(p) is { } figure) label += " " + figure;
            var width = font.Measure(label);
            var across = Vector2.Distance(at, camera.WorldToScreen(center + right * MathF.Sqrt(p.Area), w, h));
            if (Figure(p) is { } alone && across < width * 1.02f) width = font.Measure(label = alone); // the figure matters more than the name here
            if (p != _selected && across < width * 1.02f) continue;
            var corner = at - new Vector2(width, font.Height) * 0.5f;
            if (Covered(corner, new Vector2(width, font.Height))) continue;
            if (_mode == MapMode.Infrastructure) _tags.Add((corner, new Vector2(width, font.Height - 3)));
            var dark = p.Terrain == Terrain.Mountain;
            font.Draw(renderer, _font, label, corner + Vector2.One, dark ? Ink : Light with { W = 0.55f }, layer: -2);
            font.Draw(renderer, _font, label, corner, dark ? Light : Ink, layer: -1);
        }
    }

    /// <summary>Where a zone's name may go instead, in widths and heights of the name.</summary>
    private static readonly Vector2[] Nudges = [new(0, 0), new(0, 1.1f), new(0, -1.1f), new(0.6f, 0), new(-0.6f, 0), new(0.6f, 1.1f), new(-0.6f, 1.1f), new(0.6f, -1.1f), new(-0.6f, -1.1f), new(0, 2.2f), new(0, -2.2f), new(1.1f, 0), new(-1.1f, 0)];

    /// <summary>The towns that make up a big county, once you are close enough to care.</summary>
    private void DrawZoneNames(Renderer renderer, int w, int h)
    {
        if (_mode is not (MapMode.Factions or MapMode.Troops or MapMode.Influence) || _camera.Distance > 210) return;
        var font = HudFont.Size17;
        // Not across the towers of a capital either.
        var across = Vector3.Transform(Vector3.UnitX, renderer.Camera.Rotation) * 7;
        foreach (var seat in _campaign.Factions.Select(f => _campaign.StateOf(f).Capital).OfType<Province>())
        {
            var foot = _view.OnLand(seat.Center);
            if (!renderer.Camera.IsInFront(foot)) continue;
            var (left, right, top) = (renderer.Camera.WorldToScreen(foot - across, w, h), renderer.Camera.WorldToScreen(foot + across, w, h), renderer.Camera.WorldToScreen(foot + new Vector3(0, 10, 0), w, h));
            _tags.Add((new Vector2(left.X, top.Y), new Vector2(right.X - left.X, left.Y - top.Y)));
        }
        foreach (var p in _map.Provinces)
        {
            var county = _campaign.CountyOf(p);
            if (county.Zones.Count < 2) continue;
            foreach (var zone in county.Zones)
            {
                if (zone.Index == 0 && (IsCapital(p) || zone.Owner == county.Owner)) continue; // the county's own name is there
                var at3 = _view.OnLand(zone.Center);
                if (!renderer.Camera.IsInFront(at3)) continue;
                var at = renderer.Camera.WorldToScreen(at3, w, h);
                var size = new Vector2(font.Measure(zone.Name), font.Height);
                if (at.X < -60 || at.X > w + 60 || at.Y < 0 || at.Y > h) continue;
                // A little up, down or aside if something is in the way.
                var free = Nudges.Select(n => at + n * size - size / 2).Where(c => !Covered(c, size)).Cast<Vector2?>().FirstOrDefault();
                if (free is not { } corner) continue;
                _tags.Add((corner, size));
                // Dark like the county names on bare land, light on a faction's colour.
                var bare = zone.Owner is null;
                font.Draw(renderer, _font, zone.Name, corner + Vector2.One, bare ? Light with { W = 0.4f } : Ink, layer: -2);
                font.Draw(renderer, _font, zone.Name, corner, bare ? Ink with { W = 0.75f } : Light, layer: -1);
            }
        }
    }

    /// <summary>A tag in the faction's colour under each capital, at every zoom.</summary>
    private void DrawCapitals(Renderer renderer, int w, int h)
    {
        var font = HudFont.Size17;
        foreach (var f in _campaign.Factions)
        {
            if (_campaign.StateOf(f).Capital is not { } seat) continue;
            var name = seat == f.Capital ? f.City : $"{f.Name} ({seat.Name})";
            if (Figure(seat) is { } figure) name += " " + figure;
            var foot = new Vector3(seat.Center.X, _view.Heights[seat.Index], seat.Center.Y);
            if (!renderer.Camera.IsInFront(foot)) continue;
            var size = new Vector2(font.Measure(name) + 14, font.Height + 4);
            // Clear of the towers: they are about 9 km across the front.
            var south = renderer.Camera.WorldToScreen(foot - new Vector3(0, 0, 9f), w, h);
            var corner = new Vector2(MathF.Round(south.X - size.X / 2), MathF.Round(south.Y));
            _tags.Add((corner, size));
            HudFont.Panel(renderer, _font, corner - Vector2.One, size + new Vector2(2), Ink, layer: -2);
            HudFont.Panel(renderer, _font, corner, size, MapView.ColorOf(f) * new Vector4(0.82f, 0.82f, 0.82f, 1), layer: -1);
            font.Draw(renderer, _font, name, corner + new Vector2(7, 2), Vector4.One, layer: -1);
        }
    }

    /// <summary>The county under the pointer or selected, in a banner at the bottom left.</summary>
    /// <summary>
    /// The county panel, bottom left: its name, who holds it and the land, then the numbers as icons (hover any of
    /// them for the long story), the zones as dots, the army and the buildings. Only the map mode's own details come as
    /// lines of text.
    /// </summary>
    private void DrawHud(Renderer renderer, int w, int h)
    {
        var small = HudFont.Size17;
        var title = HudFont.Display26;
        var shown = _selected ?? _hovered;
        const float pad = 18, width = 380, inner = width - pad * 2;
        var county = shown is null ? null : _campaign.CountyOf(shown);
        var steps = new List<(float Height, Action<float> Draw)>();
        void Text(string text, Vector4 color, float gap = 0)
        {
            foreach (var line in Wrap(small, text, inner)) steps.Add((small.Height + 2, y => small.Draw(renderer, _font, line, new Vector2(16 + pad, y), color)));
            if (gap > 0) steps.Add((gap, _ => { }));
        }

        var name = (shown is null ? "Tennessee" : $"{shown.Name} County").ToUpperInvariant();
        foreach (var t in Wrap(title, name, inner - 30))
            steps.Add((title.Height, y => title.Draw(renderer, _font, t, new Vector2(16 + pad, y), Paper, layer: 1)));
        if (shown is null || county is null)
        {
            Text($"{_map.Provinces.Count} counties. Click one to see it.", Faded);
        }
        else
        {
            var holder = county.Owner is { } owner ? (_campaign.StateOf(owner).Capital == shown ? $"Capital of {owner.Name}" : $"Held by {owner.Name}{(county.SelfRule ? ", rules itself" : "")}") : "Free land";
            Text($"{holder}. {Capital(Describe(shown.Terrain))}, {shown.Region} Tennessee", Faded, gap: 8);

            // The numbers, as icons in a row.
            var chips = new List<(Icon Icon, string Text, string Tip)>();
            if (county.Owner is not null)
            {
                var y = _campaign.YieldOf(shown);
                chips.Add((Icon.Food, One(y.Food), $"[Food] this county gives each day, after its own people have eaten."));
                chips.Add((Icon.Fuel, One(y.Fuel), $"[Fuel] this county gives each day."));
                chips.Add((Icon.Scrap, One(y.Scrap), $"[Scrap] this county gives each day."));
            }
            chips.Add((Icon.People, Short(county.People), $"{Count(county.People)} people live here, with a living standard of {county.Life:0}."));
            chips.Add((Icon.Happiness, $"{county.Happiness:0}", $"[Happiness] {county.Happiness:0}. Below {Rules.RestlessHappiness:0} people grow restless; see [Anger]."));
            Row(chips, 28);

            if (county.Zones.Count > 1)
            {
                var zones = county.Zones;
                var watch = zones.Sum(z => z.Watch);
                var tip = $"{HeldZones(county)}: " + string.Join(", ", zones.Select(z => z.Owner == county.Owner ? z.Name : $"{z.Name} ({z.Owner?.Name ?? "nobody"})")) + "."
                    + (county.Owner is not null && watch >= 1 ? $" Town watches: {watch:0} militia. See [Watch]." : "");
                steps.Add((24, y =>
                {
                    small.Draw(renderer, _font, "Zones", new Vector2(16 + pad, y + 1), Faded);
                    var x = 16 + pad + small.Measure("Zones") + 12;
                    foreach (var z in zones)
                    {
                        var color = z.Owner is { } o ? MapView.ColorOf(o) : new Vector4(0.55f, 0.57f, 0.6f, 1);
                        DrawIcon(renderer, Icon.Disc, new Vector2(x, y + 2), new Vector2(18), Paper, layer: 1);
                        DrawIcon(renderer, Icon.Disc, new Vector2(x + 2, y + 4), new Vector2(14), color, layer: 2);
                        x += 21;
                    }
                    Tip(new Vector2(16 + pad, y), new Vector2(x - 16 - pad, 22), tip);
                }));
                steps.Add((6, _ => { }));
            }

            var things = new List<(Icon, string, string)>();
            if (ArmyIn(shown) is { } army)
            {
                var units = string.Join(", ", Enum.GetValues<UnitKind>().Where(k => army.Count(k) > 0).Select(k => $"{army.Count(k) / (Rules.Of(k).Flies ? Rules.Of(k).Crew : 1)} {Plain(Rules.Of(k).Name)}"));
                things.Add((Icon.Rifle, $"{army.Troops}", $"{army.Name}{(army.IsTribal ? ", an allied [Band|band]" : "")}{(army.Commander is { } boss ? $", led by {boss.Title}" : "")}: {units}. {TrainingWord(army.Training)} ([Training|training] {army.Training * 100:0}%: fights {Rules.Percent(Campaign.TrainingEdge(army) - 1)} better). [Supply|Supplies] {army.Supply:0}%{(army.IsCutOff ? ", cut off" : "")}."));
            }
            foreach (var b in county.Buildings) things.Add((BuildingIcon(b), "", $"{Rules.Of(b).Name}: {Rules.Of(b).Effect}."));
            if (county.Project is { } job) things.Add((Icon.Restore, $"{job.Done * 100:0}%", $"{(job.Kind == ProjectKind.Building ? "Building" : "Repairing")} {job.Name}: {job.Done * 100:0}% done, {Hours(job.DaysLeft)} left."));
            if (things.Count > 0) Row(things, 28);

            // What only this map mode adds.
            var (lines, note) = _mode == MapMode.Infrastructure ? Condition(shown, "") : MapView.ShowsPeople(_mode) ? AboutPeople(county, "") : ([], _mode switch
            {
                MapMode.Terrain => "Borders " + string.Join(", ", shown.Neighbors.Select(i => _map.Provinces[i].Name).Order()),
                MapMode.Influence => "Influence: " + string.Join(", ", _campaign.Factions.Where(f => county.InfluenceOf(f) >= 1).OrderByDescending(county.InfluenceOf).Select(f => $"{f.Name} {county.InfluenceOf(f):0}").DefaultIfEmpty("nobody")),
                _ => "",
            });
            var details = lines.Skip(1).Where(l => l.Length > 0).ToArray();
            if (details.Length > 0 || note.Length > 0) steps.Add((4, _ => { }));
            foreach (var l in details) Text(l, Paper);
            if (note.Length > 0) Text(note, Faded);
        }

        var height = 12 + steps.Sum(s => s.Height) + 12;
        var corner = new Vector2(16, h - 16 - 28 - height);
        Banner(renderer, corner, new Vector2(width, height), null);
        if (county?.Owner is { } holderFaction) HudFont.Panel(renderer, _font, corner, new Vector2(width, 5), MapView.ColorOf(holderFaction), layer: 1);
        var at = corner.Y + 12;
        foreach (var (stepHeight, draw) in steps)
        {
            draw(at);
            at += stepHeight;
        }
        // How to move about, where it does not get in the way.
        var info = new Vector2(corner.X + width - 34, corner.Y + 10);
        DrawIcon(renderer, Icon.Info, info, 26);
        Tip(info, new Vector2(26), "Right-click: march the selected army. Right-drag or WASD: move. Wheel: zoom. Q and E: turn. Space: the whole map. 1 to 0 and M: map modes. + and -: speed. P: pause.");

        // Icons with a number beside each, on blue discs, wrapping when the row is full; each explains itself on hover.
        void Row(List<(Icon Icon, string Text, string Tip)> items, float size)
        {
            var rows = new List<List<(Icon Icon, string Text, string Tip, float X)>> { new() };
            var x = 0f;
            foreach (var item in items)
            {
                var wide = size + (item.Text.Length > 0 ? 5 + small.Measure(item.Text) : 0);
                if (x > 0 && x + wide > inner) { rows.Add([]); x = 0; }
                rows[^1].Add((item.Icon, item.Text, item.Tip, x));
                x += wide + 11;
            }
            foreach (var row in rows)
                steps.Add((size + 6, y =>
                {
                    foreach (var (icon, text, tip, left) in row)
                    {
                        var at = new Vector2(16 + pad + left, y);
                        DrawIcon(renderer, Icon.Disc, at, new Vector2(size), FlagBlue, layer: 1);
                        DrawIcon(renderer, icon, at + new Vector2(size * 0.14f), new Vector2(size * 0.72f), Vector4.One, layer: 2);
                        if (text.Length > 0) small.Draw(renderer, _font, text, new Vector2(at.X + size + 5, at.Y + (size - small.Height) / 2), Paper, layer: 1);
                        Tip(at, new Vector2(size + (text.Length > 0 ? 5 + small.Measure(text) : 0), size), tip);
                    }
                }));
        }
    }

    private static string TrainingWord(float t) => t >= 0.85f ? "Veterans" : t >= 0.5f ? "Trained" : t >= 0.2f ? "Blooded" : "Raw recruits";

    /// <summary>A big number made short: 29k, 1.2M.</summary>
    private static string Short(float n) => n >= 1e6f ? (n / 1e6f).ToString("0.#", CultureInfo.InvariantCulture) + "M" : n >= 1e4f ? (n / 1e3f).ToString("0", CultureInfo.InvariantCulture) + "k" : n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Describe(Terrain terrain) => terrain switch
    {
        Terrain.Bottomland => "river bottomland",
        Terrain.Plain => "plains",
        Terrain.RiverValley => "river valley",
        Terrain.Rim => "highland rim",
        Terrain.Basin => "central basin",
        Terrain.Plateau => "Cumberland Plateau",
        Terrain.Ridge => "ridge and valley",
        Terrain.Mountain => "mountains",
        _ => terrain.ToString(),
    };

    private static List<string> Wrap(HudFont font, string text, float width)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.Measure(longer) > width)
            {
                lines.Add(line);
                longer = word;
            }
            line = longer;
        }
        lines.Add(line);
        return lines;
    }

    public void Shutdown() { }
}
