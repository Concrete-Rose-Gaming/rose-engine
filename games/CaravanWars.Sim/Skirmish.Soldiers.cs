using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>Where someone is walking: the corners still ahead, and how long ago they were worked out.</summary>
internal sealed class Route
{
    public List<Vector2>? Way;
    public Vector2 To;
    public float Age;
}

/// <summary>One soldier on foot, or one vehicle with its crew. Finds its own way, keeps its distance, and needs to see what it shoots at.</summary>
public sealed class Soldier
{
    internal Soldier(int id, Squad squad) => (Id, Squad) = (id, squad);

    public int Id { get; }
    public Squad Squad { get; }
    public Vector2 Position { get; internal set; }
    /// <summary>Radians clockwise from +y.</summary>
    public float Facing { get; internal set; }
    public bool IsMoving { get; internal set; }
    public bool IsDead { get; internal set; }
    /// <summary>Who it is shooting at.</summary>
    public Soldier? Aim { get; internal set; }
    /// <summary>In the houses of the block its squad holds.</summary>
    public bool IsIndoors { get; internal set; }
    internal readonly Route Route = new();
    internal Vector2? Post;
    internal int AimedAt;
}

/// <summary>
/// The people in the squads. A squad decides where to go and whom to fight; each soldier then walks there by
/// itself, round houses and round the others, and only those who can see the enemy shoot.
/// </summary>
public sealed partial class Skirmish
{
    /// <summary>Metres around a soldier and around a vehicle that nobody else can stand in. They are drawn larger than life.</summary>
    public const float SoldierRoom = 2.6f, VehicleRoom = 9f;
    /// <summary>Ways worked out per step: more wait a moment, as they would in a crowd.</summary>
    private const int MostSearches = 10;
    private int _nextSoldier, _searches;

    private static float RoomOf(Soldier m) => m.Squad.IsVehicle ? VehicleRoom : SoldierRoom;
    private static Vector2 Spin(Vector2 v, float turn)
    {
        var (s, c) = MathF.SinCos(turn);
        return new Vector2(v.X * c + v.Y * s, v.Y * c - v.X * s);
    }

    /// <summary>As many living soldiers as the squad has men.</summary>
    private void Count(Squad s)
    {
        var want = Math.Max(0, (int)MathF.Ceiling(s.Men / Rules.Of(s.Kind).Crew - 0.02f));
        while (s.Living.Count() < want) s.People.Add(new Soldier(_nextSoldier++, s) { Position = s.Position, Facing = s.Facing });
        for (var over = s.Living.Count() - want; over > 0; over--)
        {
            // Those who are being shot at fall first.
            var hit = s.Living.OrderByDescending(m => m.AimedAt).ThenBy(m => m.Id).First();
            (hit.IsDead, hit.IsMoving, hit.Aim) = (true, false, null);
        }
    }

    /// <summary>Everyone straight into their place: before the battle, and when a squad comes onto the field.</summary>
    internal void FormUp(Squad s, bool keep = false)
    {
        var all = s.Living.ToArray();
        for (var i = 0; i < all.Length; i++)
        {
            if (!keep) all[i].Post = null;
            (all[i].Position, all[i].Facing, all[i].Route.Way) = (PlaceOf(s, i, all.Length), s.Facing, null);
            if (s.Block >= 0) all[i].IsIndoors = true;
        }
    }

    /// <summary>Where the i-th of a squad belongs: in line in the open, in a column in the streets.</summary>
    private Vector2 PlaceOf(Squad s, int i, int count)
    {
        if (s.Block >= 0 && s.Living.ElementAt(i).Post is { } post) return post;
        var street = InCity(s.Position);
        var files = s.Flies ? count : s.IsVehicle ? street ? 1 : Math.Min(count, 4) : street ? 3 : Math.Clamp((count + 1) / 2, 1, 12);
        var ranks = (count + files - 1) / files;
        var (wide, deep) = s.Flies ? (46f, 40f) : s.IsVehicle ? (24f, 30f) : (7.5f, 8.5f);
        var off = new Vector2((i % files - (files - 1) / 2f) * wide, ((ranks - 1) / 2f - i / files) * deep);
        // Nobody dresses ranks under fire.
        if (!s.IsVehicle) off += new Vector2(i * 7 % 5 - 2, i * 11 % 5 - 2) * 0.7f;
        var at = s.Position + Spin(off, s.Facing);
        return IsCity && !s.Flies && (_cells[CellAt(at)] & Curb) != 0 ? OutOfWalls(at, RoomOf(s.People[0]) + 1) : at;
    }

