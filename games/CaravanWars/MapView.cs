using System.Numerics;
using System.Runtime.CompilerServices;
using CaravanWars.Sim;
using Rose;
using Rose.Geometry;
using Rose.Render;

namespace CaravanWars;

/// <summary>Turns the province map into raised 3D land and draws it.</summary>
public sealed class MapView
{
    private const float Floor = -5f;
    private const float LiftHeight = 2.5f;

    private readonly Campaign _campaign;
    private readonly ProvinceMap _map;
    private readonly Vector4[] _colors;
    private Handle<Mesh> _city, _rivers, _rails, _dot, _arrow, _banner, _truck, _walkers, _rotor;
    private readonly Figure[] _figures;
    private float _time;
    private readonly Dictionary<SiteKind, Handle<Mesh>> _works;
    private readonly Dictionary<BuildingKind, Handle<Mesh>> _buildings;
    /// <summary>Interstates cut at the county lines, because each county repairs its own stretch. The last entry is out of state.</summary>
    private Handle<Mesh>?[] _roads = [];
    private LandLines _lines = null!; // set by SetLevel
    private readonly MeshBatch _meshes;
    private readonly Handle<Mesh>[] _land;
    private readonly Handle<Mesh>[] _outlines;
    private readonly Handle<Mesh> _scenery;
    private readonly Handle<Mesh> _peak;
    private readonly List<(int Province, Matrix4x4 Local, Vector4 Tint)> _peaks = new();
    /// <summary>Each county's height on the terrain map, and on every other map: all level, so nothing hides behind a plateau.</summary>
    private readonly float[] _relief, _even;
    /// <summary>Which of the two the map stands at now (see <see cref="Draw"/>).</summary>
    private float[] _base;
    private bool _level0;
    private const float Level = 4f;
    private readonly float[] _lift;
    private readonly float[] _tops;

    /// <summary>The haze everything fades into; also the sky.</summary>
    public static readonly Vector3 Haze = new(0.86f, 0.77f, 0.64f);

    public MapView(Campaign campaign, MeshBatch meshes)
    {
        _campaign = campaign;
        var map = _map = campaign.Map;
        _meshes = meshes;
        var n = map.Provinces.Count;
        _colors = new Vector4[n];
        _land = new Handle<Mesh>[n];
        _outlines = new Handle<Mesh>[n];
        _relief = _base = new float[n];
        _even = Enumerable.Repeat(Level, n).ToArray();
        _lift = new float[n];
        _tops = new float[n];
        foreach (var p in map.Provinces)
        {
            // A little variation per county, steady from run to run, so equal neighbours still read as two places.
            var noise = new Random(p.Fips);
            var (height, color) = Look(p.Terrain);
            _base[p.Index] = _tops[p.Index] = height + (noise.NextSingle() - 0.5f) * 1.4f;
            color *= 1f + (noise.NextSingle() - 0.5f) * 0.11f;
            color.W = 1;
            _colors[p.Index] = color;
            Build(p, color);
            PlacePeaks(p, noise, color);
        }
        _scenery = BuildScenery();
        _peak = BuildPeak();
        _city = BuildCity();

        var all = campaign.Infrastructure.Lines;
        // Roads, rivers and trails twice: draped over the relief, and lying on the level map.
        foreach (var level in new[] { false, true })
        {
            _lines = new LandLines(map, level ? _even : _relief);
            _linesOf[level ? 1 : 0] = _lines;
            _riversOf[level ? 1 : 0] = BuildLines("rivers", all.Where(l => l.Kind is LineKind.River or LineKind.Stream), l => l.Kind == LineKind.River ? 2.4f : 1.1f, RiverColor, 0.14f);
            _railsOf[level ? 1 : 0] = BuildLines("railroads", all.Where(l => l.Kind == LineKind.Railroad), _ => 0.75f, RailColor, 0.24f);
            _roadsOf[level ? 1 : 0] = BuildRoads(all.Where(l => l.Kind == LineKind.Interstate));
            _trailsOf[level ? 1 : 0] = campaign.TradeRoutes.Select(r => _lines.Drape([r.A.Center, r.B.Center], 3f)).ToArray();
        }
        SetLevel(true);
        BuildZones();
        _buildings = Works.BuildBuildings(meshes);
        _works = Works.BuildAll(meshes);
        (_figures, _rotor) = (UnitFigures.BuildAll(meshes), UnitFigures.BuildRotor(meshes));
        (_dot, _arrow, _banner, _truck) = (Works.BuildDot(meshes), Works.BuildArrow(meshes), Works.BuildBanner(meshes), Works.BuildTruck(meshes));
        _walkers = Works.BuildWalkers(meshes);
        for (var i = 0; i < campaign.TradeRoutes.Count; i++) _trailOf[(campaign.TradeRoutes[i].A.Index, campaign.TradeRoutes[i].B.Index)] = i;
    }

    private readonly LandLines[] _linesOf = new LandLines[2];
    private readonly Handle<Mesh>[] _riversOf = new Handle<Mesh>[2], _railsOf = new Handle<Mesh>[2];
    private readonly Handle<Mesh>?[][] _roadsOf = new Handle<Mesh>?[2][];
    private readonly List<Vector3>[][] _trailsOf = new List<Vector3>[2][];

