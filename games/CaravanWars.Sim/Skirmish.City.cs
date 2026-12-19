using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>A building on the field, as a rectangle in metres.</summary>
public readonly record struct Building(Vector2 Min, Vector2 Max)
{
    public Vector2 Center => (Min + Max) / 2;
    public Vector2 Size => Max - Min;

    /// <summary>Does the straight line from a to b pass through?</summary>
    public bool Blocks(Vector2 a, Vector2 b)
    {
        float from = 0, to = 1;
        var d = b - a;
        return Clip(a.X, d.X, Min.X, Max.X, ref from, ref to) && Clip(a.Y, d.Y, Min.Y, Max.Y, ref from, ref to);

        static bool Clip(float at, float way, float min, float max, ref float from, ref float to)
        {
            if (MathF.Abs(way) < 0.0001f) return at > min && at < max;
            var (near, far) = ((min - at) / way, (max - at) / way);
            if (near > far) (near, far) = (far, near);
            (from, to) = (Math.Max(from, near), Math.Min(to, far));
            return from < to;
        }
    }
}

/// <summary>
/// Fighting in a city. Streets run between the lines at every column of the grid, with a few cross streets,
/// and the side that defends starts among the houses. Squads keep to the streets and cannot shoot through
/// buildings, so a fight for a city is many small fights, street by street.
/// </summary>
public sealed partial class Skirmish
{
    private const float StreetGap = 110, StreetHalf = 33, CrossHalf = 24, CityHalf = 3.5f * StreetGap;
    private static readonly float[] CrossStreets = [112, 0, -125, -249, -388];

    /// <summary>Empty when the battle is not for a city.</summary>
    public IReadOnlyList<Building> Buildings { get; private set; } = [];
    public bool IsCity { get; private set; }
    /// <summary>The built-up part of the field.</summary>
    public static (Vector2 Min, Vector2 Max) CityBounds => (new(-CityHalf, CrossStreets[^1]), new(CityHalf, CrossStreets[0]));

    internal Skirmish WithCity()
    {
        IsCity = true;
        var all = new List<Building>();
        for (var column = -4; column <= 3; column++)
            for (var row = 1; row < CrossStreets.Length; row++)
            {
                var (left, right) = (column * StreetGap + StreetHalf, (column + 1) * StreetGap - StreetHalf);
                // The outermost rows face open country.
                if (column == -4) left = right - 40;
                if (column == 3) right = left + 40;
                var (bottom, top) = (CrossStreets[row] + CrossHalf, CrossStreets[row - 1] - CrossHalf);
                var middle = (bottom + top) / 2;
                foreach (var (from, to) in new[] { (bottom, middle - 2), (middle + 2, top) })
                {
                    var b = new Building(new(left, from), new(right, to));
                    // Interstates and rivers were there first.
                    if (Near(Roads, b.Center, 40) || Near(Rivers, b.Center, 44)) continue;
                    all.Add(b);
                }
            }
        Buildings = all;
        return this;
    }

    public bool InCity(Vector2 p) => IsCity && MathF.Abs(p.X) < CityHalf && p.Y < CrossStreets[0] && p.Y > CrossStreets[^1];

    /// <summary>Can someone at a see b, with no building between?</summary>
    public bool Sees(Vector2 a, Vector2 b)
    {
        foreach (var house in Buildings) if (house.Blocks(a, b)) return false;
        return true;
    }

    private static float StreetNear(float x) => Math.Clamp(MathF.Round(x / StreetGap), -3, 3) * StreetGap;
    private static float CrossNear(float y) => CrossStreets.MinBy(c => MathF.Abs(c - y));

    /// <summary>Where to walk next to get to a place by the streets.</summary>
    private Vector2 ByStreet(Vector2 start, Vector2 to)
    {
        if (!IsCity) return to;
        var (here, there) = (InCity(start), InCity(to));
        if (!here && !there && Sees(start, to)) return to;
        // Places inside the blocks are reached start the street beside them.
        if (there && MathF.Abs(to.Y - CrossNear(to.Y)) > CrossHalf - 4) to.X = StreetNear(to.X);
        if (!here)
        {
            // Come in by the mouth of a street.
            if (start.Y >= CrossStreets[0] || start.Y <= CrossStreets[^1])
            {
                var street = StreetNear(there ? to.X : start.X);
                return MathF.Abs(start.X - street) > 12 ? new Vector2(street, start.Y) : to with { X = street };
            }
            var side = CrossNear(Math.Clamp(to.Y, CrossStreets[^1] + 10, CrossStreets[0] - 10));
            return MathF.Abs(start.Y - side) > 10 ? start with { Y = side } : to with { Y = side };
        }
        if (MathF.Abs(to.X - start.X) < 14) return to;
        // Along this street to a crossing, over, and on.
        var cross = CrossStreets.MinBy(c => MathF.Abs(c - start.Y) + MathF.Abs(c - to.Y));
        return MathF.Abs(start.Y - cross) > 10 ? new Vector2(StreetNear(start.X), cross) : new Vector2(to.X, cross);
    }

    /// <summary>Keep squads that were pushed aside out of the walls.</summary>
    private Vector2 OutOfWalls(Vector2 p)
    {
        foreach (var b in Buildings)
        {
            const float room = 20;
            if (p.X <= b.Min.X - room || p.X >= b.Max.X + room || p.Y <= b.Min.Y - room || p.Y >= b.Max.Y + room) continue;
            float left = p.X - (b.Min.X - room), right = b.Max.X + room - p.X, down = p.Y - (b.Min.Y - room), up = b.Max.Y + room - p.Y;
            var least = Math.Min(Math.Min(left, right), Math.Min(down, up));
            if (least == left) p.X -= left;
            else if (least == right) p.X += right;
            else if (least == down) p.Y -= down;
            else p.Y += up;
        }
        return p;
    }
}
