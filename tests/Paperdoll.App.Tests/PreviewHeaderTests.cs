using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>The two rows above the preview, and the mouse wheel on it.</summary>
public class PreviewHeaderTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    [Fact]
    public Task The_header_has_two_rows_and_the_job_box_says_it_is_a_preview() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        var clothes = Find<CheckBox>(window, "ClothesBox");
        var zoom = Find<ComboBox>(window, "ZoomBox");
        var job = Find<ComboBox>(window, "JobBox");
        var floor = Find<ComboBox>(window, "FloorBox");

        // Row 1 holds Clothes and Zoom; row 2 the job and the floor, below it.
        Assert.InRange(Math.Abs(clothes.TranslatePoint(default, window)!.Value.Y - zoom.TranslatePoint(default, window)!.Value.Y), 0, 5);
        Assert.True(zoom.TranslatePoint(default, window)!.Value.X > clothes.TranslatePoint(default, window)!.Value.X);
        Assert.True(job.TranslatePoint(default, window)!.Value.Y > clothes.TranslatePoint(default, window)!.Value.Y + 10);
        Assert.Equal(job.TranslatePoint(default, window)!.Value.Y, floor.TranslatePoint(default, window)!.Value.Y, 4);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Try outfit");
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Job" && t.IsVisible);
        Assert.Null(window.FindControl<Button>("OutfitButton"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Room_and_lighting_show_only_for_the_demo_room() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        var floor = Find<ComboBox>(window, "FloorBox");
        var controls = Find<StackPanel>(window, "DemoRoomControls");

        floor.SelectedIndex = DemoRoomTests.PlainItem;
        Dispatcher.UIThread.RunJobs();
        Assert.False(controls.IsVisible);

        floor.SelectedIndex = DemoRoomTests.RoomItem;
        Dispatcher.UIThread.RunJobs();
        Assert.True(controls.IsVisible);
        // The built-in bar is the only room, so there is none to choose; lighting is still offered.
        Assert.False(Find<ComboBox>(window, "RoomBox").IsEffectivelyVisible);
        Assert.False(Find<TextBlock>(window, "RoomLabel").IsEffectivelyVisible);
        Assert.True(Find<CheckBox>(window, "LightingBox").IsEffectivelyVisible);

        floor.SelectedIndex = DemoRoomTests.BlankItem;
        Dispatcher.UIThread.RunJobs();
        Assert.False(controls.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_mouse_wheel_steps_the_zoom_and_stops_at_the_ends() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        var zoom = Find<ComboBox>(window, "ZoomBox");
        var host = Find<Border>(window, "PreviewHost");
        void Wheel(double dy) => host.RaiseEvent(new PointerWheelEventArgs(host, new Pointer(0, PointerType.Mouse, true), host, new Point(20, 20),
            0, new PointerPointProperties(), KeyModifiers.None, new Vector(0, dy)) { RoutedEvent = InputElement.PointerWheelChangedEvent });

        Assert.Equal("6x", zoom.SelectedItem);
        Wheel(1);
        Assert.Equal("8x", zoom.SelectedItem);
        Wheel(-1);
        Wheel(-1);
        Assert.Equal("4x", zoom.SelectedItem);
        for (var i = 0; i < 10; i++)
            Wheel(-1);
        Assert.Equal("2x", zoom.SelectedItem);
        for (var i = 0; i < 10; i++)
            Wheel(1);
        Assert.Equal("10x", zoom.SelectedItem);
        return Task.CompletedTask;
    });
}
