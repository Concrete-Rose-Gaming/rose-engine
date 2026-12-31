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
    /// <summary>Room that each row leaves free at its end, for the button that takes an item off a list.</summary>
    private float _keep;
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

    /// <summary>The name of a field as people write it, and under the mouse what it is for and what scripts call it.</summary>
    private void Row(string label, float keep = 0)
    {
        var name = FormRow.Spaced(label);
        var tip = _hint is { Tip: { } about } ? about : null;
        if (name != label) tip = (tip is null ? "" : tip + "\n\n") + $"In scripts: {label}";
        FormRow.Label(name, tip, _keep + keep);
    }

    public void Field(string label, ref bool value)
    {
        Row(label);
        Mark(ImGui.Checkbox("##" + label, ref value));
        After();
    }

    public void Field(string label, ref int value)
    {
        Row(label);
        if (_hint is { HasRange: true } h) Mark(ImGui.SliderInt("##" + label, ref value, (int)h.Min, (int)h.Max));
        else Mark(ImGui.DragInt("##" + label, ref value, 0.25f));
        After();
    }

    public void Field(string label, ref long value)
    {
        Row(label);
        var copy = value;
        if (Mark(ImGui.DragScalar("##" + label, ImGuiDataType.S64, &copy, 0.25f))) value = copy;
        After();
    }

    public void Field(string label, ref float value)
    {
        Row(label);
        if (_hint is { HasRange: true } h) Mark(FormRow.Slider("##" + label, ref value, h.Min, h.Max));
        else Mark(FormRow.Drag("##" + label, ref value, Speed(value)));
        After();
    }

    public void Field(string label, ref double value)
    {
        Row(label);
        var copy = value;
        if (_hint is { HasRange: true } h)
        {
            double min = h.Min, max = h.Max;
            if (Mark(ImGui.SliderScalar("##" + label, ImGuiDataType.Double, &copy, &min, &max))) value = copy;
        }
        else if (Mark(ImGui.DragScalar("##" + label, ImGuiDataType.Double, &copy, Speed((float)value)))) value = copy;
        After();
    }

    // Big numbers move faster under the mouse than small ones.
    private static float Speed(float value) => Math.Clamp(MathF.Abs(value) * 0.01f, 0.01f, 10f);

    public void Field(string label, ref string value)
    {
        Row(label);
        value ??= "";
        if (Choices?.Invoke(label) is { } names)
        {
            // A name that is not there stays to be seen, for it says what is wrong.
            if (ImGui.BeginCombo("##" + label, value.Length == 0 ? "(none)" : value))
            {
                foreach (var name in names.Prepend(""))
                    if (ImGui.Selectable(name.Length == 0 ? "(none)" : name, name == value) && name != value) (value, Changed) = (name, true);
                ImGui.EndCombo();
            }
            After();
            return;
        }
        var room = (nuint)Math.Max(1024, System.Text.Encoding.UTF8.GetByteCount(value) + 1024);
        if (_hint is { Lines: true }) Mark(ImGui.InputTextMultiline("##" + label, ref value, room, new Vector2(ImGui.CalcItemWidth(), ImGui.GetTextLineHeight() * 3.6f)));
        else Mark(ImGui.InputText("##" + label, ref value, room));
        After();
    }

    public void Field(string label, ref Vector2 value)
    {
        Row(label);
        Mark(FormRow.Drag("##" + label, ref value, 0.1f));
        After();
    }

    public void Field(string label, ref Vector3 value)
    {
        Row(label);
        if (_hint is { Color: true }) Mark(ImGui.ColorEdit3("##" + label, ref value, Numbers(new Vector4(value, 1))));
        else Mark(FormRow.Axes("##" + label, ref value, 0.1f));
        After();
    }

    public void Field(string label, ref Vector4 value)
    {
        Row(label);
        // Four numbers are a colour often enough to offer the picker; the numbers stay editable. A colour has no range.
        if (_hint is { HasRange: true } h) Mark(ImGui.DragFloat4("##" + label, ref value, (h.Max - h.Min) * 0.005f, h.Min, h.Max, "%.2f"));
        else Mark(ImGui.ColorEdit4("##" + label, ref value, Numbers(value) | ImGuiColorEditFlags.AlphaPreviewHalf));
        After();
    }

    /// <summary>One short code for a colour. Brighter than white, as things that glow are, it takes numbers.</summary>
    private static ImGuiColorEditFlags Numbers(Vector4 color) => ImGuiColorEditFlags.Float | (Vector4.Max(color, Vector4.One) == Vector4.One && Vector4.Min(color, Vector4.Zero) == Vector4.Zero ? ImGuiColorEditFlags.DisplayHex : ImGuiColorEditFlags.DisplayRgb);

    public void Field(string label, ref AssetId value)
    {
        Row(label);
        var current = value == default ? "(none)" : store.NameOf(value) ?? value.ToString();
        if (ImGui.BeginCombo("##" + label, current, ImGuiComboFlags.HeightLarge))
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
        Row(label);
        var preview = info.Format(value);
        if (ImGui.BeginCombo("##" + label, preview))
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
        var side = ImGui.GetFrameHeight();
        Row(label, side + 4);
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
        var expanded = ImGui.TreeNodeEx($"{FormRow.Spaced(label)}###{label}", ImGuiTreeNodeFlags.DefaultOpen);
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
        var expanded = ImGui.TreeNodeEx($"{FormRow.Spaced(label)} ({list.Count})###{label}", ImGuiTreeNodeFlags.DefaultOpen);
        if (hint is { Tip: { } tip }) ImGui.SetItemTooltip(tip);
        if (!expanded) return;
        var remove = -1;
        var items = CollectionsMarshal.AsSpan(list);
        for (var i = 0; i < items.Length; i++)
        {
            ImGui.PushID(i);
            var side = ImGui.GetFrameHeight();
            var before = _keep;
            var end = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - before;
            _keep += side + 4;
            ImGui.BeginGroup();
            item(this, (i + 1).ToString(CultureInfo.InvariantCulture), ref items[i]);
            ImGui.EndGroup();
            _keep = before;
            ImGui.SameLine(end - side);
            if (ImGui.Button("x", new Vector2(side))) remove = i;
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
        ImGui.InputTextWithHint("##search", "Search", ref _search, 64);
    }

    private bool Matches(string name) => _search.Length == 0 || name.Contains(_search, StringComparison.OrdinalIgnoreCase);
}
