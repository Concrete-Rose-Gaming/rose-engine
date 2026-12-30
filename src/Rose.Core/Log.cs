namespace Rose;

/// <summary>How much a message in the log matters.</summary>
public enum LogLevel
{
    /// <summary>Details for finding a fault. Not shown unless <see cref="Log.MinLevel"/> says so.</summary>
    Trace,
    /// <summary>Something that is good to know.</summary>
    Info,
    /// <summary>Something is not as it should be, and the program goes on.</summary>
    Warn,
    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>Tiny logger. Thread-safe, no allocations beyond the formatted message.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    /// <summary>Messages that matter less than this are dropped.</summary>
    public static LogLevel MinLevel { get; set; } = LogLevel.Info;
    /// <summary>Takes each message in place of the terminal, when there is one.</summary>
    public static Action<LogLevel, string>? Sink { get; set; }

    /// <summary>Hears of every message as well, from the thread that wrote it.</summary>
    public static event Action<LogLevel, string>? Written;

    /// <summary>Write a detail for finding a fault. Dropped unless <see cref="MinLevel"/> is Trace.</summary>
    /// <param name="message">What to write.</param>
    public static void Trace(string message) => Write(LogLevel.Trace, message);
    /// <summary>Write a message to the log, which is the Console in Rose Editor.</summary>
    /// <param name="message">What to write.</param>
    public static void Info(string message) => Write(LogLevel.Info, message);
    /// <summary>Write a warning to the log, which is the Console in Rose Editor.</summary>
    /// <param name="message">What is not as it should be.</param>
    public static void Warn(string message) => Write(LogLevel.Warn, message);
    /// <summary>Write an error to the log, which is the Console in Rose Editor. It does not stop anything.</summary>
    /// <param name="message">What failed.</param>
    public static void Error(string message) => Write(LogLevel.Error, message);

    /// <summary>Write a message to the log, unless it matters less than <see cref="MinLevel"/>.</summary>
    /// <param name="level">How much it matters.</param>
    /// <param name="message">What to write.</param>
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
