using System.Numerics;

namespace CaravanWars.Sim;

/// <summary>How large a battlefield is, and everything that grows with it.</summary>
/// <param name="Half">From the middle to the edges, in field metres.</param>
/// <param name="StartGap">From the middle to each side's front row.</param>
/// <param name="ColumnGap">Between two places next to each other in a row.</param>
/// <param name="MostPlaced">Squads each side may set up; the others wait in reserve.</param>
/// <param name="Pace">How much longer everything takes than on the normal field, since the ways are longer.</param>
/// <param name="TownMiddle">Middle of a town here: towards the defender, so that the attacker comes in from outside.</param>
/// <param name="Front">No houses beyond this line, however small the town: the attackers line up there.</param>
/// <param name="Draw">Kilometres on the map for each metre: battles are drawn large enough to see.</param>
public sealed record FieldSize(Vector2 Half, float StartGap, float ColumnGap, int MostPlaced, float Pace, Vector2 TownMiddle, float Front, float Draw)
{
    public static readonly FieldSize Normal = new(new(600, 400), 215, 110, 8, 1, new(0, -110), 190, 0.047f);
    /// <summary>The whole downtown of a capital. Drawn smaller, or it would cover the counties around it.</summary>
    public static readonly FieldSize Capital = new(new(1200, 800), 470, 200, 16, 2, new(0, -200), 420, 0.033f);

    public static FieldSize Of(TownSize size) => size == TownSize.City ? Capital : Normal;

    /// <summary>How much smaller than on the normal field everything is drawn.</summary>
    public float Shrink => Draw / Normal.Draw;
}
