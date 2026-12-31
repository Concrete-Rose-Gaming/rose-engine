using System.Numerics;
using System.Text;
using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>
/// Shows a document to read and type in, with line numbers, colours and its errors. The typing itself is ImGui's text field, whose
/// letters are left out: they are drawn here in their colours, exactly where the field has them.
/// </summary>
internal sealed unsafe class CodeView
{
    /// <summary>How much can be pasted at once.</summary>
    private const int Room = 256 * 1024;

    private readonly CodeDocument _document;
    private readonly ImGuiInputTextCallback _typing; // held, because ImGui calls it later
    private byte[] _buffer = [];
    private int _reads = -1;
    private string _coloredText = "";
    private IReadOnlyList<CodePiece[]> _colored = [];
    private int[] _lineStarts = [0];
    private int _lengthBefore;
    private (int From, int To)? _select;
    /// <summary>A field that can't be shown must not keep asking for the keyboard.</summary>
    private int _selectFrames;
    private int? _reveal;

    public CodeView(CodeDocument document)
    {
        _document = document;
        _typing = Typing;
    }

    /// <summary>Where the cursor is, counted from 1.</summary>
    public (int Line, int Column) Cursor { get; private set; } = (1, 1);
    public bool Typed { get; private set; }

    /// <summary>Put the keyboard in the text and select a line of it.</summary>
    public void GoToLine(int line)
    {
        var (from, to) = Line(_document.Text, line);
        Select(from, to);
    }

    public void Select(int from, int to) => (_select, _selectFrames) = ((from, to), 60);

    /// <summary>Scroll to a letter, and leave the keyboard where it is.</summary>
    public void Reveal(int at) => _reveal = at;

    /// <summary>Where a line begins and ends. After the last line it is the last.</summary>
    internal static (int From, int To) Line(string text, int line)
    {
        var start = 0;
        for (var n = 1; n < line && text.IndexOf('\n', start) is var end and >= 0; n++) start = end + 1;
        return (start, text.IndexOf('\n', start) is var e and >= 0 ? e : text.Length);
    }

