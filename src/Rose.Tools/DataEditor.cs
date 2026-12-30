using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Rose.Data;

namespace Rose.Tools;

/// <summary>
/// Draws a data asset field by field and writes every edit straight into it: the game, which holds the same object,
/// sees the change on its next frame. Lists can grow and shrink, references pick from the assets of the right type.
/// </summary>
public sealed unsafe class DataEditor(DataStore store, Action<DataAsset> open) : IDataVisitor
{
    /// <summary>Set when any field changed during the last visit.</summary>
    public bool Changed { get; set; }
    /// <summary>The name of a list that is not shown, because it is drawn in a better way.</summary>
    public string? LeaveOut { get; set; }

    /// <summary>For a text that must be one of some names, such as a model's animations: the names, by the field's own name. Null for free text.</summary>
    public Func<string, IEnumerable<string>?>? Choices { get; set; }

    private DataHint? _hint;
    private string _search = "";

    private bool Mark(bool changed)
    {
        if (changed) Changed = true;
        return changed;
    }

    /// <summary>The tip for the field just drawn, and forget the hint.</summary>
    private void After()
    {
        if (_hint is { Tip: { } tip }) ImGui.SetItemTooltip(tip);
        _hint = null;
    }

    public void Hint(in DataHint hint) => _hint = hint;

    public void Field(string label, ref bool value)
    {
        Mark(ImGui.Checkbox(label, ref value));
        After();
    }

    public void Field(string label, ref int value)
    {
        if (_hint is { HasRange: true } h) Mark(ImGui.SliderInt(label, ref value, (int)h.Min, (int)h.Max));
        else Mark(ImGui.DragInt(label, ref value, 0.25f));
        After();
    }

    public void Field(string label, ref long value)
    {
        var copy = value;
        if (Mark(ImGui.DragScalar(label, ImGuiDataType.S64, &copy, 0.25f))) value = copy;
        After();
    }

    public void Field(string label, ref float value)
    {
        if (_hint is { HasRange: true } h) Mark(ImGui.SliderFloat(label, ref value, h.Min, h.Max));
        else Mark(ImGui.DragFloat(label, ref value, Speed(value)));
        After();
    }

    public void Field(string label, ref double value)
    {
        var copy = value;
        if (_hint is { HasRange: true } h)
        {
            double min = h.Min, max = h.Max;
            if (Mark(ImGui.SliderScalar(label, ImGuiDataType.Double, &copy, &min, &max))) value = copy;
        }
        else if (Mark(ImGui.DragScalar(label, ImGuiDataType.Double, &copy, Speed((float)value)))) value = copy;
        After();
    }

    // Big numbers move faster under the mouse than small ones.
    private static float Speed(float value) => Math.Clamp(MathF.Abs(value) * 0.01f, 0.01f, 10f);

    public void Field(string label, ref string value)
    {
        value ??= "";
        if (Choices?.Invoke(label) is { } names)
        {
            // A name that is not there stays to be seen, for it says what is wrong.
            if (ImGui.BeginCombo(label, value.Length == 0 ? "(none)" : value))
            {
                foreach (var name in names.Prepend(""))
                    if (ImGui.Selectable(name.Length == 0 ? "(none)" : name, name == value) && name != value) (value, Changed) = (name, true);
                ImGui.EndCombo();
            }
            After();
            return;
        }
        var room = (nuint)Math.Max(1024, System.Text.Encoding.UTF8.GetByteCount(value) + 1024);
        if (_hint is { Lines: true }) Mark(ImGui.InputTextMultiline(label, ref value, room, new Vector2(0, ImGui.GetTextLineHeight() * 3.6f)));
        else Mark(ImGui.InputText(label, ref value, room));
        After();
    }

    public void Field(string label, ref Vector2 value)
    {
        Mark(ImGui.DragFloat2(label, ref value, 0.1f));
        After();
    }

    public void Field(string label, ref Vector3 value)
    {
        if (_hint is { Color: true }) Mark(ImGui.ColorEdit3(label, ref value, ImGuiColorEditFlags.Float));
        else Mark(ImGui.DragFloat3(label, ref value, 0.1f));
        After();
    }

    public void Field(string label, ref Vector4 value)
    {
        // Four numbers are a colour often enough to offer the picker; the numbers stay editable. A colour has no range.
        if (_hint is { HasRange: true } h) Mark(ImGui.DragFloat4(label, ref value, (h.Max - h.Min) * 0.005f, h.Min, h.Max, "%.2f"));
        else Mark(ImGui.ColorEdit4(label, ref value, ImGuiColorEditFlags.Float | ImGuiColorEditFlags.AlphaPreviewHalf));
        After();
    }

    public void Field(string label, ref AssetId value)
    {
        var current = value == default ? "(none)" : store.NameOf(value) ?? value.ToString();
        if (ImGui.BeginCombo(label, current, ImGuiComboFlags.HeightLarge))
        {
            Search();
            if (ImGui.Selectable("(none)", value == default) && value != default) (value, Changed) = (default, true);
            foreach (var (id, name, kind) in store.AllAssets)
            {
                if (!Matches(name) || (_hint is { Kind: not AssetKind.Unknown and var wanted } && !Suits(wanted, kind) && id != value)) continue;
                if (ImGui.Selectable($"{name}  [{kind}]", id == value) && id != value) (value, Changed) = (id, true);
            }
            ImGui.EndCombo();
        }
        After();
    }