    /// <summary>Who takes which window of a block: the side that faces the enemy first.</summary>
    private void TakePosts(Squad s)
    {
        var block = Blocks[s.Block];
        var ahead = s.Target is { } foe ? Vector2.Normalize(foe.Position - block.Center) : Spin(Vector2.UnitY, s.Facing);
        var front = s.Position + ahead * MathF.Sqrt(block.Area) * 0.45f;
        var taken = _squads.Where(o => o != s && o.Block == s.Block && o.IsOnField).SelectMany(o => o.Living).Where(m => m.Post is not null).Select(m => m.Post!.Value).ToHashSet();
        var all = s.Living.ToArray();
        var free = block.Posts.Where(p => !taken.Contains(p)).OrderBy(p => Vector2.DistanceSquared(p, front)).Take(all.Length).ToList();
        foreach (var m in all)
        {
            if (free.Count == 0) { m.Post = s.Position; continue; }
            var mine = free.MinBy(p => Vector2.DistanceSquared(p, m.Position));
            free.Remove(mine);
            m.Post = mine;
        }
        (s.PostsFor, s.PostAge) = (ahead, 0);
    }

    /// <summary>Everyone takes a step.</summary>
    private void MoveSoldiers(float seconds)
    {
        _searches = 0;
        foreach (var s in _squads)
        {
            if (!s.IsOnField) continue;
            s.PostAge += seconds;
            if (s.Block >= 0 && (s.Living.Any(m => m.Post is null) || (s.PostAge > 6 && s.Target is { } foe && Vector2.Dot(Vector2.Normalize(foe.Position - Blocks[s.Block].Center), s.PostsFor) < 0.5f))) TakePosts(s);
            var all = s.Living.ToArray();
            var lag = 0f;
            for (var i = 0; i < all.Length; i++)
            {
                if (s.Block < 0) all[i].Post = null;
                var place = PlaceOf(s, i, all.Length);
                lag += Vector2.Distance(all[i].Position, place);
                Walk(all[i], place, seconds);
            }
            s.Lag = lag / Math.Max(1, all.Length);
        }
        Crowd();
    }

    private void Walk(Soldier m, Vector2 place, float seconds)
    {
        var s = m.Squad;
        m.Route.Age += seconds;
        var inside = IsCity && !s.Flies && (_cells[CellAt(m.Position)] & Wall) != 0 ? BlockAt(m.Position) : -1;
        m.IsIndoors = inside >= 0 && inside == s.Block;
        var left = Vector2.Distance(m.Position, place);
        if (left < (s.IsVehicle ? 4f : 1.5f))
        {
            m.IsMoving = false;
            Face(m, m.Aim is { } foe ? Bearing(m.Position, foe.Position) : s.Facing, seconds);
            return;
        }
        var to = place;
        if (IsCity && !s.Flies)
        {
            if (inside >= 0 && inside != s.Block) to = OutOfWalls(m.Position, 8); // out by the nearest door
            else if (inside < 0 && !(s.Block >= 0 && Vector2.Distance(Blocks[s.Block].Edge(m.Position), m.Position) < 18)) to = Follow(m.Route, m.Position, place, ref _searches) ?? m.Position;
        }
        var way = to - m.Position;
        var distance = way.Length();
        m.IsMoving = distance > 0.5f;
        if (!m.IsMoving) return;
        // Whoever is behind hurries.
        var speed = SpeedHere(s, m.Position) * (left > 14 ? 1.3f : left < 5 && !s.IsMoving ? 0.6f : 1.05f) * HasteOf(s);
        var bearing = MathF.Atan2(way.X, way.Y);
        if (s.IsVehicle)
        {
            // Wheels: they steer, and cannot step sideways.
            Face(m, bearing, seconds);
            var off = MathF.Abs(MathF.IEEERemainder(bearing - m.Facing, MathF.Tau));
            m.Position += Spin(Vector2.UnitY, m.Facing) * Math.Min(distance, speed * seconds) * Math.Max(Rules.Of(s.Kind).Circles ? 0.7f : 0.12f, MathF.Cos(Math.Min(off, 1.5f)));
            return;
        }
        Face(m, bearing, seconds * 3);
        m.Position += way / distance * Math.Min(distance, speed * seconds);
    }

    private static float Bearing(Vector2 from, Vector2 to) => MathF.Atan2(to.X - from.X, to.Y - from.Y);