    public void Draw(Vector2 size, IReadOnlyList<ScriptProblem> problems, CodeSearch? search)
    {
        Fill();
        ImGui.PushFont(Theme.Code, Theme.Coding);
        ColorText();
        var high = ImGui.GetTextLineHeight();
        var digits = Math.Max(3, _lineStarts.Length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        var gutter = MathF.Round(ImGui.CalcTextSize("0").X * digits + Theme.Grid(8));
        var at = ImGui.GetCursorScreenPos();
        size = Vector2.Max(size, new Vector2(gutter + 32, high * 2));
        ImGui.SetCursorScreenPos(at + new Vector2(gutter, 0));

        if (_select is not null && --_selectFrames < 0) _select = null;
        if (_select is not null && !ImGui.IsAnyMouseDown()) ImGui.SetKeyboardFocusHere();
        const ImGuiInputTextFlags flags = ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackEdit | ImGuiInputTextFlags.CallbackCompletion;
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Theme.Panel);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0);
        bool changed;
        fixed (byte* text = _buffer) changed = ImGui.InputTextMultiline("##code", text, (nuint)_buffer.Length, size - new Vector2(gutter, 0), flags, _typing);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(2);
        var id = ImGui.GetItemID();
        Typed = ImGui.IsItemActive();
        if (changed)
        {
            // Escape makes the field forget all that was typed since it was clicked. Nobody wants that of a script.
            if (ImGui.IsKeyPressed(ImGuiKey.Escape)) _reads = -1;
            else _document.Change(Text());
            ColorText();
        }
        if (Field(id) is { IsNull: false } field)
        {
            if (_reveal is { } place)
            {
                ImGuiP.SetScrollY(field, MathF.Max(0, LineOf(place) * high - size.Y * 0.4f));
                _reveal = null;
            }
            var state = ImGuiP.GetInputTextState(id);
            Paint(field.Handle, at, gutter, size.Y, high, state.IsNull || !Typed ? 0 : state.Scroll.X, problems, search);
        }
        ImGui.PopFont();
    }

    // ---- the text and its lines ----

    /// <summary>Give the field the document's text, if it has another one, and room for more.</summary>
    private void Fill()
    {
        if (_reads == _document.Reads && _buffer.Length - Encoding.UTF8.GetByteCount(_document.Text) > Room / 2) return;
        var again = _reads != _document.Reads;
        _reads = _document.Reads;
        var bytes = Encoding.UTF8.GetByteCount(_document.Text);
        _buffer = new byte[bytes + Room];
        Encoding.UTF8.GetBytes(_document.Text, _buffer);
        _lengthBefore = bytes;
        // While the keyboard is in it, the field has a copy of its own.
        if (again && ImGuiP.GetInputTextState(ImGui.GetID("##code")) is { IsNull: false } state) ImGuiP.ReloadUserBufAndKeepSelection(state);
    }

    private string Text()
    {
        var length = _buffer.AsSpan().IndexOf((byte)0);
        return Encoding.UTF8.GetString(_buffer, 0, length < 0 ? _buffer.Length : length);
    }

    private void ColorText()
    {
        if (ReferenceEquals(_coloredText, _document.Text) && _colored.Count > 0) return;
        _coloredText = _document.Text;
        _colored = _document.Language.Read(_coloredText);
        var starts = new List<int> { 0 };
        for (var i = 0; i < _coloredText.Length; i++) if (_coloredText[i] == '\n') starts.Add(i + 1);
        _lineStarts = starts.ToArray();
    }

    /// <summary>The line that a letter is in, counted from 0.</summary>
    private int LineOf(int at)
    {
        var found = Array.BinarySearch(_lineStarts, at);
        return found >= 0 ? found : ~found - 1;
    }

    // ---- typing ----

    private int Typing(ImGuiInputTextCallbackData* raw)
    {
        // Nothing may be thrown through ImGui, which is not .NET: it would end the program.
        try { Typing(new ImGuiInputTextCallbackDataPtr(raw)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Warn($"The code editor: {ex.Message}"); }
        return 0;
    }

    private void Typing(ImGuiInputTextCallbackDataPtr data)
    {
        if (data.EventFlag == ImGuiInputTextFlags.CallbackAlways)
        {
            var text = _document.Text;
            if (_select is { } wanted)
            {
                (data.SelectionStart, data.SelectionEnd, data.CursorPos) = (Bytes(text, wanted.From), Bytes(text, wanted.To), Bytes(text, wanted.To));
                _select = null;
                return;
            }
            var io = ImGui.GetIO();
            if (io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Tab)) Selected(data, CodeTyping.TabBack);
            else if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Slash)) Selected(data, (t, from, to) => CodeTyping.ToggleComment(t, from, to, _document.Language));
            _lengthBefore = data.BufTextLen;
            var cursor = new ReadOnlySpan<byte>(data.Buf, data.CursorPos);
            var line = cursor.LastIndexOf((byte)'\n') + 1;
            Cursor = (cursor.Count((byte)'\n') + 1, Encoding.UTF8.GetCharCount(cursor[line..]) + 1);
        }
        else if (data.EventFlag == ImGuiInputTextFlags.CallbackCompletion)
        {
            if (!ImGui.GetIO().KeyShift) Selected(data, CodeTyping.Tab);
        }
        else if (data.EventFlag == ImGuiInputTextFlags.CallbackEdit)
        {
            // Only what somebody types, letter by letter: what is pasted or brought back by an undo stays as it is.
            var one = data.BufTextLen == _lengthBefore + 1 && !ImGui.GetIO().KeyCtrl;
            _lengthBefore = data.BufTextLen;
            if (!one || data.CursorPos == 0) return;
            var text = Encoding.UTF8.GetString(data.Buf, data.BufTextLen);
            var cursor = Encoding.UTF8.GetCharCount(data.Buf, data.CursorPos);
            if ((text[cursor - 1] == '\n' ? CodeTyping.NewLine(text, cursor, _document.Language) : CodeTyping.Closed(text, cursor, _document.Language)) is { } edit) Make(data, text, edit);
        }
    }

    private static void Selected(ImGuiInputTextCallbackDataPtr data, Func<string, int, int, CodeEdit> change)
    {
        var text = Encoding.UTF8.GetString(data.Buf, data.BufTextLen);
        var (from, to) = data.SelectionStart == data.SelectionEnd ? (data.CursorPos, data.CursorPos) : (Math.Min(data.SelectionStart, data.SelectionEnd), Math.Max(data.SelectionStart, data.SelectionEnd));
        Make(data, text, change(text, Encoding.UTF8.GetCharCount(data.Buf, from), Encoding.UTF8.GetCharCount(data.Buf, to)));
    }

    private static void Make(ImGuiInputTextCallbackDataPtr data, string text, CodeEdit edit)
    {
        var from = Bytes(text, edit.From);
        if (edit.To > edit.From) data.DeleteChars(from, Bytes(text, edit.To) - from);
        if (edit.With.Length > 0) data.InsertChars(from, edit.With);
        var now = edit.On(text);
        (data.SelectionStart, data.SelectionEnd, data.CursorPos) = (Bytes(now, edit.SelectFrom), Bytes(now, edit.SelectTo), Bytes(now, edit.SelectTo));
    }

    /// <summary>ImGui counts in bytes, and .NET in letters.</summary>
    private static int Bytes(string text, int at) => Encoding.UTF8.GetByteCount(text.AsSpan(0, Math.Min(at, text.Length)));

    // ---- painting ----

    /// <summary>The window that ImGui makes for a text field of many lines.</summary>
    private static ImGuiWindowPtr Field(uint id)
    {
        ref var children = ref ImGuiP.GetCurrentWindow().DC.ChildWindows;
        for (var i = 0; i < children.Size; i++) if (children[i].ChildId == id) return children[i];
        return default;
    }

    private static Vector4 ColorOf(CodeKind kind) => kind switch
    {
        CodeKind.Keyword => new(0.93f, 0.53f, 0.67f, 1),
        CodeKind.Type => new(0.50f, 0.82f, 0.78f, 1),
        CodeKind.Call => new(0.56f, 0.76f, 0.98f, 1),
        CodeKind.Text => new(0.91f, 0.77f, 0.51f, 1),
        CodeKind.Number => new(0.80f, 0.67f, 0.96f, 1),
        CodeKind.Comment => new(0.52f, 0.57f, 0.52f, 1),
        _ => new(0.87f, 0.86f, 0.91f, 1),
    };

    private void Paint(ImGuiWindow* field, Vector2 at, float gutter, float height, float high, float scrollX, IReadOnlyList<ScriptProblem> problems, CodeSearch? search)
    {
        var pad = ImGui.GetStyle().FramePadding;
        var inside = field->InnerRect;
        var first = Math.Max(0, (int)((field->Scroll.Y - pad.Y) / high));
        var last = Math.Min(_lineStarts.Length - 1, (int)((field->Scroll.Y + height) / high));
        float Y(int line) => MathF.Floor(field->Pos.Y + pad.Y - field->Scroll.Y + line * high);

        var side = ImGui.GetWindowDrawList();
        side.AddRectFilled(at, at + new Vector2(gutter, height), Theme.Color(Theme.Panel));
        side.PushClipRect(at, at + new Vector2(gutter, height), true);
        var draw = new ImDrawListPtr(field->DrawList);
        draw.PushClipRect(inside.Min, inside.Max, false);
        var left = field->Pos.X + pad.X - scrollX;
        for (var i = first; i <= last; i++)
        {
            var (start, y) = (_lineStarts[i], Y(i));
            var end = i + 1 < _lineStarts.Length ? _lineStarts[i + 1] - 1 : _coloredText.Length;
            var line = _coloredText.AsSpan(start, Math.Max(0, end - start));
            var problem = problems.FirstOrDefault(p => p.Line == i + 1);
            var here = i + 1 == Cursor.Line;
            if (problem is not null) draw.AddRectFilled(new(inside.Min.X, y), new(inside.Max.X, y + high), Theme.Color(Theme.Danger with { W = 0.13f }));
            else if (here && Typed) draw.AddRectFilled(new(inside.Min.X, y), new(inside.Max.X, y + high), Theme.Color(new(1, 1, 1, 0.035f)));
            if (search is { Wanted.Length: > 0 }) PaintFound(draw, search, start, end, left, y, high);

            var number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            side.AddText(new(at.X + gutter - Theme.Grid(4) - ImGui.CalcTextSize(number).X, y), Theme.Color(problem is not null ? Theme.Danger : here ? Theme.Text : Theme.Faint), number);
            if (problem is not null) side.AddCircleFilled(new(at.X + Theme.Grid(2.5f), y + high * 0.5f), 3 * Theme.K, Theme.Color(Theme.Danger));

            var x = left;
            foreach (var piece in _colored[i])
            {
                var text = line.Slice(piece.Start, piece.Length).TrimEnd('\r').ToString();
                if (text.Length == 0) continue;
                if (x < inside.Max.X && !string.IsNullOrWhiteSpace(text)) draw.AddText(new(x, y), Theme.Color(ColorOf(piece.Kind)), text);
                x += ImGui.CalcTextSize(text).X;
            }
            // What is wrong stands behind the line it is about.
            if (problem is not null) draw.AddText(new(x + Theme.Grid(6), y), Theme.Color(Theme.Danger), problem.Message.Split('\n')[0]);
        }
        draw.PopClipRect();
        side.PopClipRect();
    }

    private void PaintFound(ImDrawListPtr draw, CodeSearch search, int start, int end, float left, float y, float high)
    {
        foreach (var place in search.Places)
        {
            if (place < start || place >= end) continue;
            var x = left + ImGui.CalcTextSize(_coloredText[start..place]).X;
            var wide = ImGui.CalcTextSize(_coloredText[place..Math.Min(end, place + search.Wanted.Length)]).X;
            draw.AddRectFilled(new(x, y), new(x + wide, y + high), Theme.Color(Theme.Warning with { W = place == search.At ? 0.5f : 0.2f }), 2);
        }
    }
}
