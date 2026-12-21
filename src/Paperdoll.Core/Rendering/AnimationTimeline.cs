namespace Paperdoll.Core.Rendering;

/// <summary>One frame of an animation: when it starts in the loop, and how long it shows.</summary>
public readonly record struct AnimationFrame(double TimeSeconds, int DelayMs)
{
    /// <summary>
    /// The time to draw the frame at: half a millisecond past its start, so that a start rounded to
    /// the millisecond never draws the frame before it.
    /// </summary>
    public double SampleSeconds => TimeSeconds + 0.0005;
}

/// <summary>
/// When the picture changes as sprites that each loop on their own play together: every moment
/// any of them moves to its next frame, over one loop of them all. Kept to at most
/// <see cref="MaxCycleSeconds"/> and <see cref="MaxFrames"/>, so a sprite with a very long or
/// very short loop still gives a picture of reasonable size.
/// </summary>
public sealed class AnimationTimeline
{
    public const double MaxCycleSeconds = 10;
    public const int MaxFrames = 60;

    // The most frame starts looked at for one sprite, however many tiny frames it has.
    private const int MaxSteps = 100_000;

    /// <summary>Nothing moves: one frame, at the start.</summary>
    public static readonly AnimationTimeline Still = new([new AnimationFrame(0, 0)], 0);

    private AnimationTimeline(IReadOnlyList<AnimationFrame> frames, double cycleSeconds)
    {
        Frames = frames;
        CycleSeconds = cycleSeconds;
    }

    /// <summary>Each frame in order, the first at 0; a still picture has one.</summary>
    public IReadOnlyList<AnimationFrame> Frames { get; }

    /// <summary>How long the frames take to play once, in seconds; 0 when nothing moves.</summary>
    public double CycleSeconds { get; }

    public bool IsAnimated => Frames.Count > 1 && CycleSeconds > 0;

    /// <summary>
    /// The frames of sprites playing together, from each one's frame delays in seconds (an RSI
    /// state's <c>delays</c> for one direction). Sprites of one frame, or whose delays add up to
    /// nothing, do not move.
    /// </summary>
    public static AnimationTimeline From(IEnumerable<IReadOnlyList<float>> delayLists, double maxCycleSeconds = MaxCycleSeconds, int maxFrames = MaxFrames)
    {
        ArgumentNullException.ThrowIfNull(delayLists);
        var maxMs = (long)Math.Round(Math.Clamp(maxCycleSeconds, 0.001, MaxCycleSeconds) * 1000);
        maxFrames = Math.Clamp(maxFrames, 1, MaxFrames);

        // Each moving sprite's frame starts within one of its loops, in seconds, and its loop's length.
        var loops = new List<(double[] Starts, double Total)>();
        foreach (var delays in delayLists)
        {
            if (delays is not { Count: > 1 })
                continue;
            // As RsiState.FrameAt reads them: in double, each float as it is.
            var starts = new double[delays.Count];
            var total = 0.0;
            for (var i = 0; i < delays.Count; i++)
            {
                starts[i] = total;
                total += Math.Max(0, (double)delays[i]);
            }
            if (total > 0 && double.IsFinite(total))
                loops.Add((starts, total));
        }
        if (loops.Count == 0)
            return Still;

        // The loops line up again after their least common multiple, in whole milliseconds.
        var cycleMs = 1L;
        foreach (var (_, total) in loops)
        {
            var ms = Math.Max(1L, (long)Math.Round(Math.Min(total, MaxCycleSeconds) * 1000));
            cycleMs = cycleMs / Gcd(cycleMs, ms) * ms;
            if (cycleMs >= maxMs)
            {
                cycleMs = maxMs;
                break;
            }
        }

        // Every frame start within the cycle, to the millisecond; each loop gives at most
        // maxFrames + 1 of them, the most the cycle can keep, and takes at most a bounded number of steps.
        var times = new SortedSet<long> { 0 };
        foreach (var (starts, total) in loops)
        {
            var found = 0;
            var steps = 0;
            for (var repeat = 0L; ; repeat++)
            {
                var done = false;
                foreach (var start in starts)
                {
                    var ms = (long)Math.Round((repeat * total + start) * 1000);
                    if (ms >= cycleMs || found > maxFrames || ++steps > MaxSteps)
                    {
                        done = true;
                        break;
                    }
                    if (times.Add(ms))
                        found++;
                }
                if (done)
                    break;
            }
        }

        // Too many frames: the cycle ends where the first frame left out would have begun.
        var kept = times.Take(maxFrames + 1).ToList();
        if (kept.Count > maxFrames)
        {
            cycleMs = kept[maxFrames];
            kept.RemoveAt(maxFrames);
        }
        if (kept.Count < 2)
            return Still;
        var frames = new AnimationFrame[kept.Count];
        for (var i = 0; i < kept.Count; i++)
        {
            var end = i + 1 < kept.Count ? kept[i + 1] : cycleMs;
            frames[i] = new AnimationFrame(kept[i] / 1000.0, (int)(end - kept[i]));
        }
        return new AnimationTimeline(frames, cycleMs / 1000.0);
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
            (a, b) = (b, a % b);
        return a;
    }
}