    /// <summary>
    /// Only the terrain map shows the land's heights; every other map is level, so that the colours of who holds what,
    /// and the armies on them, are never hidden behind a plateau. Everything that stands on the land follows.
    /// </summary>
    private void SetLevel(bool level)
    {
        if (_roads.Length > 0 && level == _level0) return;
        _level0 = level;
        var i = level ? 1 : 0;
        (_base, _lines, _rivers, _rails, _roads, _trails) = (level ? _even : _relief, _linesOf[i], _riversOf[i], _railsOf[i], _roadsOf[i], _trailsOf[i]);
        for (var p = 0; p < _tops.Length; p++) _tops[p] = _base[p] + _lift[p];
    }

    /// <summary>How the land of a county is drawn: squashed from its relief down to the level map when that is shown.</summary>
    private Matrix4x4 LandAt(int province)
    {
        var lift = Matrix4x4.CreateTranslation(0, _lift[province], 0);
        if (!_level0) return lift;
        var squash = (Level - Floor) / (_relief[province] - Floor);
        return Matrix4x4.CreateTranslation(0, -Floor, 0) * Matrix4x4.CreateScale(1, squash, 1) * Matrix4x4.CreateTranslation(0, Floor, 0) * lift;
    }

    public static readonly Vector4 RoadColor = new(0.96f, 0.71f, 0.22f, 1), RailColor = new(0.27f, 0.21f, 0.19f, 1), RiverColor = new(0.30f, 0.53f, 0.66f, 1);

    public static readonly Vector4 BrokenRoadColor = new(0.55f, 0.46f, 0.38f, 1);

    private Handle<Mesh>?[] BuildRoads(IEnumerable<MapLine> lines)
    {
        var builders = new MeshBuilder[_map.Provinces.Count + 1];
        foreach (var line in lines)
        {
            var path = _lines.Drape(line.Points, 1.5f);
            var owner = path.Select(v => _map.At(new Vector2(v.X, v.Z))?.Index ?? _map.Provinces.Count).ToArray();
            for (var start = 0; start < path.Count - 1;)
            {
                var end = start + 1;
                while (end < path.Count - 1 && owner[end] == owner[start]) end++;
                var b = builders[owner[start]] ??= new MeshBuilder();
                var run = path.GetRange(start, end - start + 1);
                LandLines.AddRibbon(b, run, 2.6f, 0.26f, new(0.25f, 0.2f, 0.2f, 1));
                LandLines.AddRibbon(b, run, 1.5f, 0.34f, Vector4.One);
                start = end;
            }
        }
        return builders.Select(b => b is null ? (Handle<Mesh>?)null : _meshes.Create(b.Build(), "interstate")).ToArray();
    }

    private Handle<Mesh> BuildLines(string name, IEnumerable<MapLine> lines, Func<MapLine, float> width, Vector4 color, float above)
    {
        var b = new MeshBuilder();
        foreach (var line in lines)
        {
            var w = width(line);
            var path = _lines.Drape(line.Points, w);
            LandLines.AddRibbon(b, path, w, above, color);
        }
        return _meshes.Create(b.Build(), name);
    }

    public static Vector4 ColorOf(Terrain terrain) => Look(terrain).Color;

    /// <summary>Where something standing at a map position touches the ground.</summary>
    public Vector3 OnLand(Vector2 p) => new(p.X, _lines.HeightAt(p), p.Y);

    /// <summary>Where an army stands. At a capital it camps beside the towers rather than inside them.</summary>
    public Vector3 Stand(Army army)
    {
        var p = army.Position;
        // Two armies in a battle stand apart, each on the side it came from.
        if (army.IsFighting && _campaign.Battles.FirstOrDefault(b => b.Province == army.Province) is { } battle) return OnLand(battle.Zone.Center + battle.From * (battle.Armies(1).Contains(army) ? 8f : -8f));
        // Between two fights for a county each side waits in the part it holds.
        var zones = _campaign.CountyOf(army.Province).Zones;
        if (!army.IsMarching && zones.Any(z => z.Owner != zones[0].Owner) && zones.LastOrDefault(z => z.Owner == army.Faction) is { } mine) return OnLand(mine.Center);
        if (!army.IsMarching && _campaign.Factions.Any(f => _campaign.StateOf(f).Capital == army.Province)) p += new Vector2(10, 1);
        return OnLand(p);
    }

    /// <summary>A battle on the map: its field, shrunk to fit the county, with more soldiers the closer you look.</summary>
    public Ground GroundOf(Battle b, float distance)
    {
        var shrink = b.Skirmish.Field.Shrink;
        distance /= shrink;
        var (every, figure) = distance < 42 ? (1, 0.21f) : distance < 70 ? (2, 0.46f) : (4, 0.82f);
        return new Ground(b.Zone.Center, b.From, b.Scale, shrink, figure * shrink, every, p =>
        {
            // Road and water are laid on top of the land.
            var at = b.ToField(p);
            return (_level == b.Province ? _tops[b.Province.Index] : HeightAt(p)) + (b.Skirmish.OnRoad(at, 8) ? 0.06f : 0.04f);
        });
    }

    private float HeightAt(Vector2 p) => _lines.HeightAt(p);

    /// <summary>Current top height of each province, by index, for <see cref="MapPicker"/>.</summary>
    public ReadOnlySpan<float> Heights => _tops;

