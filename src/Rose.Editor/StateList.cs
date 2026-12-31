using System.Globalization;
using System.Numerics;
using Rose.Data;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>Writes down what a script remembers, a line for each thing, for reading.</summary>
internal sealed class StateList(Scene scene) : IDataVisitor
{
    public List<(string Name, string Value)> Lines { get; } = new();

    private void Add(string label, string value) => Lines.Add((label, value));
    private static string Number(IFormattable n) => n.ToString("0.###", CultureInfo.InvariantCulture);

    public void Field(string label, ref bool value) => Add(label, value ? "yes" : "no");
    public void Field(string label, ref int value) => Add(label, value.ToString(CultureInfo.InvariantCulture));
    public void Field(string label, ref long value) => Add(label, value.ToString(CultureInfo.InvariantCulture));
    public void Field(string label, ref float value) => Add(label, Number(value));
    public void Field(string label, ref double value) => Add(label, Number(value));
    public void Field(string label, ref Vector2 value) => Add(label, $"{Number(value.X)}, {Number(value.Y)}");
    public void Field(string label, ref Vector3 value) => Add(label, $"{Number(value.X)}, {Number(value.Y)}, {Number(value.Z)}");
    public void Field(string label, ref Vector4 value) => Add(label, $"{Number(value.X)}, {Number(value.Y)}, {Number(value.Z)}, {Number(value.W)}");
    public void Field(string label, ref AssetId value) => Add(label, value == default ? "(none)" : scene.Host.Data.NameOf(value) ?? value.ToString());
    public void Enum(string label, ref long value, DataEnum info) => Add(label, info.Format(value));
    public void Reference<T>(string label, ref T? value) where T : DataAsset => Add(label, value?.AssetName ?? "(none)");

    /// <summary>Objects and components are remembered by number: 12, or 12/0 for the first component of object 12.</summary>
    public void Field(string label, ref string value)
    {
        // Only looked at: what a script has left empty stays so.
        var text = value ?? "";
        var parts = text.Split('/');
        var known = parts.Length <= 2 && parts.All(p => int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) ? scene.ById(int.Parse(parts[0], CultureInfo.InvariantCulture)) : null;
        Add(label, known is null ? text.Length == 0 ? "(nothing)" : text : $"{text} ({known.Name})");
    }

    public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T>
    {
        var inner = new StateList(scene);
        T.VisitData(ref value, inner);
        foreach (var (name, text) in inner.Lines) Add($"{label}.{name}", text);
    }

    public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
    {
        var things = list ?? [];
        Add(label, things.Count == 1 ? "1 thing" : $"{things.Count} things");
        for (var i = 0; i < Math.Min(things.Count, 20); i++)
        {
            var copy = things[i];
            item(this, $"  {i}", ref copy);
        }
    }
}
