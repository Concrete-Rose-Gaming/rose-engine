using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Rose;

/// <summary>
/// What a program leaves behind for when something goes wrong: <c>log.txt</c> with all that it logs, the one of the time before as
/// <c>log before.txt</c>, and for each crash a report. They stay on this computer: nothing is sent anywhere.
/// </summary>
public sealed class Session : IDisposable
{
    private const int KeepReports = 10, KeepFirst = 30, KeepLast = 200;
    private const long MostBytes = 5_000_000;
    private const string LastLine = "The end.";

    private readonly string _program;
    private readonly DateTime _started = DateTime.Now;
    private readonly Lock _gate = new();
    // The start says what it runs on; the end says what happened.
    private readonly List<string> _first = new();
    private readonly Queue<string> _last = new();
    private readonly StreamWriter? _log;
    private readonly Lock _crash = new();
    private bool _crashed;
    private long _written;
    private bool _over;

    /// <param name="folder">Where to put them. It is made if it is not there.</param>
    /// <param name="program">What it is, for the reports, such as "Rose Editor".</param>
    /// <summary>Begin the log of this run in a folder, and keep the one of the last run beside it.</summary>
    public Session(string folder, string program)
    {
        (Folder, _program) = (folder, program);
        try
        {
            Directory.CreateDirectory(folder);
            var (now, before) = (Path.Combine(folder, "log.txt"), Path.Combine(folder, "log before.txt"));
            if (File.Exists(now))
            {
                // Fails while another one of this program is running, which goes on writing in it.
                using (new FileStream(now, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                File.Move(now, before, overwrite: true);
                EndedBadly = !File.ReadLines(before).LastOrDefault("").EndsWith(LastLine, StringComparison.Ordinal);
            }
            _log = new StreamWriter(new FileStream(now, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        }
        // Another one is running and has it, or the folder can't be written: the program works without.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { EndedBadly = false; }
        Log.Written += Heard;
        AppDomain.CurrentDomain.UnhandledException += Unhandled;
    }

    /// <summary>Where the log and reports are.</summary>
    public string Folder { get; }

    /// <summary>The time before, the program was gone from one moment to the next: killed, or by a crash that is not one of C#.</summary>
    public bool EndedBadly { get; }

    /// <summary>Write a report of what ended the program. Returns its path, or null if that failed too.</summary>
    /// <param name="why">The exception that ended it.</param>
    public string? Report(Exception why)
    {
        ArgumentNullException.ThrowIfNull(why);
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{_program} had to stop, on {DateTime.Now:yyyy-MM-dd HH:mm:ss}, after {(DateTime.Now - _started).TotalMinutes:F1} minutes.");
        text.AppendLine(CultureInfo.InvariantCulture, $"Rose Engine {EngineVersion.Text}, {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} processors, {Environment.WorkingSet >> 20} MB in use.");
        text.AppendLine().AppendLine(why.ToString()).AppendLine().AppendLine("What it logged:");
        lock (_gate)
        {
            foreach (var line in _first) text.AppendLine(line);
            if (_first.Count == KeepFirst && _last.Count == KeepLast) text.AppendLine("...");
            foreach (var line in _last) text.AppendLine(line);
        }
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, $"crash {DateTime.Now:yyyy-MM-dd HH-mm-ss}.txt");
            File.WriteAllText(path, WithoutHome(text.ToString()));
            foreach (var old in Directory.GetFiles(Folder, "crash *.txt").OrderDescending(StringComparer.Ordinal).Skip(KeepReports)) File.Delete(old);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>People's names are in the paths of their files, and a report is there to be sent to somebody.</summary>
    private static string WithoutHome(string text) =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 3 } home ? text.Replace(home, "~", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) : text;

    private void Heard(LogLevel level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {level.ToString().ToLowerInvariant(),-5} {message}";
        lock (_gate)
        {
            if (_over) return;
            if (_first.Count < KeepFirst) _first.Add(line);
            else
            {
                _last.Enqueue(line);
                if (_last.Count > KeepLast) _last.Dequeue();
            }
            if (_log is null || _written > MostBytes) return;
            _written += line.Length + 1;
            Write(_written > MostBytes ? "No more is written here, because it would get too long." : line);
        }
    }

    private void Write(string line)
    {
        try { _log!.WriteLine(line); }
        catch (IOException) { } // a full disk is no reason to stop
    }

    private void Unhandled(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is not Exception ex) return;
        // The program is gone as soon as this returns on any thread. If several broke at once, all wait here for the first one's report.
        lock (_crash)
        {
            if (_crashed) return;
            _crashed = true;
            Report(ex);
        }
    }

    /// <summary>The program ends as it should.</summary>
    public void Dispose()
    {
        Log.Written -= Heard;
        AppDomain.CurrentDomain.UnhandledException -= Unhandled;
        lock (_gate)
        {
            if (_over) return;
            _over = true;
            if (_log is null) return;
            Write(LastLine);
            _log.Dispose();
        }
    }
}