    /// <summary>Height and colour. The map is about 700 km wide, so these heights are exaggerated some thirty to fifty times.</summary>
    private static (float Height, Vector4 Color) Look(Terrain terrain) => terrain switch
    {
        Terrain.Bottomland => (2.0f, new(0.57f, 0.60f, 0.40f, 1)),
        Terrain.Plain => (4.0f, new(0.79f, 0.69f, 0.42f, 1)),
        Terrain.RiverValley => (2.6f, new(0.49f, 0.60f, 0.50f, 1)),
        Terrain.Rim => (9.0f, new(0.74f, 0.58f, 0.39f, 1)),
        Terrain.Basin => (4.6f, new(0.83f, 0.74f, 0.53f, 1)),
        Terrain.Plateau => (19.0f, new(0.66f, 0.42f, 0.32f, 1)),
        Terrain.Ridge => (10.0f, new(0.56f, 0.56f, 0.43f, 1)),
        Terrain.Mountain => (15.0f, new(0.39f, 0.46f, 0.43f, 1)),
        _ => throw new ArgumentOutOfRangeException(nameof(terrain)),
    };

    private void Build(Province p, Vector4 color)
    {
        var top = _relief[p.Index];
        var land = new MeshBuilder();
        var outline = new MeshBuilder();
        foreach (var rings in p.Polygons)
        {
            land.AddPrism(rings, Floor, top, color, Shade(color, 0.92f), Shade(color, 0.62f));
            land.AddBorder(rings, top + 0.03f, 0.55f, Shade(color, 0.50f));
            outline.AddBorder(rings, top + 0.10f, 1.5f, Vector4.One);
        }
        _land[p.Index] = _meshes.Create(land.Build(), p.Name);
        _outlines[p.Index] = _meshes.Create(outline.Build(), p.Name + " outline");
    }

    /// <summary>Scatter peaks over the mountain counties.</summary>
    private void PlacePeaks(Province p, Random noise, Vector4 color)
    {
        if (p.Terrain != Terrain.Mountain) return;
        const float spacing = 7.5f, radius = 5.0f, height = 10f;
        var tries = (int)(p.Area / (spacing * spacing) * 12);
        var placed = new List<Vector2>();
        for (var i = 0; i < tries; i++)
        {
            var at = new Vector2(float.Lerp(p.Min.X, p.Max.X, noise.NextSingle()), float.Lerp(p.Min.Y, p.Max.Y, noise.NextSingle()));
            var size = 0.65f + noise.NextSingle() * 0.6f;
            var turn = noise.NextSingle() * MathF.Tau;
            // Its whole foot must stand on this county, or it would hang over the edge.
            if (placed.Any(q => Vector2.Distance(q, at) < spacing)) continue;
            var fits = true;
            for (var k = 0; k < 8 && fits; k++)
                fits = p.Contains(at + new Vector2(MathF.Cos(k * MathF.Tau / 8), MathF.Sin(k * MathF.Tau / 8)) * (radius * size + 0.8f));
            if (!fits) continue;
            placed.Add(at);
            var local = Matrix4x4.CreateScale(radius * size, height * size, radius * size) * Matrix4x4.CreateRotationY(turn) * Matrix4x4.CreateTranslation(at.X, _relief[p.Index], at.Y);
            _peaks.Add((p.Index, local, Shade(color, 1.05f)));
        }
    }

    /// <summary>Peaks make way for a battle, or squads would walk into them and nobody could see the town behind.</summary>
    private bool IsOnBattlefield(Matrix4x4 peak)
    {
        var at = new Vector2(peak.M41, peak.M43);
        foreach (var b in _campaign.Battles)
        {
            var on = b.ToField(at);
            var (foot, half) = (new Vector2(peak.M11, peak.M13).Length() / b.Scale, b.Skirmish.Field.Half);
            if (MathF.Abs(on.X) < half.X + foot && MathF.Abs(on.Y) < half.Y + foot) return true;
        }
        return false;
    }

    private Handle<Mesh> BuildPeak()
    {
        var b = new MeshBuilder();
        b.AddCone(Vector3.Zero, 1f, 1f, 6, new(0.80f, 0.80f, 0.80f, 1), new(1f, 1f, 1f, 1));
        return _meshes.Create(b.Build(), "peak");
    }

    /// <summary>A capital: a huddle of broken towers, tallest in the middle.</summary>
    private Handle<Mesh> BuildCity()
    {
        var b = new MeshBuilder();
        var noise = new Random(7);
        var concrete = new Vector4(0.80f, 0.76f, 0.70f, 1);
        for (var x = -2; x <= 2; x++)
            for (var z = -2; z <= 2; z++)
            {
                var away = MathF.Sqrt(x * x + z * z);
                if (away > 2.3f || noise.NextSingle() < 0.12f) continue;
                var at = new Vector2(x, z) * 2.9f + new Vector2(noise.NextSingle() - 0.5f, noise.NextSingle() - 0.5f) * 0.8f;
                var half = new Vector2(0.75f + noise.NextSingle() * 0.4f, 0.75f + noise.NextSingle() * 0.4f);
                var height = (2.6f - away) * 4.2f * (0.6f + noise.NextSingle() * 0.7f) + 1.5f;
                var tone = Shade(concrete, 0.82f + noise.NextSingle() * 0.25f);
                Vector2[] block = [at - half, new(at.X + half.X, at.Y - half.Y), at + half, new(at.X - half.X, at.Y + half.Y)];
                b.AddPrism([block], 0, height, tone, tone, Shade(tone, 0.6f));
            }
        return _meshes.Create(b.Build(), "city");
    }

    public static Vector4 ColorOf(Faction f) => new((f.Color >> 16 & 255) / 255f, (f.Color >> 8 & 255) / 255f, (f.Color & 255) / 255f, 1);

