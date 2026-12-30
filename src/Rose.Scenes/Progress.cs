using System.Globalization;
using System.Text.Json;

namespace Rose.Scenes;

/// <summary>
/// What a game remembers from one scene to the next: numbers, text, and yes or no, each under a name. It is part of every
/// saved game, and empty when the game starts.
/// </summary>
/// <example><code>Scene.Progress.Set("gold", Scene.Progress.Get("gold", 0) + 5);</code></example>
public sealed class Progress
{
    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

    /// <summary>The names of everything that is remembered.</summary>
    public IReadOnlyCollection<string> Names => _values.Keys;
    /// <summary>Whether something is remembered under this name.</summary>
    /// <param name="name">The name.</param>
    public bool Has(string name) => _values.ContainsKey(name);
    /// <summary>No longer remember something.</summary>
    /// <param name="name">The name. One that is not there is no error.</param>
    public void Forget(string name) => _values.Remove(name);
    /// <summary>Forget everything.</summary>
    public void Clear() => _values.Clear();

    /// <summary>Remember a number.</summary>
    /// <param name="name">What to call it. What it was before is replaced.</param>
    /// <param name="value">The number.</param>
    public void Set(string name, double value) => _values[name] = value;
    /// <summary>Remember a yes or no.</summary>
    /// <param name="name">What to call it. What it was before is replaced.</param>
    /// <param name="value">Yes or no.</param>
    public void Set(string name, bool value) => _values[name] = value;
    /// <summary>Remember a text.</summary>
    /// <param name="name">What to call it. What it was before is replaced.</param>
    /// <param name="value">The text.</param>
    public void Set(string name, string value) => _values[name] = value ?? "";

    /// <param name="otherwise">What it is while nothing, or something of another kind, was set.</param>
    /// <summary>A whole number that was remembered.</summary>
    /// <param name="name">What it is called.</param>
    public int Get(string name, int otherwise) => _values.GetValueOrDefault(name) is double d && Math.Abs(d) <= int.MaxValue ? (int)Math.Round(d) : otherwise;
    /// <inheritdoc cref="Get(string, int)"/>
    public float Get(string name, float otherwise) => _values.GetValueOrDefault(name) is double d ? (float)d : otherwise;
    /// <inheritdoc cref="Get(string, int)"/>
    public double Get(string name, double otherwise) => _values.GetValueOrDefault(name) is double d ? d : otherwise;
    /// <inheritdoc cref="Get(string, int)"/>
    public bool Get(string name, bool otherwise) => _values.GetValueOrDefault(name) is bool b ? b : otherwise;
    /// <inheritdoc cref="Get(string, int)"/>
    public string Get(string name, string otherwise) => _values.GetValueOrDefault(name) as string ?? otherwise;

    internal void Replace(Progress other)
    {
        _values.Clear();
        foreach (var (name, value) in other._values) _values[name] = value;
    }

    internal void Write(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        foreach (var (name, value) in _values.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            if (value is bool b) w.WriteBoolean(name, b);
            else if (value is string s) w.WriteString(name, s);
            else if (value is double d && double.IsFinite(d)) w.WriteNumber(name, d);
            else w.WriteString(name, ((double)value).ToString(CultureInfo.InvariantCulture)); // not a number any more, in either sense
        }
        w.WriteEndObject();
    }

    internal static Progress Read(JsonElement e)
    {
        var progress = new Progress();
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) progress.Set(p.Name, p.Value.GetBoolean());
            else if (p.Value.ValueKind == JsonValueKind.Number) progress.Set(p.Name, p.Value.GetDouble());
            else if (p.Value.ValueKind == JsonValueKind.String) progress.Set(p.Name, p.Value.GetString()!);
        }
        return progress;
    }
}
