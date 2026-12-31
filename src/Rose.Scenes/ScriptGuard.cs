namespace Rose.Scenes;

/// <summary>The one place where a script's code is called: one that throws is reported and switched off, and the rest of the game goes on.</summary>
internal static class ScriptGuard
{
    /// <param name="b">Whose code it is.</param>
    /// <param name="with">Handed to <paramref name="action"/>, so that it need not hold on to anything and make garbage in every frame.</param>
    /// <param name="action">Calls it.</param>
    /// <param name="failed">Hears what went wrong.</param>
    /// <param name="timings">Hears how long it took, if anybody wants to know.</param>
    public static void Run<T>(Behaviour b, T with, Action<Behaviour, T> action, Action<Behaviour, Exception> failed, SceneTimings? timings = null)
    {
        var since = timings is null ? default : SceneTimings.Now;
        try { action(b, with); }
        catch (Exception ex)
        {
            b.Faulted = true;
            failed(b, ex);
        }
        timings?.Add(b.GetType(), since);
    }
}
