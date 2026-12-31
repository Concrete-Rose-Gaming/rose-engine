namespace Rose.Render;

/// <summary>
/// Decides when a frame that could not be shown is worth ending the program for. While a window changes its size, a driver may refuse a
/// frame or two and be fine right after: the next frame tries again. One that never shows anything again is lost.
/// </summary>
internal sealed class PresentFailures
{
    /// <summary>About two seconds.</summary>
    public const int Most = 120;

    private int _inARow;

    /// <summary>The frame was shown, or the window is hidden and wants none.</summary>
    public void Worked() => _inARow = 0;

    /// <summary>The frame was not shown. Throws <paramref name="problem"/> when that has gone on for too long.</summary>
    public void Failed(Exception problem)
    {
        if (++_inARow > Most) throw problem;
        if (_inARow == 1) Log.Warn($"A frame could not be shown, so the next one tries again: {problem.Message}");
    }
}
