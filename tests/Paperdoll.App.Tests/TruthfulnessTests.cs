using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.App.Preview;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;
using SkiaSharp;

namespace Paperdoll.App.Tests;

// What the window says matches the character and the rest of the app, and pixel art stays sharp.
public class TruthfulnessTests
{
    private static IEnumerable<string?> Texts(MainWindow window) =>
        TabTests.InPage<TextBlock>(window).Select(t => t.Text);

    [Fact]
    public Task The_Format_row_says_version_2_for_a_new_model_character() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowTechnicalDetails = true;
        Assert.Contains("Version 2, new appearance model", Texts(window));
        Assert.DoesNotContain("Version 1, old appearance model", Texts(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Format_row_says_version_1_for_an_old_model_character() => TabTests.OnWindow(TestForks.D, (window, _) =>
    {
        // The Format row is a technical detail.
        window.ShowTechnicalDetails = true;
        Assert.Contains("Version 1, old appearance model", Texts(window));
        Assert.DoesNotContain("Version 2, new appearance model", Texts(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Floor_box_names_the_floors_as_the_share_window_does() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var names = window.FindControl<ComboBox>("FloorBox")!.Items.OfType<ComboBoxItem>().Select(i => i.Content).ToList();
        Assert.Equal(["Flat colour", "Station floor", "Demo room"], names);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_share_window_names_its_backgrounds_the_same_way()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new ShareWindow();
            var names = new[] { "FloorButton", "PlainButton", "TransparentButton", "RoomButton" }
                .Select(n => window.FindControl<RadioButton>(n)!.Content).ToList();
            Assert.Equal(["Station floor", "Flat colour", "Transparent", "Demo room"], names);
            return true;
        }, ct);
    }

    [Fact]
    public async Task The_about_window_points_to_the_Credits_tab()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new AboutWindow();
            Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Credits tab") == true);
            Assert.DoesNotContain(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("credits pane") == true);
            return true;
        }, ct);
    }

    [Fact]
    public Task A_marking_page_draws_its_picture_without_smoothing() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        TabTests.Apply(window, s => s.AddMarking("Torso", "Chest", "Scar"));
        window.ShowPart("Torso/Chest/0");
        Dispatcher.UIThread.RunJobs();

        var pictures = TabTests.InPage<Image>(window).Where(i => i.Source != null).ToList();
        Assert.NotEmpty(pictures);
        Assert.All(pictures, i => Assert.Equal(BitmapInterpolationMode.None, Avalonia.Media.RenderOptions.GetBitmapInterpolationMode(i)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_colour_pop_up_hides_Recent_until_there_is_a_colour_to_show() => TabTests.OnWindow(TestForks.D, (window, _) =>
    {
        // The hair colour on the Appearance page opens the pop-up.
        TabTests.Apply(window, s => s.AddMarking("Hair", "Hair", "HairShort"));
        window.ShowTab(EditorTab.Appearance);
        Dispatcher.UIThread.RunJobs();

        var swatch = TabTests.InPage<Button>(window).First(b => b.Flyout != null);
        var flyout = (Flyout)swatch.Flyout!;
        flyout.ShowAt(swatch);
        Dispatcher.UIThread.RunJobs();
        try
        {
            var row = ((Control)flyout.Content!).GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == "Recent").Parent!;
            var chips = ((Panel)row).Children.OfType<WrapPanel>().Single().Children.Count;
            Assert.Equal(chips > 0, ((Control)row).IsVisible);
        }
        finally
        {
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }
        return Task.CompletedTask;
    });
}