    /// <summary>The states around, as one low plate that dissolves into the haze away from the playable land.</summary>
    private Handle<Mesh> BuildScenery()
    {
        var edge = _map.Provinces.SelectMany(p => p.Polygons).SelectMany(r => r[0]).Where((_, i) => i % 6 == 0).ToArray();
        var b = new MeshBuilder();
        foreach (var rings in _map.Scenery)
        {
            var center = Polygon.Centroid(rings[0]);
            var fade = Math.Clamp((edge.Min(q => Vector2.Distance(q, center)) - 15f) / 190f, 0f, 1f);
            b.AddPolygon(rings, 0f, Mix(new(0.70f, 0.62f, 0.51f, 1), fade));
            b.AddBorder(rings, 0.03f, 0.35f, Mix(new(0.60f, 0.52f, 0.43f, 1), fade));
        }
        return _meshes.Create(b.Build(), "scenery");
    }

    private static Vector4 Mix(Vector4 color, float haze) => Vector4.Lerp(color, new Vector4(Haze, 1), haze);

    private static Vector4 Shade(Vector4 c, float by) => new(c.X * by, c.Y * by, c.Z * by, c.W);

    /// <summary>Ease the selected province up and the others back down.</summary>
    private Province? _level;

    /// <param name="lift">False while roads lie across the land: they would not rise with it.</param>
    /// <param name="battle">Being looked at: the land around it is levelled, so that no county border cuts through the field.</param>
    public void Update(Province? selected, bool lift, Battle? battle, float seconds)
    {
        _time += seconds;
        _level = battle?.Province;
        var t = 1f - MathF.Exp(-14f * seconds);
        for (var i = 0; i < _lift.Length; i++)
        {
            var p = _map.Provinces[i];
            var near = battle is not null && Vector2.Clamp(battle.Zone.Center, p.Min, p.Max) is var q && Vector2.Distance(q, battle.Zone.Center) < 36;
            _lift[i] = float.Lerp(_lift[i], near ? _base[battle!.Province.Index] - _base[i] : lift && selected?.Index == i ? LiftHeight : 0f, t);
            _tops[i] = _base[i] + _lift[i];
        }
    }

    /// <summary>The land's colour in each mode: its own, its owner's, or greyed back so the markings stand out.</summary>
    private Vector4 Paint(Province p, MapMode mode)
    {
        var own = _colors[p.Index];
        var owner = _campaign.OwnerOf(p);
        var quiet = new Vector4(0.74f, 0.69f, 0.60f, 1);
        // Soldiers in faction colours need plainer ground to stand out from.
        if (mode is (MapMode.Factions or MapMode.Troops or MapMode.Diplomacy) && _campaign.Battles.Any(b => b.Province == p)) return Vector4.Lerp(own, owner is null ? own : ColorOf(owner), 0.45f);
        return mode switch
        {
            MapMode.Terrain => own,
            MapMode.Infrastructure => Vector4.Lerp(own, ConditionColor(_campaign.ConditionOf(p)), 0.88f),
            MapMode.Influence => PaintInfluence(p, quiet),
            MapMode.Diplomacy => owner is null ? Vector4.Lerp(own, quiet, 0.8f) : Vector4.Lerp(own, StanceColor(_campaign, owner), 0.85f),
            MapMode.Population => Vector4.Lerp(own, PeopleColor(_campaign.CountyOf(p).People), 0.92f),
            MapMode.Happiness => Vector4.Lerp(own, MoodColor(_campaign.CountyOf(p).Happiness), 0.92f),
            MapMode.Cultures => PaintCulture(_campaign.CountyOf(p), quiet),
            MapMode.Wealth => Vector4.Lerp(own, WealthColor(_campaign.CountyOf(p).WealthEach), 0.92f),
            MapMode.Trade => Vector4.Lerp(own, Traded is { } good ? PriceColor(_campaign.CountyOf(p).PriceLevel(good)) : Vector4.Lerp(quiet, BusyColor, Math.Clamp(_campaign.CountyOf(p).TradeVolume / 40f, 0, 0.8f)), 0.92f),
            MapMode.Troops => Vector4.Lerp(Vector4.Lerp(own, quiet, 0.6f), owner is null ? quiet : ColorOf(owner), owner is null ? 0f : 0.5f),
            _ => owner is null ? own : Vector4.Lerp(own, ColorOf(owner), 0.8f),
        };
    }

    public static readonly Vector4 RuinedColor = new(0.60f, 0.54f, 0.50f, 1), WorkingColor = new(0.36f, 0.64f, 0.45f, 1);

    /// <summary>Ash where nothing works, through straw, to green where everything does.</summary>
    public static Vector4 ConditionColor((int Working, int Possible) c)
    {
        var straw = new Vector4(0.80f, 0.74f, 0.48f, 1);
        var t = c.Possible == 0 ? 0 : c.Working / (float)c.Possible;
        return t < 0.5f ? Vector4.Lerp(RuinedColor, straw, t * 2) : Vector4.Lerp(straw, WorkingColor, t * 2 - 1);
    }

    /// <summary>An interstate brightens while it is being repaired.</summary>
    private Vector4 PaintRoad(int province)
    {
        if (province >= _map.Provinces.Count) return BrokenRoadColor;
        var c = _campaign.CountyOf(_map.Provinces[province]);
        return c.RoadRepaired ? RoadColor : c.Project is { Kind: ProjectKind.Road } job ? Vector4.Lerp(BrokenRoadColor, RoadColor, job.Done * 0.7f) : BrokenRoadColor;
    }

