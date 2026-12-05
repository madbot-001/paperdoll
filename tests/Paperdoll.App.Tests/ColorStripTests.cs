using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

// Run alone: Recent is one list for the whole app.
[Collection(nameof(OwnFolder))]
public class ColorStripTests
{
    private static ColorSliders Block(MainWindow window, string key) =>
        TabTests.InPage<ColorSliders>(window).Single(c => c.Key == key);

    // The strip's row: the label and the chips.
    private static Panel Row(ColorSliders block, string label) =>
        (Panel)block.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == label).Parent!;

    private static List<Button> Chips(ColorSliders block, string label) =>
        Row(block, label).Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToList();

    private static List<string?> Tips(IEnumerable<Button> chips) => chips.Select(c => ToolTip.GetTip(c) as string).ToList();

    private static void Enter(MainWindow window, TextBox box, string text)
    {
        TabTests.Type(box, text);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task The_sliders_list_the_skin_eyes_and_marking_colours_of_the_character() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        TabTests.Apply(window, s => s.SetEyes(Rgba.Parse("#336699")));
        TabTests.Apply(window, s => s.AddMarking("Torso", "Chest", "Scar"));
        Dispatcher.UIThread.RunJobs();

        var tips = Tips(Chips(Block(window, "eyes"), "Character"));

        Assert.StartsWith("Skin #", tips[0]);
        Assert.Equal("Eyes #336699", tips[1]);
        Assert.True(Row(Block(window, "eyes"), "Character").IsVisible);
        // Each colour once.
        Assert.Equal(tips.Count, tips.Select(t => t![^7..]).Distinct().Count());
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_committed_hex_goes_to_Recent_and_into_the_characters_colours() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var eyes = Block(window, "eyes");

        Enter(window, eyes.HexBox, "#12AB34");

        Assert.Equal("#12AB34", ColorPicker.RecentColors[0].ToHex()[..7]);
        eyes = Block(window, "eyes");
        Assert.Contains("#12AB34", Tips(Chips(eyes, "Recent")));
        Assert.Contains("Eyes #12AB34", Tips(Chips(eyes, "Character")));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Minus_and_plus_commit_to_Recent_at_once() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        TabTests.Apply(window, s => s.SetEyes(Rgba.Parse("#336699")));
        ColorPicker.Remember(Rgba.Parse("#010203"));

        Block(window, "eyes").Rows[2].Minus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(editor.Look!.EyeColor.ToHex(), ColorPicker.RecentColors[0].ToHex());
        Assert.NotEqual("#010203", ColorPicker.RecentColors[0].ToHex()[..7]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Clicking_a_chip_gives_the_field_that_colour_and_a_colour_is_in_Recent_once() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        TabTests.Apply(window, s => s.SetEyes(Rgba.Parse("#336699")));
        var skin = editor.Look!.SkinColor;
        var chips = Chips(Block(window, "eyes"), "Character");
        Assert.StartsWith("Skin", ToolTip.GetTip(chips[0]) as string);

        chips[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(skin.ToHex()[..7], editor.Look!.EyeColor.ToHex()[..7]);
        // The same colour taken again moves up instead of being listed twice.
        Enter(window, Block(window, "eyes").HexBox, skin.ToHex()[..7]);
        Assert.Single(ColorPicker.RecentColors, c => c.ToHex()[..7] == skin.ToHex()[..7]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_pop_up_has_the_same_strips_and_adds_only_the_colour_it_closes_on() => TabTests.OnWindow(TestForks.D, (window, editor) =>
    {
        // The hair colour on the Appearance page has the pop-up; the marking page has its sliders in place.
        TabTests.Apply(window, s => s.AddMarking("Hair", "Hair", "HairShort"));
        window.ShowTab(EditorTab.Appearance);
        Dispatcher.UIThread.RunJobs();

        var swatch = TabTests.InPage<Button>(window).First(b => b.Flyout != null);
        var flyout = (Flyout)swatch.Flyout!;
        flyout.ShowAt(swatch);
        Dispatcher.UIThread.RunJobs();
        try
        {
            var block = ((Control)flyout.Content!).GetVisualDescendants().OfType<ColorSliders>().Single();
            Assert.False(block.RemembersCommits);
            Assert.Equal(2, ((Control)flyout.Content!).GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text is "Character" or "Recent"));
            Assert.StartsWith("Skin #", ToolTip.GetTip(Chips(block, "Character")[0]) as string);
        }
        finally
        {
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }
        return Task.CompletedTask;
    });
}
