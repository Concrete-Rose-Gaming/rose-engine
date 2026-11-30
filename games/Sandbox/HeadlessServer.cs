using Rose;
using Rose.Sim;
using Sandbox.Sim;

namespace Sandbox;

/// <summary>
/// The Sandbox without a window: the server simulation at 20 Hz on the headless loop, replicating
/// to an in-process client. Never initializes SDL, which is how the real server will run.
/// </summary>
public static class HeadlessServer
{
    /// <param name="delayTicks">Delay on the in-process link, in 20 Hz ticks.</param>
    public static int Run(long maxTicks, bool unpaced, double loss, int delayTicks)
    {
        var schema = SandboxSimulation.CreateSchema();
        var sim = new SandboxSimulation(orbiters: 1000);
        var client = new World();
        var link = new LoopbackLink(schema, client, loss, delayTicks);
        Log.Info($"Headless Sandbox server: 20 Hz, schema {schema.Fingerprint:x8}{(maxTicks > 0 ? $", {maxTicks} ticks" : ", Ctrl+C to stop")}");

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        long reportedBytes = 0, reportedSent = 0;
        var stats = HeadlessLoop.Run(sim, new HeadlessOptions { TickRate = 20, MaxTicks = maxTicks, Unpaced = unpaced }, time =>
        {
            link.Pump(sim.World, (uint)time.Tick);
            if (time.Tick % 20 != 0) return;
            var sent = link.Sent - reportedSent;
            var bytes = link.Bytes - reportedBytes;
            reportedSent = link.Sent;
            reportedBytes = link.Bytes;
            Log.Info($"tick {time.Tick}: {sim.World.NetEntityCount} entities, client sees {client.NetEntityCount}, " +
                     $"{bytes / Math.Max(1, sent)} B/snapshot, {bytes / 1024.0:F1} KB/s, dropped {link.Dropped}");
        }, cancel.Token);

        var mismatches = Compare(client, link);
        Log.Info($"Done: {stats.Ticks} ticks, avg {stats.AverageTickMs:F3} ms, slowest {stats.SlowestTickMs:F2} ms, " +
                 $"{stats.DroppedTicks} dropped ticks, client mismatches vs its latest snapshot: {mismatches}");
        return mismatches == 0 ? 0 : 1;
    }

    /// <summary>Check the client world against what the server sent in the snapshot the client last applied.</summary>
    private static int Compare(World client, LoopbackLink link)
    {
        var latest = link.Client.Latest;
        if (latest is null)
        {
            // The server sent snapshots but none arrived: that is a failure, not a pass.
            if (link.Sent > 0) Log.Error("The client never received a snapshot");
            return link.Sent > 0 ? 1 : 0;
        }
        var bad = 0;
        for (var row = 0; row < latest.Count; row++)
        {
            var id = latest.IdAt(row);
            if (!client.TryGetEntity(id, out var e)) { bad++; continue; }
            if (!latest.TryGet(id, out Transform2D t) || !client.TryGet(e, out Transform2D ct) || !Transform2D.ReplicatedEquals(t, ct)) bad++;
        }
        if (latest.Count != client.NetEntityCount) bad++;
        return bad;
    }
}
