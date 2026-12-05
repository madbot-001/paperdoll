using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

// At the smallest size the window allows, nothing runs into or off the edge of its neighbour.
public class NarrowWindowTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static Rect In(MainWindow window, Control control) =>
        new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    private static Task OnSmall(Core.Forks.ForkInfo fork, Func<MainWindow, Task> test) =>
        TabTests.OnWindow(fork, (window, _) => test(window), 900, 600);

    [Fact]
    public Task The_breadcrumbs_sit_in_the_page_caption_and_still_open_their_step() => OnSmall(TestForks.A, window =>
    {
        window.ShowPart("Torso/Chest");
        Dispatcher.UIThread.RunJobs();

        var title = Find<TextBlock>(window, "InspectorTitle");
        var crumbs = Find<WrapPanel>(window, "Breadcrumbs");
        var caption = title.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("caption"));
        Assert.Contains(caption, crumbs.GetVisualAncestors());
        // The preview pane is left to the picture.
        Assert.DoesNotContain(Find<Border>(window, "PreviewHost").GetVisualAncestors().OfType<DockPanel>().First(), crumbs.GetVisualAncestors());
        Assert.Equal(["Torso", "Chest"], crumbs.Children.OfType<Button>().Select(b => (string?)b.Content).Skip(1));
        Assert.True(In(window, crumbs).Right <= window.Bounds.Width);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_deep_path_wraps_in_the_caption_rather_than_running_off_its_edge() => OnSmall(TestForks.A, window =>
    {
        TabTests.Apply(window, s => s.AddMarking("Torso", "Chest", "Scar"));
        window.ShowPart("Torso/Chest/0");
        Dispatcher.UIThread.RunJobs();

        var crumbs = Find<WrapPanel>(window, "Breadcrumbs");
        var pane = Find<Border>(window, "PagePane");
        Assert.All(crumbs.Children, c => Assert.True(In(window, c).Right <= In(window, pane).Right + 0.5, $"{c} runs off the page"));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task A_strip_that_wraps_boxes_in_its_tabs_and_one_row_does_not()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            var panel = new TabStripPanel();
            for (var i = 0; i < 5; i++)
                panel.Children.Add(new Border { Width = 80, Height = 20 });

            panel.Measure(new Size(250, double.PositiveInfinity));
            Assert.All(panel.Children, c => Assert.Contains("wrapped", c.Classes));

            panel.Measure(new Size(600, double.PositiveInfinity));
            Assert.All(panel.Children, c => Assert.DoesNotContain("wrapped", c.Classes));
            return true;
        }, ct);
    }

    [Fact]
    public Task The_status_message_is_cut_with_an_ellipsis_and_its_tip_says_all_of_it() => OnSmall(TestForks.A, window =>
    {
        var message = string.Join(' ', Enumerable.Repeat("A long message that cannot fit in the status bar.", 8));
        typeof(MainWindow).GetMethod("SetStatus", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [message]);
        Dispatcher.UIThread.RunJobs();

        var text = Find<TextBlock>(window, "StatusText");
        Assert.Equal(TextTrimming.CharacterEllipsis, text.TextTrimming);
        Assert.Equal(message, ToolTip.GetTip(text));
        Assert.IsType<DockPanel>(text.Parent);
        Assert.True(In(window, text).Right <= window.Bounds.Width);
        // The fork and counts are not pushed off to make room for it.
        Assert.True(In(window, Find<TextBlock>(window, "StatusCounts")).Right < In(window, text).X);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_filter_bars_keep_their_hint_clear_of_the_buttons_on_the_right() => OnSmall(TestForks.C, window =>
    {
        window.ShowTab(Markings);
        window.ShowPart("Torso/Chest");
        Dispatcher.UIThread.RunJobs();
        Clear(window, "MarkingFilter", "MarkingScope", "AddMarkingButton");

        window.ShowTab(Traits);
        Dispatcher.UIThread.RunJobs();
        Clear(window, "TraitFilter", "TraitTotals", null);

        window.ShowTab(Jobs);
        Dispatcher.UIThread.RunJobs();
        var filter = In(window, Find<TextBox>(window, "JobFilter"));
        var buttons = Find<TextBox>(window, "JobFilter").GetVisualAncestors().OfType<DockPanel>().First()
            .Children.OfType<StackPanel>().Single();
        Assert.True(filter.Right <= In(window, buttons).X);
        Assert.InRange(filter.Width, 110, 200);
        return Task.CompletedTask;
    });

    private static void Clear(MainWindow window, string filter, string hint, string? button)
    {
        var box = In(window, Find<TextBox>(window, filter));
        var note = In(window, Find<TextBlock>(window, hint));
        Assert.InRange(box.Width, 110, 200);
        Assert.True(box.Right <= note.X, "the hint starts after the filter box");
        if (button != null)
            Assert.True(note.Right <= In(window, Find<Button>(window, button)).X + 0.5, "the hint ends before the button");
        Assert.Equal(TextTrimming.CharacterEllipsis, Find<TextBlock>(window, hint).TextTrimming);
    }

    [Fact]
    public Task A_hint_that_is_cut_says_all_of_itself_in_its_tip() => OnSmall(TestForks.A, window =>
    {
        window.ShowTab(Markings);
        window.ShowPart("Torso/Chest");
        Dispatcher.UIThread.RunJobs();

        var scope = Find<TextBlock>(window, "MarkingScope");
        Assert.False(string.IsNullOrEmpty(scope.Text));
        Assert.Equal(scope.Text, ToolTip.GetTip(scope));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_outfit_note_wraps_and_the_page_labels_have_room() => OnSmall(TestForks.A, window =>
    {
        Assert.Equal(TextWrapping.Wrap, Find<TextBlock>(window, "OutfitSummary").TextWrapping);
        Assert.Equal(140, Find<Grid>(window, "Inspector").ColumnDefinitions[0].Width.Value);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_forks_window_has_room_for_its_longest_button_and_a_short_note()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new ForksWindow(editor, launcherFolders: []) { Width = 840, Height = 440 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var button = window.FindControl<Button>("LauncherButton")!;
                Assert.Equal(126, ((Control)button.Parent!).Bounds.Width);
                var text = button.GetVisualDescendants().OfType<TextBlock>().First();
                var room = button.Bounds.Width - button.Padding.Left - button.Padding.Right - button.BorderThickness.Left - button.BorderThickness.Right;
                Assert.True(text.DesiredSize.Width <= room, $"{text.DesiredSize.Width} of {room}");

                var note = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.StartsWith("Download", StringComparison.Ordinal) == true);
                Assert.True(note.Bounds.Height < 36, "the note takes one or two lines");
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }
}
