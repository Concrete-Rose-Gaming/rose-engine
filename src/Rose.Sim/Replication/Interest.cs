using System.Numerics;
using System.Runtime.InteropServices;

namespace Rose.Sim;

/// <summary>How much of a zone each player is sent. Distances are in the world's own units.</summary>
public sealed record SightOptions
{
    /// <summary>Everything this near is kept up to date every tick. Make it reach a little past the edges of the screen.</summary>
    public required float Near { get; init; }
    /// <summary>Nothing further away than this is sent at all.</summary>
    public required float Far { get; init; }
    /// <summary>Between <see cref="Near"/> and <see cref="Far"/> things are brought up to date only once in this many ticks, each on its turn.</summary>
    public int FarEvery { get; init; } = 4;
    /// <summary>At most this many things, the nearest first, so that a crowd in one place can't drown a connection.</summary>
    public int Most { get; init; } = 300;
}

/// <summary>Where something is, or false if it is in no place: then everybody is told about it, wherever they are.</summary>
public delegate bool PlaceOf(Entity entity, out Vector3 place);

/// <summary>
/// Which entities are near which: what a server sends each player is chosen with it. Keeps things light for a full zone, and
/// honest too, because what a client never gets it can't show to a cheat. Call <see cref="Update"/> once a tick, when
/// everything has moved.
/// </summary>
public sealed class InterestGrid
{
    /// <summary>Something that was in sight stays there until it is this much further away, so it doesn't come and go at the edge.</summary>
    private const float Hold = 0.9f;

    private readonly struct Thing(uint id, Entity entity, Vector3 place)
    {
        public readonly uint Id = id;
        public readonly Entity Entity = entity;
        public readonly Vector3 Place = place;
    }

    /// <param name="AsBefore">Send what was sent last time: its turn to be brought up to date has not come.</param>
    internal readonly record struct Seen(uint Id, Entity Entity, bool AsBefore);

    private readonly SightOptions _options;
    private readonly PlaceOf _placeOf;
    private readonly Dictionary<(int, int, int), List<Thing>> _cells = new();
    private readonly List<Thing> _everywhere = new();
    private readonly Dictionary<uint, List<Entity>> _owned = new();

    /// <summary>One viewer's working lists, so that several can choose at once.</summary>
    internal sealed class Scratch
    {
        public readonly List<Seen> Result = new();
        public readonly List<(float Distance, Seen Thing)> Near = new();
    }

    public InterestGrid(SightOptions options, PlaceOf placeOf)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(placeOf);
        if (!(options.Near > 0) || !(options.Far >= options.Near) || !float.IsFinite(options.Far)) throw new ArgumentException("Near must be more than 0, and Far at least as much", nameof(options));
        if (options.FarEvery < 1 || options.Most < 1) throw new ArgumentException("FarEvery and Most must be at least 1", nameof(options));
        _options = options;
        _placeOf = placeOf;
    }

    public void Update(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        // Cells stay for the next tick, since most are used again; empty ones go now and then, or a long journey would leave a trail.
        var empty = 0;
        foreach (var cell in _cells.Values)
        {
            if (cell.Count == 0) empty++;
            cell.Clear();
        }
        if (empty > 1000) _cells.Clear();
        _everywhere.Clear();
        foreach (var list in _owned.Values) list.Clear();

        var ids = world.NetIdValues;
        var entities = world.NetEntities;
        for (var i = 0; i < ids.Length; i++)
        {
            if (world.TryGet(entities[i], out NetOwner owner) && owner.ClientId != 0) ListOf(_owned, owner.ClientId).Add(entities[i]);
            if (_placeOf(entities[i], out var place) && float.IsFinite(place.LengthSquared())) ListOf(_cells, CellOf(place)).Add(new Thing(ids[i].Value, entities[i], place));
            else _everywhere.Add(new Thing(ids[i].Value, entities[i], default));
        }
    }

    /// <summary>What a player standing at <paramref name="eye"/> is sent, in the order of their ids.</summary>
    /// <param name="before">What they were sent last, or null.</param>
    internal void Choose(World world, uint viewer, Vector3? eye, Snapshot? before, uint tick, Scratch scratch)
    {
        var (result, near) = (scratch.Result, scratch.Near);
        result.Clear();
        foreach (var thing in _everywhere) result.Add(new Seen(thing.Id, thing.Entity, false));
        var mine = _owned.GetValueOrDefault(viewer);
        if (mine is not null)
            foreach (var e in mine)
                if (_placeOf(e, out var p) && float.IsFinite(p.LengthSquared())) result.Add(new Seen(world.GetNetId(e).Value, e, false));
        if (eye is { } from)
        {
            near.Clear();
            var (x, y, z) = CellOf(from);
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (_cells.TryGetValue((x + dx, y + dy, z + dz), out var cell)) Look(cell, from, mine, before, tick, near);
            if (near.Count > _options.Most)
            {
                near.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
                near.RemoveRange(_options.Most, near.Count - _options.Most);
            }
            foreach (var (_, thing) in near) result.Add(thing);
        }
        result.Sort(static (a, b) => a.Id.CompareTo(b.Id));
    }

    private void Look(List<Thing> cell, Vector3 from, List<Entity>? mine, Snapshot? before, uint tick, List<(float Distance, Seen Thing)> near)
    {
        // Held things may be a little further away than Far, by less than a cell: cells are made that big.
        var reach = _options.Far / Hold;
        foreach (ref readonly var thing in CollectionsMarshal.AsSpan(cell))
        {
            var distance = Vector3.Distance(from, thing.Place);
            if (distance > reach) continue;
            var wasSeen = before is not null && before.IndexOf(new NetId(thing.Id)) >= 0;
            if (wasSeen) distance *= Hold;
            if (distance > _options.Far || (mine is not null && mine.Contains(thing.Entity))) continue;
            var asBefore = wasSeen && distance > _options.Near && (tick + thing.Id) % (uint)_options.FarEvery != 0;
            near.Add((distance, new Seen(thing.Id, thing.Entity, asBefore)));
        }
    }

    private float CellSize => _options.Far / Hold;

    private (int, int, int) CellOf(Vector3 p) => (Cell(p.X), Cell(p.Y), Cell(p.Z));

    private int Cell(float v) => (int)Math.Clamp(MathF.Floor(v / CellSize), -1e9f, 1e9f);

    private static List<T> ListOf<TKey, T>(Dictionary<TKey, List<T>> lists, TKey key) where TKey : notnull
    {
        ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(lists, key, out _);
        return list ??= new List<T>();
    }

    /// <summary>Where the player is who is to be sent something.</summary>
    internal bool TryGetPlace(World world, Entity entity, out Vector3 place)
    {
        place = default;
        return world.IsAlive(entity) && _placeOf(entity, out place) && float.IsFinite(place.LengthSquared());
    }
}
