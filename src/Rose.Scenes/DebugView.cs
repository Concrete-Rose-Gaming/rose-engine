using System.Globalization;
using System.Numerics;

namespace Rose.Scenes;

/// <summary>
/// Lines, words and numbers a script shows over the game while it is played in the editor, to see what it is thinking.
/// A finished game shows none of it, and it then costs next to nothing, so the calls can stay in.
/// </summary>
/// <example>
/// <code>
/// Debug.Line(Object.WorldPosition, target);
/// Debug.Value("speed", velocity.Length());
/// </code>
/// </example>
public sealed class DebugView
{
    internal readonly record struct Line3(Vector3 From, Vector3 To, Vector4 Color, double Until, bool Fixed);
    internal readonly record struct Text3(Vector3 At, string Text, Vector4 Color, double Until, bool Fixed);

    private const int Most = 20000; // a script that shows more by mistake should not stop the editor
    private readonly Scene _scene;
    internal readonly List<Line3> Lines = new();
    internal readonly List<Text3> Texts = new();
    internal readonly SortedDictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase);
    private bool _fixed;

    internal DebugView(Scene scene) => _scene = scene;

    /// <summary>Whether anyone sees it: in the editor. Ask before working out something only to show it.</summary>
    public bool Shown => _scene.Host.ShowsDebug;

    private static readonly Vector4 Usual = new(1, 0.9f, 0.3f, 1);

    /// <summary>A line between two places, until the next update or for some <paramref name="seconds"/>.</summary>
    /// <param name="from">Where it begins.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="color">Null is the usual colour.</param>
    /// <param name="seconds">How long it stays. 0 is until the next update.</param>
    public void Line(Vector3 from, Vector3 to, Vector4? color = null, float seconds = 0)
    {
        if (Shown && Lines.Count < Most) Lines.Add(new(from, to, color ?? Usual, _scene.Seconds + seconds, _fixed));
    }

    /// <summary>The edges of a box around <paramref name="center"/>.</summary>
    /// <param name="center">Its middle.</param>
    /// <param name="size">Its width, height and depth.</param>
    /// <param name="color">Null is the usual colour.</param>
    /// <param name="seconds">How long it stays. 0 is until the next update.</param>
    public void Box(Vector3 center, Vector3 size, Vector4? color = null, float seconds = 0)
    {
        if (!Shown) return;
        for (var i = 0; i < 8; i++)
            for (var bit = 1; bit < 8; bit <<= 1)
                if ((i & bit) == 0 && (_scene.Is3D || (i < 4 && bit < 4))) Line(Corner(i), Corner(i | bit), color, seconds);

        Vector3 Corner(int i) => center + size * new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, _scene.Is3D ? ((i >> 2) & 1) - 0.5f : 0);
    }

    /// <summary>A circle around <paramref name="center"/>, lying on the ground in a 3D scene: how far something reaches or sees.</summary>
    /// <param name="center">Its middle.</param>
    /// <param name="radius">How far it is from there.</param>
    /// <param name="color">Null is the usual colour.</param>
    /// <param name="seconds">How long it stays. 0 is until the next update.</param>
    public void Circle(Vector3 center, float radius, Vector4? color = null, float seconds = 0)
    {
        if (!Shown) return;
        const int sides = 32;
        for (var i = 0; i < sides; i++) Line(At(i), At(i + 1), color, seconds);

        Vector3 At(int i)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
            return center + radius * (_scene.Is3D ? new Vector3(cos, 0, sin) : new Vector3(cos, sin, 0));
        }
    }

    /// <summary>Words at a place in the scene, until the next update or for some <paramref name="seconds"/>.</summary>
    /// <param name="at">The place.</param>
    /// <param name="text">What it says.</param>
    /// <param name="color">Null is the usual colour.</param>
    /// <param name="seconds">How long it stays. 0 is until the next update.</param>
    public void Text(Vector3 at, string text, Vector4? color = null, float seconds = 0)
    {
        if (Shown && Texts.Count < Most) Texts.Add(new(at, text ?? "", color ?? Usual, _scene.Seconds + seconds, _fixed));
    }

    /// <summary>A name and what it is now, in the corner of the picture. It stays there until it is given anew.</summary>
    /// <param name="name">What to call it.</param>
    /// <param name="value">What it is now.</param>
    public void Value<T>(string name, T value)
    {
        if (!Shown || Values.Count >= 100 && !Values.ContainsKey(name)) return;
        Values[name] = value switch
        {
            null => "none",
            float or double => ((IFormattable)value).ToString("0.###", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }

    /// <summary>
    /// A new round of updates, or of fixed steps, begins: what the last one showed is over. The two are kept apart, because
    /// not every drawn frame has a step.
    /// </summary>
    internal void Begin(bool fixedStep)
    {
        _fixed = fixedStep;
        if (Lines.Count > 0) Lines.RemoveAll(l => l.Fixed == fixedStep && l.Until <= _scene.Seconds);
        if (Texts.Count > 0) Texts.RemoveAll(t => t.Fixed == fixedStep && t.Until <= _scene.Seconds);
    }
}
