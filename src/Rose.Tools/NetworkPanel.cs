using System.Diagnostics;
using System.Numerics;
using Hexa.NET.ImGui;
using Rose.Net;
using Rose.Sim;

namespace Rose.Tools;

/// <summary>The Network window of the developer tools.</summary>
internal sealed class NetworkPanel(NetClient net, Action? more)
{
    private const int Seconds = 120;

    internal readonly record struct Row(NetTraffic.Kind Kind, double PerSecond, double KBPerSecond);

    private readonly float[] _in = new float[Seconds], _out = new float[Seconds];
    private readonly Stopwatch _watch = new();
    private Dictionary<NetTraffic.Kind, (long Count, long Bits)> _before = new();
    private List<Row> _rows = new();
    private long _inBefore, _outBefore, _lostBefore, _snapshotsBefore;
    private double _snapshots, _lost;
    private int _next;
    private NetTraffic.Message[]? _held;

    public void Draw()
    {
        if (!net.Traffic.IsOn)
        {
            // Only from the first look on: counting takes a little time.
            net.Traffic.IsOn = true;
            Remember();
        }
        if (_watch.Elapsed.TotalSeconds >= 1) Measure(_watch.Elapsed.TotalSeconds);

        ImGui.TextUnformatted($"{net.State}, client {net.ClientId}, round trip {net.RoundTripMs} ms");
        ImGui.TextUnformatted($"{_snapshots:0.#} of {net.ServerTickRate:0.#} snapshots a second{(_lost > 0 ? $", {_lost:0.#} lost" : "")}");
        Lines("in", _in);
        Lines("out", _out);

        if (ImGui.CollapsingHeader("What it is made of", ImGuiTreeNodeFlags.DefaultOpen)) DrawRows();
        if (ImGui.CollapsingHeader("Messages")) DrawMessages();
        if (ImGui.CollapsingHeader("Make it a bad connection")) DrawConditioner();
        if (more is null) return;
        ImGui.Separator();
        more();
    }

    private void Lines(string label, float[] values)
    {
        var most = Math.Max(1, values.Max());
        ImGui.PlotLines($"##{label}", ref values[0], values.Length, _next, $"{label} {values[(_next + Seconds - 1) % Seconds]:0.0} KB/s", 0, most * 1.1f, new Vector2(-1, 40));
    }

    private void DrawRows()
    {
        if (!ImGui.BeginTable("##kinds", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("a second", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("KB/s", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableHeadersRow();
        foreach (var row in _rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(NameOf(row.Kind));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{row.PerSecond:0}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{row.KBPerSecond:0.00}");
        }
        ImGui.EndTable();
        SafeText.Faint("without what goes around each packet");
    }

    private static string NameOf(NetTraffic.Kind kind) => $"{(kind.IsOut ? "out" : "in"),-3} {kind.Name[(kind.Name.LastIndexOf('.') + 1)..]}";

    private void DrawMessages()
    {
        var hold = _held is not null;
        if (ImGui.Checkbox("Hold", ref hold)) _held = hold ? net.Traffic.Recent.ToArray() : null;
        if (ImGui.BeginChild("##messages", new Vector2(0, 160)))
            foreach (var m in (_held ?? net.Traffic.Recent).Reverse())
                ImGui.TextUnformatted($"{m.At,8:0.00}  {NameOf(m.Kind)}, {m.Bytes} bytes");
        ImGui.EndChild();
    }

    private void DrawConditioner()
    {
        var link = net.Conditioner;
        var (loss, delay, jitter) = ((float)link.Loss * 100, link.DelayMs, link.JitterMs);
        if (ImGui.SliderFloat("lost", ref loss, 0, 50, "%.0f %%")) link.Loss = loss / 100;
        if (ImGui.SliderInt("late", ref delay, 0, 500, "%d ms")) link.DelayMs = delay;
        if (ImGui.SliderInt("uneven", ref jitter, 0, 200, "%d ms")) link.JitterMs = jitter;
        SafeText.Faint("only what this client sends");
    }

    private void Remember()
    {
        _before = new(net.Traffic.Totals);
        (_inBefore, _outBefore, _snapshotsBefore, _lostBefore) = (net.BytesReceived, net.BytesSent, net.SnapshotsApplied, net.SnapshotsLost);
        _watch.Restart();
    }

    private void Measure(double seconds)
    {
        _rows = Rows(_before, net.Traffic.Totals, seconds);
        // A reconnect starts some of these over.
        double Rate(long now, long before) => Math.Max(0, now - before) / seconds;
        (_snapshots, _lost) = (Rate(net.SnapshotsApplied, _snapshotsBefore), Rate(net.SnapshotsLost, _lostBefore));
        _in[_next] = (float)(Rate(net.BytesReceived, _inBefore) / 1024);
        _out[_next] = (float)(Rate(net.BytesSent, _outBefore) / 1024);
        _next = (_next + 1) % Seconds;
        Remember();
    }

    /// <summary>What came and went between two looks, the biggest first.</summary>
    internal static List<Row> Rows(IReadOnlyDictionary<NetTraffic.Kind, (long Count, long Bits)> before, IReadOnlyDictionary<NetTraffic.Kind, (long Count, long Bits)> now, double seconds)
    {
        var rows = new List<Row>(now.Count);
        foreach (var (kind, total) in now)
        {
            var (count, bits) = before.GetValueOrDefault(kind);
            rows.Add(new Row(kind, (total.Count - count) / seconds, (total.Bits - bits) / 8.0 / 1024 / seconds));
        }
        rows.Sort((a, b) => b.KBPerSecond != a.KBPerSecond ? b.KBPerSecond.CompareTo(a.KBPerSecond) : string.CompareOrdinal(a.Kind.Name, b.Kind.Name));
        return rows;
    }
}
