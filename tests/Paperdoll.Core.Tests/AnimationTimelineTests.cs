using Paperdoll.Core.Editing;
using Paperdoll.Core.Rendering;

namespace Paperdoll.Core.Tests;

public class AnimationTimelineTests
{
    [Fact]
    public void Sprites_that_do_not_move_give_one_frame()
    {
        foreach (var delays in new IReadOnlyList<float>[][] { [], [[]], [[0.1f]], [[0f, 0f]], [[1f], [0.5f]] })
        {
            var timeline = AnimationTimeline.From(delays);
            Assert.False(timeline.IsAnimated);
            Assert.Equal(0, timeline.CycleSeconds);
            Assert.Equal(0, timeline.Frames.Single().TimeSeconds);
        }
    }

    [Fact]
    public void Sprites_playing_together_change_at_each_of_their_frame_starts()
    {
        // Loops of 0.2 s and 0.3 s line up again after 0.6 s.
        var timeline = AnimationTimeline.From([[0.1f, 0.1f], [0.15f, 0.15f], [0.5f]]);

        Assert.True(timeline.IsAnimated);
        Assert.Equal(0.6, timeline.CycleSeconds, 6);
        Assert.Equal([0, 0.1, 0.15, 0.2, 0.3, 0.4, 0.45, 0.5], timeline.Frames.Select(f => f.TimeSeconds));
        Assert.Equal([100, 50, 50, 100, 100, 50, 50, 100], timeline.Frames.Select(f => f.DelayMs));
        Assert.Equal(600, timeline.Frames.Sum(f => f.DelayMs));
    }

    [Fact]
    public void Each_frame_is_drawn_at_a_time_that_shows_it()
    {
        var state = new RsiState("s", 1, [3]) { Delays = [[0.1f, 0.2f, 0.3f]] };
        var timeline = AnimationTimeline.From([state.FrameDelays(Direction.South)]);

        Assert.Equal([0, 1, 2], timeline.Frames.Select(f => state.FrameAt(Direction.South, f.SampleSeconds)));
        Assert.Equal([100, 200, 300], timeline.Frames.Select(f => f.DelayMs));
    }

    [Fact]
    public void A_very_long_loop_is_cut_at_the_longest_cycle()
    {
        var timeline = AnimationTimeline.From([[0.5f, 100f]]);

        Assert.Equal(AnimationTimeline.MaxCycleSeconds, timeline.CycleSeconds);
        Assert.Equal([500, 9500], timeline.Frames.Select(f => f.DelayMs));

        // Loops that line up only after hours are cut too.
        var primes = AnimationTimeline.From([[0.097f, 0.097f], [0.101f, 0.101f], [0.103f, 0.103f]]);
        Assert.True(primes.CycleSeconds <= AnimationTimeline.MaxCycleSeconds);
        Assert.True(primes.Frames.Count <= AnimationTimeline.MaxFrames);
    }

    [Fact]
    public void Tiny_and_countless_frames_are_capped_quickly()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var manyMs = AnimationTimeline.From([Enumerable.Repeat(0.001f, 10_000).ToList()]);
        var tiny = AnimationTimeline.From([Enumerable.Repeat(1e-7f, 1_000_000).ToList()]);
        var odd = AnimationTimeline.From([[float.NaN, -1f, 0.1f], [float.PositiveInfinity, 0.1f]]);

        Assert.Equal(AnimationTimeline.MaxFrames, manyMs.Frames.Count);
        Assert.Equal(0.06, manyMs.CycleSeconds, 6);
        Assert.All(manyMs.Frames, f => Assert.Equal(1, f.DelayMs));
        Assert.True(tiny.Frames.Count <= AnimationTimeline.MaxFrames);
        Assert.All(tiny.Frames, f => Assert.True(f.DelayMs >= 1));
        Assert.True(odd.Frames.Count <= AnimationTimeline.MaxFrames);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
    }

    [Fact]
    public async Task A_session_gives_the_timeline_of_what_the_preview_draws()
    {
        await using var session = new EditorSession(TestForks.Store());
        await session.LoadForkAsync(TestRooms.Fork, update: false, ct: TestContext.Current.CancellationToken);
        session.NewCharacter("Human");

        // The statue moves only facing diagonally, which the preview never draws.
        session.PreviewJob = "Sculptor";
        Assert.False(session.Timeline().IsAnimated);
        session.PreviewJob = "Clerk";
        var timeline = session.Timeline();
        Assert.True(timeline.IsAnimated);
        Assert.Equal([0, 0.1], timeline.Frames.Select(f => f.TimeSeconds));
        Assert.Equal([100, 100], timeline.Frames.Select(f => f.DelayMs));
    }
}
