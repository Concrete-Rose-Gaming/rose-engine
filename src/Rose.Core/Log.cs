namespace Rose;

public enum LogLevel { Trace, Info, Warn, Error }

/// <summary>Tiny logger. Thread-safe, no allocations beyond the formatted message.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    public static LogLevel MinLevel { get; set; } = LogLevel.Info;
    public static Action<LogLevel, string>? Sink { get; set; }

    /// <summary>Hears of every message as well, from the thread that wrote it.</summary>
    public static event Action<LogLevel, string>? Written;

    public static void Trace(string message) => Write(LogLevel.Trace, message);
    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warn, message);
    public static void Error(string message) => Write(LogLevel.Error, message);

    public static void Write(LogLevel level, string message)
    {
        if (level < MinLevel) return;
        Written?.Invoke(level, message);
        lock (Gate)
        {
            if (Sink is { } sink) { sink(level, message); return; }
            var writer = level >= LogLevel.Warn ? Console.Error : Console.Out;
            writer.WriteLine($"[{level.ToString().ToLowerInvariant(),-5}] {message}");
        }
    }
}
