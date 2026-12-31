using Hexa.NET.ImGui;

namespace Rose.Editor;

/// <summary>What was logged, to read and filter. A message about a place in a script leads to it.</summary>
internal sealed partial class ConsolePanel(Action<string, int> goTo)
{
    private readonly List<(LogLevel Level, string Text)> _lines = new();
    private readonly Lock _gate = new(); // builds and exports log from other threads
    private bool _messages = true, _warnings = true, _errors = true;

    public void Add(LogLevel level, string text)
    {
        lock (_gate)
        {
            _lines.Add((level, text));
            if (_lines.Count > 2000) _lines.RemoveRange(0, 500);
        }
    }

    public void Clear() { lock (_gate) _lines.Clear(); }

    [System.Text.RegularExpressions.GeneratedRegex(@"([^\\/:*?""<>|()]+\.(?:cs|lua))(?:, line |:line )(\d+)")]
    internal static partial System.Text.RegularExpressions.Regex PlaceInScript();

    public void Draw(Func<string, bool> isScript)
    {
        (LogLevel Level, string Text)[] lines;
        lock (_gate) lines = _lines.ToArray();
        Filter(Icon.Error, "Errors", l => l >= LogLevel.Error, ref _errors);
        Filter(Icon.Warning, "Warnings", l => l == LogLevel.Warn, ref _warnings);
        Filter(Icon.Info, "Messages", l => l < LogLevel.Warn, ref _messages);
        var buttons = ImGui.GetFrameHeight() * 2 + ImGui.GetStyle().ItemSpacing.X;
        Ui.AtRight(buttons);
        ImGui.BeginDisabled(lines.Length == 0);
        if (Ui.Square(Icon.Copy, "Copy all of it")) ImGui.SetClipboardText(string.Join("\n", lines.Select(l => l.Text)));
        ImGui.SameLine();
        if (Ui.Square(Icon.Delete, "Clear")) Clear();
        ImGui.EndDisabled();
        ImGui.Spacing();
        if (ImGui.BeginChild("lines"))
        {
            if (lines.Length == 0) Ui.Nothing(Icon.Console, "Nothing to say", "What scripts write with Log.Info, and what goes wrong, comes here.");
            var atEnd = ImGui.GetScrollY() >= ImGui.GetScrollMaxY();
            for (var i = 0; i < lines.Length; i++)
            {
                var (level, text) = lines[i];
                // The same again and again is one line with a number.
                var times = 1;
                while (i + 1 < lines.Length && lines[i + 1] == lines[i]) { times++; i++; }
                if (!(level >= LogLevel.Error ? _errors : level == LogLevel.Warn ? _warnings : _messages)) continue;
                var (icon, mark, color) = level >= LogLevel.Error ? (Icon.Error, Theme.Danger, Theme.Danger) : level == LogLevel.Warn ? (Icon.Warning, Theme.Warning, Theme.Warning) : (Icon.Info, Theme.Faint, Theme.Text);
                Ui.Text(icon, mark);
                ImGui.SameLine();
                Ui.Wrapped(times == 1 ? text : $"{text}  (x {times})", color);
                if (!ImGui.IsItemHovered() || PlaceInScript().Match(text) is not { Success: true } place || !isScript(place.Groups[1].Value.Trim())) continue;
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip("Click to go to that line");
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) goTo(place.Groups[1].Value.Trim(), int.Parse(place.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
            }
            if (atEnd) ImGui.SetScrollHereY(1);
        }
        ImGui.EndChild();

        void Filter(string icon, string name, Func<LogLevel, bool> which, ref bool on)
        {
            if (Ui.Chip($"{icon}  {name}  {lines.Count(l => which(l.Level))}###{name}", on, on ? "Click to hide them" : "Click to show them")) on = !on;
            ImGui.SameLine();
        }
    }
}
