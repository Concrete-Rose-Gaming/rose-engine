using System.Globalization;
using System.Numerics;
using CaravanWars.Sim;
using Rose;
using Rose.Assets;
using Rose.Geometry;
using Rose.Gpu;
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

    private readonly List<Handle<Texture>> _flags = new();
    private readonly List<(Handle<Texture> Picture, Vector2 Size)> _smallFlags = new();
    private Handle<Mesh> _pole;

    private void LoadFlags(AssetStore assets)
    {
        foreach (var (id, big, small) in new[]
        {
            ("memphis", Assets.Flags.Memphis, Assets.Flags.MemphisSmall), ("nashville", Assets.Flags.Nashville, Assets.Flags.NashvilleSmall),
            ("murfreesboro", Assets.Flags.Murfreesboro, Assets.Flags.MurfreesboroSmall), ("knoxville", Assets.Flags.Knoxville, Assets.Flags.KnoxvilleSmall),
            ("chattanooga", Assets.Flags.Chattanooga, Assets.Flags.ChattanoogaSmall),
        })
        {
            if (_campaign.Factions[_flags.Count].Id != id) throw new InvalidDataException($"The flags are not in the order of the factions: {id} is number {_flags.Count + 1}");
            _flags.Add(assets.LoadTexture(big));
            var picture = assets.LoadTexture(small);
            _smallFlags.Add((picture, assets.TryGet(picture, out var t) ? new Vector2(t.Width, t.Height) : default));
        }
        // One unit high and as wide, hanging down from the origin; a knob on top.
        var pole = new MeshBuilder();
        Vector2[] Round(float radius) => Enumerable.Range(0, 10).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 10), MathF.Sin(i * MathF.Tau / 10)) * radius).ToArray();
        pole.AddPrism([Round(1f)], -1, 0, Vector4.One, Vector4.One, Vector4.One * 0.6f);
        pole.AddPrism([Round(1.9f)], 0, 0.03f, new(1f, 0.86f, 0.45f, 1), new(0.95f, 0.76f, 0.35f, 1), new(0.70f, 0.50f, 0.20f, 1));
        _pole = _renderer.Meshes.Create(pole.Build(), "flagpole");
    }

    /// <summary>The faction's flag, held up in front of the camera: the county turns behind it, but the flag does not.</summary>
    private void FlyFlag(Renderer renderer, Faction f, int w, int h)
    {
        var camera = renderer.Camera;
        var away = _stage.Distance;
        var unit = 2 * away * MathF.Tan(camera.FieldOfViewY / 2) / h; // what a pixel measures at that distance
        Vector3 At(float x, float y) => camera.Position + camera.Forward * away + Vector3.Transform(new Vector3((x - w / 2f) * unit, (h / 2f - y) * unit, 0), camera.Rotation);

        var room = w - StageList(w);
        var tall = Math.Min(h * 0.30f, room * 0.23f);
        var small = _smallFlags[f.Index].Size;
        var size = new Vector2(tall * small.X / small.Y, tall) * unit;
        var x = StageList(w) + room * 0.08f;
        var top = h * 0.11f;
        // Turned a little, so the waves show.
        var turn = Matrix4x4.CreateFromYawPitchRoll(0.30f, 0, 0) * Matrix4x4.CreateFromQuaternion(camera.Rotation);
        renderer.Flags.Draw(_flags[f.Index], turn * Matrix4x4.CreateTranslation(At(x, top)), size, _seconds);
        var thick = 4f * unit;
        renderer.Meshes.Draw(_pole, Matrix4x4.CreateScale(thick, h * 0.40f * unit, thick) * turn * Matrix4x4.CreateTranslation(At(x - 4, top - 8)), new Vector4(0.78f, 0.72f, 0.66f, 1), unlit: 0.6f);
    }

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
        var reach = home.Polygons.Max(p => p[0].Max(v => Vector2.Distance(v, home.Center))); // no corner may swing out of sight
        _stage.Snap(home.Center, reach * 3.9f * Math.Max(1f, 16f / 9f * h / w), _stageTurn);
        _stage.Apply(_renderer.Camera);
        // Put the county on the right of the free space beside the list, above the text. The flag flies on its left.
        var spot = new Vector2(float.Lerp(StageList(w), w, 0.74f), h * 0.33f);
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

    private static readonly Vector4 Gold = new(0.98f, 0.78f, 0.28f, 1);

    /// <summary>Where the text about a faction begins. It stands on the button at the bottom and grows upwards.</summary>
    private static float StoryTop(int h, int lines) => h - 72 - 20 - lines * (HudFont.Size17.Height + 2) - 70;

    private void RenderStart(Renderer renderer, int w, int h)
    {
        var f = _candidate ?? _campaign.Factions[0];
        _view.DrawHome(f);
        if (w == 0) return;
        FlyFlag(renderer, f, w, h);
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
            var small = _smallFlags[x.Index];
            renderer.Ui.Draw(small.Picture, new Vector3(left + wide - 9 - small.Size.X, h - y - 46, 0), small.Size, origin: Vector2.Zero, layer: 2);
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
        var wideRoom = room - 2 * 32;
        (float Wide, string Head, List<(string Text, Vector4 Color)> Lines)[] facts =
        [
            (wideRoom * 0.30f, "Home", [.. Lines($"{f.Situation}.", 0.30f, Paper), .. Lines($"Its people, the {people.Name}, want {Campaign.Wants(people.Taste)}.", 0.30f, Faded)]),
            (wideRoom * 0.36f, "Troops", f.Doctrine.Roster.SelectMany(k => Lines($"{Rules.Of(k).Name}: {char.ToLowerInvariant(Rules.Of(k).Effect[0])}{Rules.Of(k).Effect[1..]}", 0.36f, Rules.Of(k).Flies ? Gold : Paper)).ToList()),
            (wideRoom * 0.34f, "Strengths and weaknesses", [.. f.Doctrine.Strong.SelectMany(t => Lines("+ " + t, 0.34f, Gain)), .. f.Doctrine.Weak.SelectMany(t => Lines("- " + t, 0.34f, Bad))]),
        ];
        IEnumerable<(string, Vector4)> Lines(string text, float share, Vector4 color) => Wrap(font, text, wideRoom * share).Select(t => (t, color));
        var top = StoryTop(h, facts.Max(x => x.Lines.Count));
        big.Draw(renderer, _font, f.FullName, new Vector2(at, top), Paper);
        font.Draw(renderer, _font, $"{f.City}, {county.People.ToString("N0", CultureInfo.InvariantCulture)} people", new Vector2(at + HudFont.Size32.Measure(f.FullName) + 16, top + 14), Faded);
        var x0 = (float)at;
        foreach (var (wideHere, head, lines) in facts)
        {
            font.Draw(renderer, _font, head, new Vector2(x0, top + 46), Rust);
            for (var k = 0; k < lines.Count; k++) font.Draw(renderer, _font, lines[k].Text, new Vector2(x0, top + 70 + k * (font.Height + 2)), lines[k].Color);
            x0 += wideHere + 32;
        }
        Button(renderer, new Vector2(at, h - 72), new Vector2(Math.Min(300, room), 44), $"Lead {f.Name}", () => Lead(f), on: true);
    }
}
