using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Rendering;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

// What the eye is drawn to, what the keyboard reaches, and which buttons do nothing yet.
public class KeyboardAndContrastTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static Color ColourOf(IBrush? brush) => ((ISolidColorBrush)brush!).Color;

    // Runs a test on a window shown headless, closing it after.
    private static async Task OnShown<T>(Func<T> create, Action<T> test) where T : Window
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = create();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                test(window);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    private static Border Face(Button button) => button.GetVisualDescendants().OfType<Border>().First(b => b.Name == "face");

    // WCAG relative luminance of an sRGB colour.
    private static double Luminance(double r, double g, double b)
    {
        static double Lin(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(r / 255) + 0.7152 * Lin(g / 255) + 0.0722 * Lin(b / 255);
    }

    [Fact]
    public Task Placeholder_text_is_legible_on_the_input_colour() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowTab(Jobs);
        Dispatcher.UIThread.RunJobs();

        var hint = Find<TextBox>(window, "JobFilter").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "placeholder");
        Assert.Equal("Filter jobs", hint.Text);
        // As drawn: the text colour faded by the opacity over the box's own.
        var text = ColourOf(hint.Foreground);
        var box = ColourOf(Find<TextBox>(window, "JobFilter").Background);
        double Mix(byte over, byte under) => over * hint.Opacity + under * (1 - hint.Opacity);
        var seen = Luminance(Mix(text.R, box.R), Mix(text.G, box.G), Mix(text.B, box.B));
        var ratio = (seen + 0.05) / (Luminance(box.R, box.G, box.B) + 0.05);
        Assert.True(ratio >= 3.9, $"contrast {ratio:0.00}:1");
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_main_action_of_each_dialog_is_drawn_in_the_selection_blue()
    {
        await OnShown(() => new ShareWindow(), window =>
        {
            var save = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Save as PNG...");
            Assert.Equal(Color.Parse("#2F5F91"), ColourOf(Face(save).Background));
            var copy = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Copy picture");
            Assert.NotEqual(Color.Parse("#2F5F91"), ColourOf(Face(copy).Background));
        });
        await using var editor = new FakeServers().Session();
        await OnShown(() => new ForksWindow(editor, initialTab: ForksTab.Servers), window => Assert.Contains("primary", window.FindControl<Button>("MatchButton")!.Classes));
        await OnShown(() => new SourceWindow(null), window => Assert.Contains("primary", window.FindControl<Button>("ContinueButton")!.Classes));
    }

    [Fact]
    public async Task The_main_action_of_the_species_table_is_the_primary_button() =>
        await TabTests.OnWindow(TestForks.A, (window, _) =>
        {
            Assert.Contains("primary", Find<Button>(window, "UseSpeciesButton").Classes);
            return Task.CompletedTask;
        });

    [Fact]
    public async Task A_button_reached_by_the_keyboard_shows_a_blue_edge_the_mouse_alone_does_not_draw()
    {
        await using var editor = new FakeServers().Session();
        await OnShown(() => new ForksWindow(editor, initialTab: ForksTab.Servers), window =>
        {
            var close = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Close");
            close.Focus(NavigationMethod.Pointer);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(Color.Parse("#5C86B8"), ColourOf(Face(close).BorderBrush));
            // Focus has to move off it and back for the way it arrives to change.
            window.FindControl<TextBox>("FilterBox")!.Focus();
            close.Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Color.Parse("#5C86B8"), ColourOf(Face(close).BorderBrush));
        });
    }

    [Fact]
    public Task A_tab_reached_by_the_keyboard_shows_a_blue_edge() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var tab = Find<Controls.TabStripPanel>(window, "TabStrip").Children.OfType<RadioButton>().First(b => b.IsChecked != true);
        tab.Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        var edge = tab.GetVisualDescendants().OfType<Border>().First(b => b.Name == "tab");
        Assert.Equal(Color.Parse("#5C86B8"), ColourOf(edge.BorderBrush));
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_organ_lists_its_layers_as_links_with_their_names_in_the_label_column() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowPart("Torso");
        Dispatcher.UIThread.RunJobs();

        var links = TabTests.InPage<Button>(window).Where(b => b.Classes.Contains("link")).ToList();
        Assert.Contains(links, _ => true);
        Assert.All(links, l => Assert.Equal(0, Grid.GetColumn((Control)l.Parent!)));
        // Drawn in the link blue, not the label grey around it.
        Assert.All(links, l => Assert.Equal(Color.Parse("#7FA3CC"), ColourOf(l.GetVisualDescendants().OfType<TextBlock>().First().Foreground)));
        // No row is left with an empty name column.
        Assert.DoesNotContain(TabTests.InPage<Border>(window).Where(b => b.Classes.Contains("label")), b => b.Child is TextBlock { Text: "" });

        var title = Find<TextBlock>(window, "InspectorTitle").Text;
        links[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(title, Find<TextBlock>(window, "InspectorTitle").Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_traits_page_lists_its_categories_as_links_too() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        window.ShowPart("Traits");
        Dispatcher.UIThread.RunJobs();
        LinksAndNoEmptyNames(window);
        return Task.CompletedTask;
    });

    // Delta-V has loadout groups; the made-up forks have none.
    [Fact]
    public async Task The_outfit_page_lists_its_loadout_groups_as_links_too()
    {
        var store = Environment.GetEnvironmentVariable("PAPERDOLL_STORE");
        Assert.SkipWhen(store == null, "Set PAPERDOLL_STORE to a store with Delta-V to drive the window.");
        var ct = TestContext.Current.CancellationToken;
        await using var editor = await Core.Editing.EditorSession.OpenAsync(store, ct);
        await editor.LoadForkAsync(Core.Forks.KnownForks.Find("deltav")!, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.PreviewJob = "Janitor";
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            window.ShowPart("Outfit");
            Dispatcher.UIThread.RunJobs();
            LinksAndNoEmptyNames(window);
            window.Close();
            return true;
        }, ct);
    }

    private static void LinksAndNoEmptyNames(MainWindow window)
    {
        Assert.Contains(TabTests.InPage<Button>(window), b => b.Classes.Contains("link"));
        Assert.DoesNotContain(TabTests.InPage<Button>(window), b => b.Classes.Contains("crumb"));
        Assert.DoesNotContain(TabTests.InPage<Border>(window).Where(b => b.Classes.Contains("label")), b => b.Child is TextBlock { Text: "" });
    }

    [Fact]
    public Task Buttons_that_act_on_the_chosen_row_wait_for_one() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        window.ShowTab(Jobs);
        Dispatcher.UIThread.RunJobs();
        var grid = Find<DataGrid>(window, "JobGrid");
        grid.SelectedItem = null;
        var buttons = Find<StackPanel>(window, "JobActions").Children.OfType<Button>().ToList();
        Assert.Equal(5, buttons.Count);
        Assert.All(buttons, b => Assert.False(b.IsEnabled));
        grid.SelectedItem = grid.ItemsSource!.Cast<object>().First();
        Dispatcher.UIThread.RunJobs();
        Assert.All(buttons, b => Assert.True(b.IsEnabled));

        window.ShowTab(Traits);
        Dispatcher.UIThread.RunJobs();
        var traits = Find<DataGrid>(window, "TraitGrid");
        traits.SelectedItem = null;
        Assert.False(Find<Button>(window, "PickTraitButton").IsEnabled);
        traits.SelectedItem = traits.ItemsSource!.Cast<object>().First();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Button>(window, "PickTraitButton").IsEnabled);

        window.ShowTab(Markings);
        window.ShowPart("Torso/Chest");
        Dispatcher.UIThread.RunJobs();
        // The table's own selection, in the table view.
        Find<Button>(window, "MarkingsListButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var markings = Find<DataGrid>(window, "MarkingGrid");
        // The test fork has none to pick from here, so the table is given one.
        markings.ItemsSource = new List<MarkingRow> { new("Scar", "Scar", "Chest", 1, "", "", "", "", "Torso", "Chest") };
        markings.SelectedItem = null;
        Assert.False(Find<Button>(window, "AddMarkingButton").IsEnabled);
        markings.SelectedItem = markings.ItemsSource!.Cast<object>().First();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Button>(window, "AddMarkingButton").IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_species_button_waits_for_a_species() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        window.ShowSpeciesPicker();
        // The table's own selection, in the table view.
        Find<Button>(window, "SpeciesListButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var grid = Find<DataGrid>(window, "SpeciesGrid");
        grid.SelectedItem = null;
        Assert.False(Find<Button>(window, "UseSpeciesButton").IsEnabled);
        grid.SelectedItem = grid.ItemsSource!.Cast<object>().First();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Button>(window, "UseSpeciesButton").IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Escape_closes_the_dialogs_that_only_close()
    {
        await using var editor = TestForks.Session();
        await using var servers = new FakeServers().Session();
        var windows = new Func<Window>[] { () => new AboutWindow(), () => new ForksWindow(servers, initialTab: ForksTab.Servers), () => new ShareWindow(), () => new FilesWindow(editor, "a", "b", () => { }), () => new ForksWindow(editor) };
        foreach (var create in windows)
        {
            var closed = false;
            string? name = null;
            await OnShown(() =>
            {
                var window = create();
                name = window.GetType().Name;
                window.Closed += (_, _) => closed = true;
                return window;
            }, w => w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null));
            Assert.True(closed, $"{name} stayed open");
        }
    }

    [Fact]
    public async Task Enter_is_Open_on_the_Forks_tab_and_Match_on_the_Match_a_server_tab()
    {
        await using var editor = new FakeServers().Session();
        await OnShown(() => new ForksWindow(editor), w =>
        {
            Assert.True(w.FindControl<Button>("OpenButton")!.IsDefault);
            Assert.False(w.FindControl<Button>("MatchButton")!.IsDefault);
        });
        await OnShown(() => new ForksWindow(editor, initialTab: ForksTab.Servers), w =>
        {
            Assert.True(w.FindControl<Button>("MatchButton")!.IsDefault);
            Assert.False(w.FindControl<Button>("OpenButton")!.IsDefault);
        });
    }

    [Fact]
    public async Task Double_clicking_a_fork_opens_it_like_the_Open_button()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        var choice = await HeadlessApp.Session.Dispatch(async () =>
        {
            var owner = new Window();
            owner.Show();
            var window = new ForksWindow(editor) { Width = 800, Height = 440 };
            var shown = window.ShowDialog<ForksResult?>(owner);
            var grid = window.FindControl<DataGrid>("ForkGrid")!;
            DemoRoomTests.WaitFor(() => grid.ItemsSource != null);
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().First(r => r.Fork.Id == "upstream");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var row = grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => r.IsVisible && r.DataContext == grid.SelectedItem);

            var pointer = new Avalonia.Input.Pointer(0, PointerType.Mouse, true);
            var release = new PointerReleasedEventArgs(grid, pointer, window, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
            row.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
            DemoRoomTests.WaitFor(() => shown.IsCompleted);
            owner.Close();
            return await shown;
        }, ct);
        Assert.Equal("upstream", choice?.Fork?.Fork.Id);
        Assert.False(choice!.Fork!.Update);
        Assert.Null(choice.Server);
    }

    private static Direction Facing(MainWindow window) =>
        (Direction)typeof(MainWindow).GetField("_direction", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    [Fact]
    public Task The_facings_are_buttons_and_the_square_brackets_step_through_them() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var cells = Find<StackPanel>(window, "FacingStrip").Children.OfType<Button>().ToList();
        Assert.Equal(4, cells.Count);
        Assert.All(cells, c => Assert.True(c.Focusable));

        cells[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(Direction.East, Facing(window));
        Assert.Contains("chosen", cells[2].Classes);
        Assert.DoesNotContain("chosen", cells[0].Classes);

        window.KeyPress(Key.OemCloseBrackets, RawInputModifiers.None, PhysicalKey.BracketRight, "]");
        Assert.Equal(Direction.West, Facing(window));
        window.KeyPress(Key.OemCloseBrackets, RawInputModifiers.None, PhysicalKey.BracketRight, "]");
        Assert.Equal(Direction.South, Facing(window));
        window.KeyPress(Key.OemOpenBrackets, RawInputModifiers.None, PhysicalKey.BracketLeft, "[");
        Assert.Equal(Direction.West, Facing(window));
        Assert.Contains("chosen", cells[3].Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_bracket_typed_in_a_text_box_does_not_turn_the_character() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var name = TabTests.InPage<TextBox>(window).First();
        name.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.OemCloseBrackets, RawInputModifiers.None, PhysicalKey.BracketRight, "]");
        Assert.Equal(Direction.South, Facing(window));
        return Task.CompletedTask;
    });
}