    private static void Face(Soldier m, float to, float seconds)
    {
        var most = (m.Squad.IsVehicle ? 2.4f : 3f) * seconds;
        m.Facing = MathF.IEEERemainder(m.Facing + Math.Clamp(MathF.IEEERemainder(to - m.Facing, MathF.Tau), -most, most), MathF.Tau);
    }

    // --- Bumping into each other. Neighbours are found through a coarse grid.

    private const float Pen = 2 * VehicleRoom;
    private int[] _first = [];
    private int PensWide => (int)((2 * Half.X + 60) / Pen) + 1;
    private int PensDeep => (int)((2 * Half.Y + 60) / Pen) + 1;
    private readonly List<Soldier> _crowd = new();
    private readonly List<int> _next = new();

    private (int X, int Y) PenAt(Vector2 p) => (Math.Clamp((int)((p.X + Half.X + 30) / Pen), 0, PensWide - 1), Math.Clamp((int)((p.Y + Half.Y + 30) / Pen), 0, PensDeep - 1));

    private void Crowd()
    {
        _crowd.Clear();
        _next.Clear();
        var (across, deep) = (PensWide, PensDeep);
        if (_first.Length != across * deep) _first = new int[across * deep];
        Array.Fill(_first, -1);
        foreach (var s in _squads) if (s.IsOnField && !s.Flies) foreach (var m in s.People) if (!m.IsDead) _crowd.Add(m);
        for (var i = 0; i < _crowd.Count; i++)
        {
            var (x, y) = PenAt(_crowd[i].Position);
            _next.Add(_first[x + y * across]);
            _first[x + y * across] = i;
        }
        for (var i = 0; i < _crowd.Count; i++)
        {
            var m = _crowd[i];
            var (x, y) = PenAt(m.Position);
            for (var v = Math.Max(0, y - 1); v <= Math.Min(deep - 1, y + 1); v++)
                for (var u = Math.Max(0, x - 1); u <= Math.Min(across - 1, x + 1); u++)
                    for (var k = _first[u + v * across]; k >= 0; k = _next[k])
                        if (k > i) Bump(m, _crowd[k]);
        }
        foreach (var m in _crowd)
        {
            if (!IsCity || m.Squad.Block >= 0 || (_cells[CellAt(m.Position)] & Curb) == 0) continue;
            // Inside a block they are on their way out; at its walls they stay outside.
            if (BlockAt(m.Position) < 0) m.Position = OutOfWalls(m.Position, m.Squad.IsVehicle ? 5.5f : 1.5f);
        }
    }

    private static void Bump(Soldier a, Soldier b)
    {
        var room = RoomOf(a) + RoomOf(b);
        var apart = a.Position - b.Position;
        var d = apart.Length();
        if (d >= room) return;
        // People make way for vehicles, and whoever walks gives way to whoever stands.
        var (heavy, light) = (a.Squad.IsVehicle ? 12f : a.IsMoving ? 1f : 1.6f, b.Squad.IsVehicle ? 12f : b.IsMoving ? 1f : 1.6f);
        var push = (d < 0.01f ? Spin(Vector2.UnitY, a.Id) : apart / d) * (room - d) * 0.7f / (heavy + light);
        a.Position += push * light;
        b.Position -= push * heavy;
    }

    // --- Shooting.

    private bool Sees(Soldier a, Soldier b) => a.Squad.Flies || b.Squad.Flies || Sees(a.Position, b.Position, a.IsIndoors ? a.Squad.Block : -1, b.IsIndoors ? b.Squad.Block : -1);

    /// <summary>Everyone looks for someone in the other squad to shoot at.</summary>
    /// <returns>The share of the squad that has found one.</returns>
    private float TakeAim(Squad s, Squad at, float range)
    {
        var (firing, all) = (0, 0);
        foreach (var m in s.People)
        {
            if (m.IsDead) continue;
            all++;
            // A fresh look now and then, not all at once.
            if (m.Aim is null || m.Aim.IsDead || m.Aim.Squad != at || (m.Id + _steps) % 5 == 0)
            {
                Soldier? best = null;
                var least = range + 12;
                foreach (var e in at.People)
                {
                    if (e.IsDead) continue;
                    var d = Vector2.Distance(m.Position, e.Position) + e.AimedAt * 4; // spread the fire
                    if (d < least) (best, least) = (e, d);
                }
                m.Aim = best is not null && Sees(m, best) ? best : null;
            }
            if (m.Aim is null) continue;
            m.Aim.AimedAt++;
            firing++;
        }
        return all == 0 ? 0 : firing / (float)all;
    }
}