    public void Enum(string label, ref long value, DataEnum info)
    {
        var preview = info.Format(value);
        if (ImGui.BeginCombo(label, preview))
        {
            for (var i = 0; i < info.Names.Count; i++)
            {
                var bit = info.Values[i];
                if (info.IsFlags && bit != 0)
                {
                    var on = (value & bit) == bit;
                    if (ImGui.Selectable(info.Names[i], on, ImGuiSelectableFlags.NoAutoClosePopups))
                    {
                        value = on ? value & ~bit : value | bit;
                        Changed = true;
                    }
                }
                else if (ImGui.Selectable(info.Names[i], value == bit) && value != bit)
                {
                    value = bit;
                    Changed = true;
                }
            }
            ImGui.EndCombo();
        }
        After();
    }

    public void Reference<T>(string label, ref T? value) where T : DataAsset
    {
        var hint = _hint;
        var width = ImGui.CalcItemWidth();
        ImGui.SetNextItemWidth(Math.Max(60, width - 28));
        if (ImGui.BeginCombo($"##{label}", value?.AssetName ?? "(none)", ImGuiComboFlags.HeightLarge))
        {
            Search();
            if (ImGui.Selectable("(none)", value is null) && value is not null) (value, Changed) = (null, true);
            foreach (var entry in store.Entries)
            {
                if (!Matches(entry.Name) || !Fits<T>(entry.Id)) continue;
                if (ImGui.Selectable(entry.Name, value?.Id == entry.Id) && value?.Id != entry.Id)
                {
                    try
                    {
                        value = store.Load<T>(entry.Id);
                        Changed = true;
                    }
                    catch (DataException ex) { Log.Warn(ex.Message); }
                }
            }
            ImGui.EndCombo();
        }
        if (hint is { Tip: { } tip }) ImGui.SetItemTooltip(tip);
        ImGui.SameLine(0, 4);
        if (value is null) ImGui.BeginDisabled();
        if (ImGui.ArrowButton($"##open{label}", ImGuiDir.Right) && value is not null) open(value);
        if (value is null) ImGui.EndDisabled();
        else ImGui.SetItemTooltip($"Open {value.AssetName}");
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.TextUnformatted(label);
        _hint = null;
    }

    /// <summary>A sprite can stand wherever a plain picture can, so a field for one offers both.</summary>
    private static bool Suits(AssetKind wanted, AssetKind kind) => kind == wanted || (wanted == AssetKind.Sprite && kind == AssetKind.Texture);

    private bool Fits<T>(AssetId id)
    {
        try { return DataTypes.TryFind(store.TypeNameOf(id), out var type, out _) && typeof(T).IsAssignableFrom(type); }
        catch (DataException) { return false; }
    }

    public void Struct<T>(string label, ref T value) where T : struct, IDataStruct<T>
    {
        var hint = _hint;
        _hint = null;
        var expanded = ImGui.TreeNodeEx(label, ImGuiTreeNodeFlags.DefaultOpen);
        if (hint is { Tip: { } tip }) ImGui.SetItemTooltip(tip);
        if (!expanded) return;
        T.VisitData(ref value, this);
        ImGui.TreePop();
    }

    public void List<T>(string label, ref List<T> list, ItemVisitor<T> item)
    {
        list ??= new List<T>();
        var hint = _hint;
        _hint = null;
        if (label == LeaveOut) return;
        var expanded = ImGui.TreeNodeEx($"{label} ({list.Count})###{label}", ImGuiTreeNodeFlags.DefaultOpen);
        if (hint is { Tip: { } tip }) ImGui.SetItemTooltip(tip);
        if (!expanded) return;
        var remove = -1;
        var items = CollectionsMarshal.AsSpan(list);
        for (var i = 0; i < items.Length; i++)
        {
            ImGui.PushID(i);
            // Room on the right for the remove button.
            ImGui.PushItemWidth(Math.Max(60, ImGui.CalcItemWidth() - 28));
            ImGui.BeginGroup();
            item(this, $"[{i}]", ref items[i]);
            ImGui.EndGroup();
            ImGui.PopItemWidth();
            ImGui.SameLine();
            if (ImGui.SmallButton("x")) remove = i;
            ImGui.SetItemTooltip("Remove this item");
            ImGui.PopID();
        }
        if (remove >= 0)
        {
            list.RemoveAt(remove);
            Changed = true;
        }
        if (ImGui.SmallButton("+ Add"))
        {
            // A copy of the last item is usually closer to what is wanted than a blank one.
            list.Add(list.Count > 0 && typeof(T).IsValueType ? DataCopy.Item(list[^1], item) : typeof(T) == typeof(string) ? (T)(object)"" : default!);
            Changed = true;
        }
        ImGui.TreePop();
    }

    private void Search()
    {
        if (ImGui.IsWindowAppearing()) { _search = ""; ImGui.SetKeyboardFocusHere(); }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "search", ref _search, 64);
    }

    private bool Matches(string name) => _search.Length == 0 || name.Contains(_search, StringComparison.OrdinalIgnoreCase);
}
