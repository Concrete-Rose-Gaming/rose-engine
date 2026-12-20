using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Render;

namespace CaravanWars;

/// <summary>
/// The start scene: who will you lead? It shares nothing with the map scene but the meshes. The home of the faction
/// under consideration stands alone on a dark stage, and the map appears only once the choice is made.
/// </summary>
public sealed partial class CaravanGame
{
    private static readonly Vector3 Stage = new(0.085f, 0.060f, 0.048f);

    private readonly StrategyCamera _stage = new() { MinDistance = 10, MaxDistance = 900, NearPitch = 0.52f, FarPitch = 0.62f };
    private Faction? _candidate;
    private float _stageTurn = NorthUp;
    private bool _lightsAreDown;

    /// <summary>Nobody has been chosen yet, so this scene is on instead of the map.</summary>
    private bool IsChoosing => _campaign.Player is null && !_watching;

    private static float StageList(int w) => Math.Min(400, w * 0.31f);

    /// <summary>Each scene has its own air: dark around the stage, haze over the map.</summary>
    private void LightScene()
    {
        if (_lightsAreDown == IsChoosing) return;
        _lightsAreDown = IsChoosing;
        var air = IsChoosing ? Stage : MapView.Haze;
        _renderer.ClearColor = new Vector4(air, 1);
        _renderer.Lighting.HazeColor = air;
    }

    private void UpdateStart(float seconds, int w, int h)
    {
        _candidate ??= _campaign.Factions[0];
        // Nothing done here may carry over to the map.
        foreach (var key in _modeKeys) key.TakePress();
        foreach (var b in new[] { _pause, _home, _grab, _turn }) b.TakePress();
        _input.TakeWheel();
        _wasGrabbing = false;
        _lastPointer = _input.Pointer;

        _stageTurn += 0.12f * seconds;
        var home = _candidate.Capital;
        _stage.Snap(home.Center, MathF.Sqrt(home.Area) * 1.7f * Math.Max(1f, 16f / 9f * h / w), _stageTurn);
        _stage.Apply(_renderer.Camera);
        // Put the county in the middle of the free space beside the list and above the text.
        var spot = new Vector2((StageList(w) + w) / 2, h * 0.34f);
        if (StrategyCamera.Ground(_renderer.Camera, spot, w, h) is { } ground)
        {
            _stage.Snap(home.Center * 2 - ground, _stage.Distance, _stageTurn);
            _stage.Apply(_renderer.Camera);
        }
        _renderer.Lighting.HazeStart = _stage.Distance * 10;
        _renderer.Lighting.HazeEnd = _stage.Distance * 20;
        _view.Update(null, false, null, seconds);

        if (!_select.IsDown && (_wasSelecting || _select.TakePress()) && _buttons.FindLast(b => Inside(b.Box, _input.Pointer)) is { Press: { } press }) press();
        _wasSelecting = _select.IsDown;
        if (_wasSelecting) _select.TakePress();
    }

    private void RenderStart(Renderer renderer, int w, int h)
    {
        var f = _candidate ?? _campaign.Factions[0];
        _view.DrawHome(f);
        if (w == 0) return;
        ClearUi();
        var (big, font) = (HudFont.Size32, HudFont.Size17);
        var list = StageList(w);
        HudFont.Panel(renderer, _font, Vector2.Zero, new Vector2(list, h), PanelColor);
        HudFont.Panel(renderer, _font, new Vector2(list, 0), new Vector2(3, h), MapView.ColorOf(f), layer: 1);

        const float left = 28;
        var wide = list - left * 2;
        big.Draw(renderer, _font, "Project 4X-2", new Vector2(left, 26), Paper);
        font.Draw(renderer, _font, "Tennessee, some 15 years after the war", new Vector2(left, 68), Faded);
        font.Draw(renderer, _font, "Who will you lead?", new Vector2(left, 112), Paper);
        var y = 142f;
        foreach (var x in _campaign.Factions)
        {
            Button(renderer, new Vector2(left, y), new Vector2(wide, 54), "", () => _candidate = x, right: "");
            HudFont.Panel(renderer, _font, new Vector2(left, y), new Vector2(x == f ? wide : 8, 54), MapView.ColorOf(x) * (x == f ? new Vector4(0.62f, 0.62f, 0.62f, 1) : Vector4.One), layer: 1);
            font.Draw(renderer, _font, x.Name, new Vector2(left + 22, y + 6), Paper, layer: 2);
            font.Draw(renderer, _font, x.City, new Vector2(left + 22, y + 27), x == f ? Paper : Faded, layer: 2);
            y += 60;
        }
        // The other ways in, at the bottom.
        y = Math.Max(y + 14, h - 138);
        Button(renderer, new Vector2(left, y), new Vector2(wide, 32), "Just watch a game", () => WatchGame(Environment.TickCount & 0xFFFF));
        font.Draw(renderer, _font, "Try a battle", new Vector2(left, y + 44), Faded, layer: 1);
        var half = (wide - 6) / 2;
        Button(renderer, new Vector2(left, y + 70), new Vector2(half, 32), "In the open", () => TryBattle(false));
        Button(renderer, new Vector2(left + half + 6, y + 70), new Vector2(half, 32), "In a city", () => TryBattle(true));

        // Who they are, under their home.
        var at = list + 48;
        var room = w - at - 48;
        var people = _campaign.StateOf(f).Culture;
        var county = _campaign.CountyOf(f.Capital);
        (string Head, List<string> Text)[] facts =
        [
            ("The land", Wrap(font, $"{f.Situation}.", (room - 40) / 2)),
            ("The people", Wrap(font, $"{people.Name}: {people.About}. They want {Campaign.Wants(people.Taste)}.", (room - 40) / 2)),
        ];
        var tall = facts.Max(x => x.Text.Count) * (font.Height + 3);
        var top = h - 28 - 44 - 24 - tall - 28 - 74;
        big.Draw(renderer, _font, f.FullName, new Vector2(at, top), Paper);
        font.Draw(renderer, _font, $"{f.City}, {county.People.ToString("N0", CultureInfo.InvariantCulture)} people", new Vector2(at, top + 40), Faded);
        for (var i = 0; i < facts.Length; i++)
        {
            var x = at + i * ((room - 40) / 2 + 40);
            font.Draw(renderer, _font, facts[i].Head, new Vector2(x, top + 74), Rust);
            for (var k = 0; k < facts[i].Text.Count; k++) font.Draw(renderer, _font, facts[i].Text[k], new Vector2(x, top + 100 + k * (font.Height + 3)), Paper);
        }
        Button(renderer, new Vector2(at, h - 72), new Vector2(Math.Min(300, room), 44), $"Lead {f.Name}", () => Lead(f), on: true);
    }
}
