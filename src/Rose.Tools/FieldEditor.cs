using System.Globalization;
using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Sim;

namespace Rose.Tools;

/// <summary>Draws one ImGui widget per component field and writes edits straight back through the ref.</summary>
internal sealed unsafe class FieldEditor : IFieldVisitor
{
    /// <summary>Set when any field changed during the last visit.</summary>
    public bool Changed { get; set; }
    public bool ReadOnlyMode { get; set; }

    private bool Mark(bool changed)
    {
        if (changed) Changed = true;
        return changed;
    }

    private void Scalar<T>(string name, ref T value, ImGuiDataType type, float speed = 1f) where T : unmanaged
    {
        var copy = value;
        if (ReadOnlyMode) ImGui.BeginDisabled();
        if (Mark(ImGui.DragScalar(name, type, &copy, speed))) value = copy;
        if (ReadOnlyMode) ImGui.EndDisabled();
    }

    public void Field(string name, ref bool value)
    {
        var copy = value;
        if (ReadOnlyMode) ImGui.BeginDisabled();
        if (Mark(ImGui.Checkbox(name, ref copy))) value = copy;
        if (ReadOnlyMode) ImGui.EndDisabled();
    }

    public void Field(string name, ref byte value) => Scalar(name, ref value, ImGuiDataType.U8, 0.2f);
    public void Field(string name, ref sbyte value) => Scalar(name, ref value, ImGuiDataType.S8, 0.2f);
    public void Field(string name, ref short value) => Scalar(name, ref value, ImGuiDataType.S16);
    public void Field(string name, ref ushort value) => Scalar(name, ref value, ImGuiDataType.U16);
    public void Field(string name, ref int value) => Scalar(name, ref value, ImGuiDataType.S32);
    public void Field(string name, ref uint value) => Scalar(name, ref value, ImGuiDataType.U32);
    public void Field(string name, ref long value) => Scalar(name, ref value, ImGuiDataType.S64);
    public void Field(string name, ref ulong value) => Scalar(name, ref value, ImGuiDataType.U64);
    public void Field(string name, ref float value) => Scalar(name, ref value, ImGuiDataType.Float, 0.05f);
    public void Field(string name, ref double value) => Scalar(name, ref value, ImGuiDataType.Double, 0.05f);

    public void Field(string name, ref Vector2 value)
    {
        var copy = value;
        if (ReadOnlyMode) ImGui.BeginDisabled();
        if (Mark(ImGui.DragFloat2(name, ref copy, 0.1f))) value = copy;
        if (ReadOnlyMode) ImGui.EndDisabled();
    }

    public void Field(string name, ref Vector3 value)
    {
        var copy = value;
        if (ReadOnlyMode) ImGui.BeginDisabled();
        if (Mark(ImGui.DragFloat3(name, ref copy, 0.1f))) value = copy;
        if (ReadOnlyMode) ImGui.EndDisabled();
    }

    public void Field(string name, ref NetId value) => SafeText.Labelled(name, value.ToString());

    public void Enum(string name, ref long value, EnumInfo info)
    {
        var current = -1;
        for (var i = 0; i < info.Values.Count; i++) if (info.Values[i] == value) { current = i; break; }
        var preview = current >= 0 ? info.Names[current] : value.ToString(CultureInfo.InvariantCulture);
        if (ReadOnlyMode) ImGui.BeginDisabled();
        if (ImGui.BeginCombo(name, preview))
        {
            for (var i = 0; i < info.Names.Count; i++)
            {
                if (ImGui.Selectable(info.Names[i], i == current) && i != current)
                {
                    value = info.Values[i];
                    Changed = true;
                }
            }
            ImGui.EndCombo();
        }
        if (ReadOnlyMode) ImGui.EndDisabled();
    }

    public void ReadOnly(string name, string text) => SafeText.Labelled(name, text);
}
