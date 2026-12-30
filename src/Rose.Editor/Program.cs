using Rose;
using Rose.Editor;
using SDL3;

// RoseEditor [PROJECT]              open the editor, on a project folder if given
//   --new TEMPLATE                  make the project there first (2D, 3D, Online or Empty)
//   --play                          start playing at once
//   --players N                     as N players, on a server that starts beside the editor
//   --tool NAME                     run one of the project's tools and save, before the rest
//   --export FOLDER                 export the finished game
//   --export-server FOLDER          export its server, for this kind of computer or for another:
//   --server-for linux-arm64        a Raspberry Pi, or linux-x64
// The engine's own flags (--frames, --capture, --size, ...) work too; with --frames, builds finish before the first frame.
using var session = SDL.GetPrefPath("ConcreteRose", "RoseEditor") is { Length: > 0 } own ? new Session(Path.Combine(own, "Logs"), "Rose Editor") : null;
try
{
    var options = EngineOptions.Parse(args, new EngineOptions
    {
        Title = "Rose Editor", Width = 1440, Height = 860, ContentDirectory = EngineOptions.ShippedContentDirectory("Editor"),
    });
    var app = new EditorApp(StartOptions.Parse(args),
        session is { EndedBadly: true } ? $"Rose Editor ended suddenly the last time. What it logged then is in {Path.Combine(session.Folder, "log before.txt")}." : null);
    var code = Engine.Run(app, options);
    return code != 0 ? code : app.ExitCode;
}
catch (Exception ex)
{
    Log.Sink = null;
    var report = session?.Report(ex);
    Log.Error(ex.ToString());
    // There is no console on Windows: say it where a person can see it, unless a test is driving.
    if (!args.Contains("--frames")) SDL.ShowSimpleMessageBox(SDL.MessageBoxFlags.Error, "Rose Editor had to stop",
        $"{ex.Message}\n\nChanges to the scene that were not saved are kept, and offered when you open the project again.{(report is null ? "" : $"\n\nA report of what happened is in\n{report}")}", 0);
    return 1;
}

internal sealed record StartOptions(string? Project, string? Template, bool Play, string? Export, string? ExportServer, string? ServerFor, int Players, string? Tool)
{
    private static readonly string[] EngineFlagsWithValue = ["--content", "--frames", "--seconds", "--capture", "--fixed-delta", "--tick-rate", "--size"];

    public static StartOptions Parse(string[] args)
    {
        var o = new StartOptions(null, null, false, null, null, null, 1, null);
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            if (args[i] == "--new") o = o with { Template = Next() };
            else if (args[i] == "--play") o = o with { Play = true };
            else if (args[i] == "--players") o = o with { Players = Math.Clamp(int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture), 1, Trial.MostPlayers) };
            else if (args[i] == "--export") o = o with { Export = Next() };
            else if (args[i] == "--export-server") o = o with { ExportServer = Next() };
            else if (args[i] == "--tool") o = o with { Tool = Next() };
            else if (args[i] == "--server-for") o = o with { ServerFor = Next() };
            else if (EngineFlagsWithValue.Contains(args[i])) i++;
            else if (!args[i].StartsWith('-')) o = o with { Project = args[i] };
        }
        if ((o.Template ?? o.Tool ?? o.Export ?? o.ExportServer) is not null && o.Project is null) throw new ArgumentException("--new, --tool and --export need a project folder");
        return o;
    }
}
