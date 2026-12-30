using System.Reflection;

namespace Rose;

/// <summary>Which Rose Engine this is. The number is in <c>Directory.Build.props</c>; docs/versions.md says what it promises.</summary>
public static class EngineVersion
{
    private static readonly string Full = typeof(EngineVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>Such as <c>0.4.0</c>.</summary>
    public static string Number { get; } = Full.Split('+')[0];

    /// <summary>The number and the commit it was built from, such as <c>0.4.0 (1a2b3c4)</c>.</summary>
    public static string Text { get; } = Full.Split('+') is [var number, { Length: >= 7 } commit] ? $"{number} ({commit[..7]})" : Number;

    /// <summary>
    /// Compares two versions by their first two numbers: below 0 if <paramref name="a"/> is older. The third one is for repairs,
    /// which change nothing about projects. Empty is from before projects said so, and older than all.
    /// </summary>
    /// <param name="a">A version such as 0.4.0.</param>
    /// <param name="b">The version to compare it with.</param>
    public static int Compare(string a, string b)
    {
        static (int, int) Of(string version) => version.Split('.', '-', '+') is [var major, var minor, ..] && int.TryParse(major, out var x) && int.TryParse(minor, out var y) ? (x, y) : (-1, 0);
        return Of(a).CompareTo(Of(b));
    }
}
