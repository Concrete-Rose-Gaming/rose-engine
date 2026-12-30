using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Rose.Benchmarks;

// Rose.Benchmarks                 measure everything and compare with baseline.json
//   --check                       fail when something is much slower, or makes much more garbage, than there
//   --save                        make the numbers of this run the ones to compare with
//   NAME                          only what has this in its name
//
// Computers differ, so a time counts in units of a fixed piece of work, measured on the same one just before: 2.0 took twice as long as that.
// It still wobbles, and more on GitHub's shared machines. So a time fails only at Slower times the old one. Garbage is
// the same everywhere, and fails sooner.
const double Slower = 2.0, Fatter = 1.25;

var file = Path.Combine(AppContext.BaseDirectory, "baseline.json");
var source = Path.Combine(Directory.GetCurrentDirectory(), "tests", "Rose.Benchmarks", "baseline.json");
var before = File.Exists(file) ? JsonSerializer.Deserialize<SortedDictionary<string, double[]>>(File.ReadAllText(file))! : [];
var only = args.FirstOrDefault(a => !a.StartsWith('-'));
var now = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
var failed = 0;

Console.WriteLine($"{"",-44}{"ms",9}{"units",9}{"before",9}{"garbage",12}{"before",12}");
foreach (var b in Workloads.All.Where(b => only is null || b.Name.Contains(only, StringComparison.OrdinalIgnoreCase)))
{
    using var workload = b.Make();
    var unit = Best(Workloads.Unit, 5, out _);
    var ms = Best(workload.Run, b.Times, out var bytes);
    // A slow moment of the computer may have hit the unit too: the better of two.
    unit = Math.Min(unit, Best(Workloads.Unit, 5, out _));
    var units = ms / unit;
    now[b.Name] = [Math.Round(units, 3), bytes];
    var (was, verdict) = (before.GetValueOrDefault(b.Name), "");
    if (was is not null)
    {
        if (units > was[0] * Slower) verdict = $"  {units / was[0]:F1} times as slow";
        if (bytes > was[1] * Fatter + 4096) verdict += $"  {bytes / Math.Max(was[1], 1):F1} times the garbage";
        if (verdict.Length > 0) failed++;
        else if (units < was[0] / Slower) verdict = "  much faster: --save it";
    }
    else verdict = "  new: --save it";
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{b.Name,-44}{ms,9:F3}{units,9:F2}{was?[0],9:F2}{bytes,12:N0}{was?[1],12:N0}{verdict}"));
}
if (args.Contains("--save"))
{
    foreach (var (name, old) in before) if (only is not null) now.TryAdd(name, old);
    File.WriteAllText(source, "{\n" + string.Join(",\n", now.Select(n => string.Create(CultureInfo.InvariantCulture, $"  {JsonSerializer.Serialize(n.Key)}: [{n.Value[0]}, {n.Value[1]}]"))) + "\n}\n");
    Console.WriteLine("Saved to " + source);
    return 0;
}
if (failed == 0) return 0;
Console.WriteLine($"{failed} of {now.Count} got worse than tests/Rose.Benchmarks/baseline.json allows.");
return args.Contains("--check") ? 1 : 0;

// The quickest of several: whatever made the others slower was not the engine.
static double Best(Action run, int times, out long bytes)
{
    run();
    GC.Collect();
    (var best, bytes) = (double.MaxValue, long.MaxValue);
    for (var i = 0; i < times; i++)
    {
        var garbage = GC.GetAllocatedBytesForCurrentThread();
        var since = Stopwatch.GetTimestamp();
        run();
        best = Math.Min(best, Stopwatch.GetElapsedTime(since).TotalMilliseconds);
        bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - garbage);
    }
    return best;
}
