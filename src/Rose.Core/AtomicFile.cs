namespace Rose;

/// <summary>Writes files so that a crash or a full disk leaves the old one, and never half of the new one.</summary>
public static class AtomicFile
{
    /// <summary>Replace what is in a file, or make it. Throws as <see cref="File.WriteAllText(string, string)"/> does, and then the old one is still there.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">All that will be in it.</param>
    public static void WriteAllText(string path, string text)
    {
        // Beside it, because only within one disk is moving a file one step.
        var part = path + ".new";
        File.WriteAllText(part, text);
        File.Move(part, path, overwrite: true);
    }
}
