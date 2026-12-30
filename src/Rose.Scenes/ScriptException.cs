namespace Rose.Scenes;

/// <summary>A mistake in a script that is not in C#, with the place where it is.</summary>
/// <param name="message">What went wrong.</param>
/// <param name="file">The name of the script's file, if it is known.</param>
/// <param name="line">The line in it, or 0.</param>
/// <param name="inner">The exception behind it, if there is one.</param>
public sealed class ScriptException(string message, string? file, int line, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The name of the script's file, or null when it is not known.</summary>
    public string? File { get; } = file;
    /// <summary>The line in it, or 0.</summary>
    public int Line { get; } = line;
}
