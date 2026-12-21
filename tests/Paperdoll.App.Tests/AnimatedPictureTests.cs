using Avalonia.Controls;
using Avalonia.Threading;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;
using SkiaSharp;

namespace Paperdoll.App.Tests;

/// <summary>
/// Pictures of a character that moves: the frame scrubber and animated PNG in the share window,
/// and the time scrubber in the group picture. On fork "r", with the Clerk's doll red in its first
/// frame and blue in its second; the Sculptor's statue does not move facing the four ways.
/// </summary>
public class AnimatedPictureTests
{
    private static async Task OnSession(string job, Func<EditorSession, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = TestForks.Store().Add("r", TestRooms.Textures + "Mobs/doll.rsi/doll.png", TestRooms.Strip(TestRooms.Red, TestRooms.Blue));
        await using var editor = new EditorSession(store);
        await editor.LoadForkAsync(TestRooms.Fork, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.PreviewJob = job;
        await HeadlessApp.Session.Dispatch(async () =>
        {
            await test(editor);
            return true;
        }, ct);
    }

    private static async Task OnShare(string job, Func<ShareWindow, Task> test) => await OnSession(job, async editor =>
    {
        var window = new MainWindow(editor) { Width = 1100, Height = 720 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var share = DemoRoomTests.OpenShare(window);
            try
            {
                await test(share);
            }
            finally
            {
                share.Close();
            }
        }
        finally
        {
            window.Close();
        }
    });

    private static int Count(SKBitmap picture, SKColor color)
    {
        var count = 0;
        for (var y = 0; y < picture.Height; y++)
        for (var x = 0; x < picture.Width; x++)
            count += picture.GetPixel(x, y) == color ? 1 : 0;
        return count;
    }

    private static int Count(byte[] rgba, SKColor color)
    {
        var count = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4)
            count += rgba[i] == color.Red && rgba[i + 1] == color.Green && rgba[i + 2] == color.Blue && rgba[i + 3] == 255 ? 1 : 0;
        return count;
    }

    [Fact]
    public Task A_still_character_has_no_frame_scrubber_to_share() => OnShare("Sculptor", share =>
    {
        Assert.False(share.FindControl<StackPanel>("AnimationPanel")!.IsVisible);
        Assert.Equal(0, share.Frame);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Scrubbing_shows_another_frame_of_a_moving_character() => OnShare("Clerk", share =>
    {
        Assert.True(share.FindControl<StackPanel>("AnimationPanel")!.IsVisible);
        var slider = share.FindControl<Slider>("FrameSlider")!;
        var text = share.FindControl<TextBlock>("FrameText")!;
        Assert.Equal(1, slider.Maximum);
        Assert.Equal("Frame 1 / 2  (0.00 s)", text.Text);
        Assert.True(Count(share.Picture!, TestRooms.Red) > 100);
        Assert.Equal(0, Count(share.Picture!, TestRooms.Blue));

        slider.Value = 1;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, share.Frame);
        Assert.Equal("Frame 2 / 2  (0.10 s)", text.Text);
        Assert.Equal(0, Count(share.Picture!, TestRooms.Red));
        Assert.True(Count(share.Picture!, TestRooms.Blue) > 100);

        // Off by default; ticked, it says what it saves and that copying takes the frame shown.
        var animated = share.FindControl<CheckBox>("AnimatedBox")!;
        Assert.False(animated.IsChecked);
        Assert.False(share.FindControl<TextBlock>("AnimatedText")!.IsVisible);
        animated.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(share.FindControl<TextBlock>("AnimatedText")!.IsVisible);
        Assert.StartsWith("2 frames of ", share.FindControl<TextBlock>("AnimatedText")!.Text);
        Assert.Contains("frame shown", (string)ToolTip.GetTip(share.FindControl<Button>("CopyButton")!)!);
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_animated_png_is_saved_with_every_frame() => OnShare("Clerk", async share =>
    {
        share.FindControl<CheckBox>("AnimatedBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        var path = Path.Combine(TestData.Directory, "animated-" + Guid.NewGuid().ToString("N") + ".png");

        await share.SaveAnimatedAsync(path);

        var file = ApngReader.Read(File.ReadAllBytes(path));
        Assert.Equal((share.Picture!.Width, share.Picture.Height), (file.Width, file.Height));
        Assert.Equal(2, file.NumFrames);
        Assert.Equal(0, file.NumPlays);
        Assert.Equal([0, 1, 2], file.Sequence);
        Assert.Equal([100, 100], file.Frames.Select(f => f.DelayNum));
        Assert.True(Count(file.Frames[0].Rgba, TestRooms.Red) > 100);
        Assert.Equal(0, Count(file.Frames[0].Rgba, TestRooms.Blue));
        Assert.Equal(0, Count(file.Frames[1].Rgba, TestRooms.Red));
        Assert.True(Count(file.Frames[1].Rgba, TestRooms.Blue) > 100);
        Assert.StartsWith("Saved ", share.FindControl<TextBlock>("StatusText")!.Text);
        Assert.True(share.FindControl<Button>("SaveButton")!.IsEnabled);
        // The still picture shown is left as it was.
        Assert.Equal(0, share.Frame);
    });

    private static Task OnGroup(string job, Func<GroupPictureWindow, Task> test) => OnSession(job, async editor =>
    {
        var window = new GroupPictureWindow(editor, editor.CastFromOpen(),
            new GroupOptions(Background: ShareBackground.Transparent, Zoom: 2, Names: false, Credit: false), _ => { }) { Width = 1040, Height = 640 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await test(window);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task A_still_cast_has_no_time_scrubber() => OnGroup("Sculptor", window =>
    {
        Assert.False(window.FindControl<Grid>("TimePanel")!.IsVisible);
        Assert.False(window.Timeline.IsAnimated);
        Assert.Equal(0, window.Seconds);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Scrubbing_draws_the_cast_at_another_time() => OnGroup("Clerk", window =>
    {
        Assert.True(window.FindControl<Grid>("TimePanel")!.IsVisible);
        Assert.Equal(0, window.Seconds);
        Assert.True(Count(window.Picture!, TestRooms.Red) > 100);
        Assert.Equal(0, Count(window.Picture!, TestRooms.Blue));

        var slider = window.FindControl<Slider>("TimeSlider")!;
        slider.Value = 1;
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(window.Seconds, 0.1, 0.2);
        Assert.Equal("Frame 2 / 2  (0.10 s)", window.FindControl<TextBlock>("TimeText")!.Text);
        Assert.Equal(0, Count(window.Picture!, TestRooms.Red));
        Assert.True(Count(window.Picture!, TestRooms.Blue) > 100);

        // Turned to face north, the doll is still drawn at the time chosen.
        window.FindControl<ComboBox>("FacingBox")!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Count(window.Picture!, TestRooms.Blue) > 100);

        slider.Value = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, window.Seconds);
        Assert.True(Count(window.Picture!, TestRooms.Red) > 100);
        return Task.CompletedTask;
    });
}