    private Vector4 PaintInfluence(Province p, Vector4 quiet)
    {
        var c = _campaign.CountyOf(p);
        var top = _campaign.Factions.MaxBy(c.InfluenceOf)!;
        return Vector4.Lerp(Vector4.Lerp(_colors[p.Index], quiet, 0.85f), ColorOf(top), c.InfluenceOf(top) / 100f * 0.9f);
    }

    public static readonly Vector4 OwnColor = new(0.97f, 0.88f, 0.62f, 1), AllyColor = new(0.30f, 0.62f, 0.36f, 1), TradeColor = new(0.33f, 0.60f, 0.66f, 1),
        PeaceColor = new(0.62f, 0.55f, 0.50f, 1), WarColor = new(0.76f, 0.20f, 0.16f, 1);

    public static Vector4 StanceColor(Campaign c, Faction about)
    {
        if (c.Player is not { } me) return ColorOf(about);
        if (me == about) return OwnColor;
        var r = c.Between(me, about);
        return r.Stance switch { Stance.War => WarColor, Stance.Alliance => AllyColor, _ => r.Trade ? TradeColor : PeaceColor };
    }

    /// <param name="markScale">Size of armies and their trails; larger when zoomed out, so they stay readable.</param>
    public void Draw(MapMode mode, Province? selected, Province? hovered, float markScale, bool inBattle = false)
    {
        SetLevel(mode != MapMode.Terrain);
        _meshes.Draw(_scenery, Vector3.Zero, unlit: 1f);
        foreach (var p in _map.Provinces)
        {
            // The terrain colour is baked into the mesh, so divide it out to repaint the land.
            var tint = Paint(p, mode) / _colors[p.Index];
            tint *= p == selected ? 1.14f : p == hovered ? 1.08f : 1f;
            var at = LandAt(p.Index);
            _meshes.Draw(_land[p.Index], at, tint with { W = 1 });
            if (p == selected) _meshes.Draw(_outlines[p.Index], at, new Vector4(1f, 0.95f, 0.80f, 1), unlit: 1f);
            else if (ShowsPeople(mode) && _campaign.OwnerOf(p) is { } holder) _meshes.Draw(_outlines[p.Index], at, ColorOf(holder), unlit: 1f); // the land shows figures, so the edge shows whose it is
            else if (p == hovered) _meshes.Draw(_outlines[p.Index], at, new Vector4(0.28f, 0.19f, 0.14f, 1), unlit: 1f);
            else if (selected is not null && selected.Neighbors.Contains(p.Index) && _campaign.Armies.Any(a => a.Province == selected && a.Faction == _campaign.Player)) _meshes.Draw(_outlines[p.Index], at, new Vector4(0.80f, 0.36f, 0.18f, 1), unlit: 1f); // where your army can march
        }
        foreach (var f in _campaign.Factions)
            if (_campaign.StateOf(f).Capital is { } seat && !inBattle && !IsFoughtFor(seat)) _meshes.Draw(_city, new Vector3(seat.Center.X, _tops[seat.Index], seat.Center.Y));
        if (!inBattle) foreach (var p in _map.Provinces) DrawBuildings(p);
        foreach (var (province, local, tint) in _level0 ? [] : _peaks)
            if (!IsOnBattlefield(local)) _meshes.Draw(_peak, local * Matrix4x4.CreateTranslation(0, _lift[province], 0), tint * (Paint(_map.Provinces[province], mode) / _colors[province]));

        if (mode != MapMode.Factions && !inBattle) _meshes.Draw(_rivers, Vector3.Zero, unlit: 1f);
        if (mode is MapMode.Infrastructure) _meshes.Draw(_rails, Vector3.Zero, unlit: 1f);
        if (mode is MapMode.Infrastructure or MapMode.Troops)
            for (var i = 0; i < _roads.Length; i++)
                if (_roads[i] is { } road) _meshes.Draw(road, Vector3.Zero, PaintRoad(i), unlit: 1f);
        if (mode == MapMode.Infrastructure)
            foreach (var site in _campaign.Infrastructure.Sites) _meshes.Draw(_works[site.Kind], OnLand(site.Position) + new Vector3(0, 0.3f, 0), _campaign.CountyOf(site.Province).IsRestored(site) ? null : new Vector4(0.52f, 0.47f, 0.45f, 1));
        if (!inBattle && mode is (MapMode.Factions or MapMode.Troops or MapMode.Influence)) DrawZones();
        if (mode == MapMode.Trade) DrawTrade(markScale);
        if (mode == MapMode.Population) foreach (var m in _campaign.Migrants) DrawMigrants(m, markScale);
        if (ShowsArmies(mode))
            foreach (var army in _campaign.Armies) DrawArmy(army, markScale);
        if (mode is MapMode.Troops or MapMode.Factions) DrawSupply(markScale);
    }

    /// <summary>One faction's home county and nothing else, for the start scene.</summary>
    public void DrawHome(Faction f)
    {
        SetLevel(false);
        var p = f.Capital;
        _meshes.Draw(_land[p.Index], Vector3.Zero, (ColorOf(f) / _colors[p.Index]) with { W = 1 });
        _meshes.Draw(_outlines[p.Index], Vector3.Zero, new Vector4(1f, 0.95f, 0.80f, 1), unlit: 1f);
        _meshes.Draw(_city, new Vector3(p.Center.X, _tops[p.Index], p.Center.Y));
        DrawBuildings(p);
    }

