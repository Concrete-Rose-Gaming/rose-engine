using Rose.Formats;

namespace Rose;

/// <summary>
/// Animation playback as pure functions of time, so a client can store just (tag, start time) on an
/// entity and anyone (renderer, tools, a test) can ask which frame is showing. Allocation free.
/// </summary>
/// <remarks>
/// Directions and repeat counts follow Aseprite: a ping-pong tag plays forward then backward without
/// showing its end frames twice, and for ping-pong tags each pass in one direction counts as one repeat.
/// A tag with <see cref="SpriteTag.Repeat"/> 0 loops forever; otherwise it stops on its last frame.
/// </remarks>
public static class SpriteAnimation
{
    /// <summary>The frame index showing <paramref name="seconds"/> after <paramref name="tag"/> started.</summary>
    /// <param name="frames">All frames of the sprite.</param>
    /// <param name="tag">Which of them play, which way and how often.</param>
    /// <param name="seconds">The time since it started.</param>
    public static int FrameAt(IReadOnlyList<SpriteFrame> frames, SpriteTag tag, double seconds) =>
        FrameAt(frames, tag, seconds, out _);

    /// <inheritdoc cref="FrameAt(IReadOnlyList{SpriteFrame}, SpriteTag, double)"/>
    /// <param name="finished">True once a tag with a repeat count has played out and is holding its last frame.</param>
    public static int FrameAt(IReadOnlyList<SpriteFrame> frames, SpriteTag tag, double seconds, out bool finished)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.From < 0 || tag.To < tag.From || tag.To >= frames.Count)
            throw new ArgumentOutOfRangeException(nameof(tag), $"Tag '{tag.Name}' range {tag.From}..{tag.To} is outside the {frames.Count} frames");
        finished = false;
        var n = tag.Length;
        var pingPong = tag.Direction is AnimationDirection.PingPong or AnimationDirection.PingPongReverse;
        var startsReversed = tag.Direction is AnimationDirection.Reverse or AnimationDirection.PingPongReverse;
        // NaN and negative times are the start; +infinity is "long after", which a finite tag has finished.
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var ms = double.IsPositiveInfinity(seconds) ? double.MaxValue : seconds * 1000.0;

        // Steps of one cycle: the frames shown before the pattern repeats.
        var cycleSteps = pingPong && n > 1 ? 2 * n - 2 : n;
        // Total steps when the tag stops; -1 when it loops forever.
        long totalSteps = tag.Repeat <= 0 ? -1
            : pingPong && n > 1 ? n + (long)(tag.Repeat - 1) * (n - 1)
            : (long)tag.Repeat * n;

        double cycleMs = 0;
        for (var s = 0; s < cycleSteps; s++) cycleMs += Duration(frames, FrameOfStep(tag, s, n, pingPong, startsReversed));

        long step = 0;
        if (totalSteps < 0)
        {
            ms %= cycleMs;
        }
        else
        {
            // Skip whole cycles quickly, then walk the rest.
            var cycles = ms / cycleMs >= long.MaxValue ? long.MaxValue : (long)Math.Floor(ms / cycleMs);
            var maxCycles = totalSteps / cycleSteps;
            if (cycles > maxCycles) cycles = maxCycles;
            step = cycles * cycleSteps;
            ms -= cycles * cycleMs;
        }

        while (true)
        {
            if (totalSteps >= 0 && step >= totalSteps)
            {
                finished = true;
                return FrameOfStep(tag, (int)((totalSteps - 1) % cycleSteps), n, pingPong, startsReversed);
            }
            var frame = FrameOfStep(tag, (int)(step % cycleSteps), n, pingPong, startsReversed);
            var d = Duration(frames, frame);
            if (ms < d) return frame;
            ms -= d;
            step++;
        }
    }

    /// <summary>Length of one play of the tag in seconds (one cycle for a looping tag).</summary>
    /// <param name="frames">All frames of the sprite.</param>
    /// <param name="tag">The tag to measure.</param>
    public static double Length(IReadOnlyList<SpriteFrame> frames, SpriteTag tag)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.From < 0 || tag.To < tag.From || tag.To >= frames.Count)
            throw new ArgumentOutOfRangeException(nameof(tag), $"Tag '{tag.Name}' range {tag.From}..{tag.To} is outside the {frames.Count} frames");
        var n = tag.Length;
        var pingPong = tag.Direction is AnimationDirection.PingPong or AnimationDirection.PingPongReverse;
        var startsReversed = tag.Direction is AnimationDirection.Reverse or AnimationDirection.PingPongReverse;
        var cycleSteps = pingPong && n > 1 ? 2 * n - 2 : n;
        long steps = tag.Repeat <= 0 ? cycleSteps
            : pingPong && n > 1 ? n + (long)(tag.Repeat - 1) * (n - 1) : (long)tag.Repeat * n;
        // Whole cycles at once, then the partial cycle step by step: never more than one cycle of work.
        double cycleMs = 0;
        for (var s = 0; s < cycleSteps; s++) cycleMs += Duration(frames, FrameOfStep(tag, s, n, pingPong, startsReversed));
        var ms = steps / cycleSteps * cycleMs;
        for (long s = 0; s < steps % cycleSteps; s++) ms += Duration(frames, FrameOfStep(tag, (int)s, n, pingPong, startsReversed));
        return ms / 1000.0;
    }

    /// <summary>A tag covering every frame, played forward and looping: what a sprite without tags plays.</summary>
    /// <param name="frameCount">How many frames the sprite has.</param>
    public static SpriteTag WholeSprite(int frameCount) => new("", 0, frameCount - 1, AnimationDirection.Forward, 0);

    private static int FrameOfStep(SpriteTag tag, int step, int n, bool pingPong, bool startsReversed)
    {
        int offset;
        if (!pingPong || n == 1) offset = step;
        else offset = step < n ? step : 2 * n - 2 - step; // up 0..n-1, then down n-2..1
        return startsReversed ? tag.To - offset : tag.From + offset;
    }

    // A zero duration would make a looping tag spin forever; treat it as 1 ms.
    private static double Duration(IReadOnlyList<SpriteFrame> frames, int frame) => Math.Max(1, frames[frame].DurationMs);
}