    /// <summary>The borders between zones, and whose they are while a county is being fought over.</summary>
    private void DrawZones()
    {
        foreach (var (p, zone, area, edge) in _zones)
        {
            var county = _campaign.CountyOf(p);
            var at = new Vector3(0, _tops[p.Index] + 0.03f, 0);
            var holder = county.Zones[zone].Owner;
            if (holder != county.Owner) _meshes.Draw(area, at, holder is null ? _colors[p.Index] : ColorOf(holder));
            _meshes.Draw(edge, at + new Vector3(0, 0.02f, 0), new Vector4(0.30f, 0.22f, 0.18f, 1), unlit: 1f);
        }
    }

    private readonly List<(Province Province, int Zone, Handle<Mesh> Area, Handle<Mesh> Edge)> _zones = new();

    private void BuildZones()
    {
        foreach (var p in _map.Provinces)
        {
            var sites = p.ZoneSites;
            if (sites.Count < 2) continue;
            for (var i = 0; i < sites.Count; i++)
            {
                // Every point belongs to the town nearest to it: cut the county along the lines half way between them.
                var rings = p.Polygons.Select(poly => poly[0]).Select(ring => (IEnumerable<Vector2>)ring).Select(ring =>
                {
                    var cut = ring.ToList();
                    for (var k = 0; k < sites.Count; k++) if (k != i) cut = Clip(cut, (sites[i].Center + sites[k].Center) / 2, sites[k].Center - sites[i].Center);
                    return cut.ToArray();
                }).Where(ring => ring.Length >= 3 && MathF.Abs(Rose.Geometry.Polygon.SignedArea(ring)) > 2).ToArray();
                if (rings.Length == 0) continue;
                var (area, edge) = (new MeshBuilder(), new MeshBuilder());
                foreach (var ring in rings)
                {
                    area.AddPolygon([ring], 0, Vector4.One);
                    edge.AddBorder([ring], 0, 0.16f, Vector4.One);
                }
                _zones.Add((p, i, _meshes.Create(area.Build(), "zone"), _meshes.Create(edge.Build(), "zone edge")));
            }
        }

        static List<Vector2> Clip(List<Vector2> ring, Vector2 on, Vector2 outwards)
        {
            var kept = new List<Vector2>();
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                var (da, db) = (Vector2.Dot(a - on, outwards), Vector2.Dot(b - on, outwards));
                if (da <= 0) kept.Add(a);
                if (da < 0 && db > 0 || da > 0 && db < 0) kept.Add(Vector2.Lerp(a, b, da / (da - db)));
            }
            return kept;
        }
    }

    /// <summary>The battle draws its own town, street by street, in place of the big sign for one.</summary>
    private bool IsFoughtFor(Province p) => _campaign.Battles.Any(b => b.Province == p);

    private void DrawBuildings(Province p)
    {
        var county = _campaign.CountyOf(p);
        if (IsFoughtFor(p) || (county.Buildings.Count == 0 && county.Project is null)) return;
        var capital = _campaign.Factions.Any(f => _campaign.StateOf(f).Capital == p);
        foreach (var kind in county.Buildings) At(kind, 1f);
        // A building rises out of the ground as the work goes on.
        if (county.Project is { Kind: ProjectKind.Building } job) At(job.Building, Math.Max(0.12f, job.Done));

        void At(BuildingKind kind, float grown)
        {
            var (s, c) = MathF.SinCos(0.5f + (int)kind * MathF.Tau / Enum.GetValues<BuildingKind>().Length);
            var offset = new Vector2(c, s) * (capital ? 11f : 7f);
            var spot = p.Center + offset;
            if (!p.Contains(spot)) spot = p.Center + offset * 0.5f;
            _meshes.Draw(_buildings[kind], Matrix4x4.CreateScale(1.15f, 1.15f * grown, 1.15f) * Matrix4x4.CreateTranslation(spot.X, _tops[p.Index] + 0.1f, spot.Y));
        }
    }

    public static bool ShowsArmies(MapMode mode) => mode is MapMode.Factions or MapMode.Troops or MapMode.Influence or MapMode.Diplomacy or MapMode.Trade;

    /// <summary>The goods Trade mode shows; null for everything.</summary>
    public Good? Traded { get; set; }
    private List<Vector3>[] _trails = [];

    public static Vector4 ColorOf(Good good) => good switch
    {
        Good.Food => new(0.52f, 0.74f, 0.28f, 1), Good.Fuel => new(0.93f, 0.50f, 0.16f, 1), Good.Scrap => new(0.55f, 0.66f, 0.76f, 1), _ => new(0.86f, 0.42f, 0.66f, 1),
    };

    public static readonly Vector4 EmptyColor = new(0.78f, 0.72f, 0.62f, 1), CrowdColor = new(0.42f, 0.14f, 0.36f, 1), PoorColor = new(0.62f, 0.25f, 0.18f, 1), MiddlingColor = new(0.88f, 0.76f, 0.50f, 1),
        RichColor = new(0.20f, 0.52f, 0.36f, 1), BusyColor = new(0.28f, 0.42f, 0.56f, 1);

    private static Vector4 Ramp(float t, Vector4 low, Vector4 middle, Vector4 high) =>
        t < 0.5f ? Vector4.Lerp(low, middle, Math.Clamp(t * 2, 0, 1)) : Vector4.Lerp(middle, high, Math.Clamp(t * 2 - 1, 0, 1));

    /// <summary>From 2,000 people to 40,000, each doubling one even step.</summary>
    public static Vector4 PeopleColor(float people) => Vector4.Lerp(EmptyColor, CrowdColor, Math.Clamp(MathF.Log(Math.Max(1, people) / 2000f) / MathF.Log(20f), 0, 1));
    public static bool ShowsPeople(MapMode mode) => mode is MapMode.Population or MapMode.Wealth or MapMode.Trade or MapMode.Cultures or MapMode.Happiness;

    /// <summary>Red where people are about to turn on their rulers, green where they are content.</summary>
    public static Vector4 MoodColor(float happiness) => Ramp((happiness - 25) / 45f, PoorColor, MiddlingColor, RichColor);

    public static Vector4 ColorOf(Culture x) => new((x.Color >> 16 & 255) / 255f, (x.Color >> 8 & 255) / 255f, (x.Color & 255) / 255f, 1);

    /// <summary>The colour of the largest culture, paler the fewer they are.</summary>
    private Vector4 PaintCulture(County c, Vector4 quiet)
    {
        var main = _campaign.MainCultureOf(c);
        return Vector4.Lerp(quiet, ColorOf(main), Math.Clamp(c.ShareOf(main) * 1.3f, 0.35f, 0.95f));
    }

    public static Vector4 WealthColor(float each) => Ramp(each / 24f, PoorColor, MiddlingColor, RichColor);
    /// <summary>Cheap is green, the usual price sandy, dear is red.</summary>
    public static Vector4 PriceColor(float level) => Ramp(level < 1 ? (1 - level) / 1.4f + 0.5f : 0.5f - (level - 1) / 3f, PoorColor, MiddlingColor, RichColor);

    private readonly Dictionary<(int, int), int> _trailOf = new();

    public static Vector4 ColorOf(Need need) => need switch
    {
        Need.Food => ColorOf(Good.Food), Need.Work => new(0.98f, 0.86f, 0.30f, 1), Need.Safety => new(0.90f, 0.24f, 0.18f, 1), Need.Fuel => ColorOf(Good.Fuel), Need.Respect => new(0.80f, 0.42f, 0.78f, 1), _ => ColorOf(Good.Wares),
    };

    /// <summary>The way from the middle of one county to the next, and whether it has to be read backwards.</summary>
    private (List<Vector3> Trail, bool Back) TrailBetween(Province from, Province to) =>
        from.Index < to.Index ? (_trails[_trailOf[(from.Index, to.Index)]], false) : (_trails[_trailOf[(to.Index, from.Index)]], true);

    private static Vector3 Along(List<Vector3> trail, bool back, float t)
    {
        var exact = Math.Clamp(back ? 1 - t : t, 0, 1) * (trail.Count - 1);
        var step = Math.Min((int)exact, trail.Count - 2);
        return Vector3.Lerp(trail[step], trail[step + 1], exact - step);
    }

    /// <summary>Where a group on the road is right now.</summary>
    public Vector3 Stand(Migrants m)
    {
        if (m.Route.Count == 0) return OnLand(m.Province.Center);
        var (trail, back) = TrailBetween(m.Province, m.Route[0]);
        return Along(trail, back, m.Progress);
    }

    /// <summary>People walking, with dots along the way still ahead of them.</summary>
    private void DrawMigrants(Migrants m, float scale)
    {
        if (m.Route.Count == 0) return;
        var color = ColorOf(m.Reason);
        var at = Stand(m);
        var (now, back) = TrailBetween(m.Province, m.Route[0]);
        var ahead = Along(now, back, Math.Min(1, m.Progress + 0.06f)) - Along(now, back, Math.Max(0, m.Progress - 0.06f));
        var size = scale * Math.Clamp(0.75f + m.Count / 500f, 0.8f, 1.7f);
        _meshes.Draw(_walkers, Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(MathF.Atan2(ahead.X, ahead.Z)) * Matrix4x4.CreateTranslation(at + new Vector3(0, 0.2f, 0)), color);
        var from = m.Province;
        var start = m.Progress + 0.12f;
        foreach (var next in m.Route)
        {
            var (trail, reverse) = TrailBetween(from, next);
            var gap = 4f * scale / trail.Count;
            for (; start < 1; start += gap) _meshes.Draw(_dot, Matrix4x4.CreateScale(0.45f * scale) * Matrix4x4.CreateTranslation(Along(trail, reverse, start) + new Vector3(0, 0.5f, 0)), color, unlit: 1f);
            start -= 1;
            from = next;
        }
    }

    /// <summary>Trucks on their way between county seats, one for every few goods a day.</summary>
    private void DrawTrade(float scale)
    {
        for (var i = 0; i < _trails.Length; i++)
        {
            var route = _campaign.TradeRoutes[i];
            var trail = _trails[i];
            foreach (var good in Enum.GetValues<Good>())
            {
                if (Traded is { } only && only != good) continue;
                var flow = route.FlowOf(good);
                if (MathF.Abs(flow) < 0.25f) continue;
                // Each kind keeps its own lane, and opposite directions keep to their own side of the road.
                var along = Vector3.Normalize((trail[^1] - trail[0]) with { Y = 0 }) * MathF.Sign(flow);
                var side = new Vector3(along.Z, 0, -along.X) * (0.8f + (Traded is null ? (int)good * 1.1f : 0)) * scale;
                var heading = MathF.Atan2(along.X, along.Z);
                var color = ColorOf(good);
                if (Traded is not null)
                    for (var k = 6; k < trail.Count - 6; k += 5) _meshes.Draw(_dot, Matrix4x4.CreateScale(0.5f * scale) * Matrix4x4.CreateTranslation(trail[k] + side + new Vector3(0, 0.5f, 0)), color, unlit: 1f);
                var trucks = 1 + (int)Math.Min(4, MathF.Abs(flow) / 3f);
                for (var n = 0; n < trucks; n++)
                {
                    var t = _campaign.Days / 1.6 + (double)n / trucks + i * 0.37 + (int)good * 0.23;
                    var at = (float)(t - Math.Floor(t));
                    if (flow < 0) at = 1 - at;
                    var exact = at * (trail.Count - 1);
                    var step = Math.Min((int)exact, trail.Count - 2);
                    var size = 1.1f * scale;
                    _meshes.Draw(_truck, Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateTranslation(Vector3.Lerp(trail[step], trail[step + 1], exact - step) + side + new Vector3(0, 0.3f, 0)), color);
                }
            }
            if (!route.Blocked || _campaign.OwnerOf(route.A) is null || _campaign.OwnerOf(route.B) is null) continue;
            for (var k = 3; k < trail.Count - 3; k += 4) _meshes.Draw(_dot, Matrix4x4.CreateScale(0.8f * scale) * Matrix4x4.CreateTranslation(trail[k] + new Vector3(0, 0.6f, 0)), WarColor, unlit: 1f);
        }
    }

    /// <summary>The road supplies take from the capital to each of the player's armies away from home.</summary>
    private void DrawSupply(float scale)
    {
        foreach (var army in _campaign.Armies)
        {
            if (army.Faction != _campaign.Player || _campaign.SupplyLine(army) is not { Count: > 1 } line) continue;
            for (var i = 1; i < line.Count; i++)
            {
                var (trail, _) = TrailBetween(line[i - 1], line[i]);
                for (var k = 0; k < trail.Count; k += 4) _meshes.Draw(_dot, Matrix4x4.CreateScale(0.55f * scale) * Matrix4x4.CreateTranslation(trail[k] + new Vector3(0, 0.55f, 0)), OwnColor, unlit: 1f);
            }
        }
    }

    private sealed record MarchTrail(Province From, Province[] Route, List<Vector3> Points);
    /// <summary>Laying a trail over the land is slow, so each army keeps its own until the route changes. Armies that are gone drop out by themselves.</summary>
    private readonly ConditionalWeakTable<Army, MarchTrail> _marches = new();

    /// <summary>From the middle of the province the army is leaving to where it is going.</summary>
    private List<Vector3> TrailOf(Army army)
    {
        if (_marches.TryGetValue(army, out var known) && known.From == army.Province && known.Route.SequenceEqual(army.Route)) return known.Points;
        var points = _lines.Drape(army.Route.Select(p => p.Center).Prepend(army.Province.Center).ToArray(), 1.6f);
        _marches.AddOrUpdate(army, new MarchTrail(army.Province, army.Route.ToArray(), points));
        return points;
    }

    private void DrawArmy(Army army, float scale)
    {
        var color = ColorOf(army.Faction);
        if (!army.IsFighting) _meshes.Draw(_banner, Matrix4x4.CreateScale(1.1f * scale) * Matrix4x4.CreateTranslation(Stand(army)), color);
        if (army.HasAircraft && !army.IsFighting)
        {
            // One of its aircraft keeps circling over it.
            var kind = Enum.GetValues<UnitKind>().First(k => army.Count(k) > 0 && Rules.Of(k).Flies);
            var turn = _time * (Rules.Of(kind).Circles ? 1.5f : 0.8f) + army.Id * 2;
            var (s, c) = MathF.SinCos(turn);
            var at = Stand(army) + new Vector3(s * 6.5f, 10.5f, c * 6.5f) * scale;
            UnitFigures.DrawAircraft(_meshes, _figures, _rotor, kind, Matrix4x4.CreateScale(0.62f * scale) * Matrix4x4.CreateRotationZ(-0.25f) * Matrix4x4.CreateRotationY(turn + MathF.PI / 2) * Matrix4x4.CreateTranslation(at), color, _time);
        }
        if (!army.IsMarching) return;

        // A dotted trail along what is left of the route, with an arrowhead at the end. The dots are counted
        // from the arrowhead, so they stay where they are while the army walks over them.
        var trail = TrailOf(army);
        var firstLeg = trail.FindIndex(v => v.X == army.Route[0].Center.X && v.Z == army.Route[0].Center.Y);
        var sinceDot = 0f;
        for (var i = trail.Count - 5; i > army.Progress * firstLeg + 3; i--)
        {
            sinceDot += Vector3.Distance(trail[i], trail[i + 1]);
            if (sinceDot < 3.4f * scale) continue;
            sinceDot = 0;
            _meshes.Draw(_dot, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(trail[i] + new Vector3(0, 0.6f, 0)), color, unlit: 1f);
        }
        var end = trail[^1];
        var back = trail[Math.Max(0, trail.Count - 4)];
        var heading = MathF.Atan2(end.X - back.X, end.Z - back.Z);
        _meshes.Draw(_arrow, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateTranslation(end + new Vector3(0, 0.8f, 0)), color, unlit: 1f);
    }
}
