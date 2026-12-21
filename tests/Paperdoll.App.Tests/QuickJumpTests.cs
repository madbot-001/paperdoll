using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

public class QuickJumpTests
{
    private static QuickJumpWindow OpenPalette(MainWindow window)
    {
        var dialog = (QuickJumpWindow)typeof(MainWindow)
            .GetMethod("MakeQuickJumpWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [true])!;
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static TextBox QueryBox(QuickJumpWindow dialog) => dialog.FindControl<TextBox>("QueryBox")!;

    private static ListBox ResultsList(QuickJumpWindow dialog) => dialog.FindControl<ListBox>("ResultsList")!;

    private static void TypeQuery(QuickJumpWindow dialog, string text)
    {
        QueryBox(dialog).Text = text;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(QuickJumpWindow dialog, Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        QueryBox(dialog).RaiseEvent(args);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Ranking_prefers_exact_prefix_over_word_start_over_substring_over_id_match_and_caps_results()
    {
        static void NoOp() { }

        var items = new List<QuickJumpItem>
        {
            new("Unrelated Title", "Wardrobe › Head", QuickJumpKind.WardrobeItem, NoOp, SearchId: "ClothingScarHat", MinQueryLength: 2),
            new("Mascarade", "Markings › Head › Hair", QuickJumpKind.Marking, NoOp, SearchId: "Mask", MinQueryLength: 1),
            new("Long scarf", "Wardrobe › Neck", QuickJumpKind.WardrobeItem, NoOp, SearchId: "ClothingNeckScarf", MinQueryLength: 2),
            new("Scarred cheek", "Markings › Head › Face", QuickJumpKind.Marking, NoOp, SearchId: "Face1", MinQueryLength: 1),
            new("Scar", "Markings › Torso › Chest", QuickJumpKind.Marking, NoOp, SearchId: "Scar", MinQueryLength: 1),
        };

        var matches = QuickJumpMatcher.Match(items, "scar");

        Assert.Equal(
            ["Scar", "Scarred cheek", "Long scarf", "Mascarade", "Unrelated Title"],
            matches.Select(m => m.Title).ToList());

        // Capped cleanly at DefaultMaxResults even on huge catalogs.
        var many = Enumerable.Range(0, 2500)
            .Select(i => new QuickJumpItem($"Cap item {i}", "Wardrobe › Head", QuickJumpKind.WardrobeItem, NoOp, SearchId: $"Cap{i}", MinQueryLength: 2))
            .ToList();
        var capped = QuickJumpMatcher.Match(many, "cap");
        Assert.Equal(QuickJumpMatcher.DefaultMaxResults, capped.Count);
    }

    [Fact]
    public void Empty_query_shows_tabs_and_actions_without_flooding_thousands_of_wardrobe_items()
    {
        static void NoOp() { }

        var items = new List<QuickJumpItem>
        {
            new("Appearance", "Current tab", QuickJumpKind.Tab, NoOp, SearchId: "Appearance", MinQueryLength: 0),
            new("Markings", "Switch tab", QuickJumpKind.Tab, NoOp, SearchId: "Markings", MinQueryLength: 0),
            new("Save", "File › Save (Ctrl+S)", QuickJumpKind.Action, NoOp, MinQueryLength: 0),
            new("Scar", "Markings › Torso › Chest", QuickJumpKind.Marking, NoOp, SearchId: "Scar", MinQueryLength: 1),
        };
        for (var i = 0; i < 2500; i++)
            items.Add(new QuickJumpItem($"Jumpsuit {i}", "Wardrobe › Jumpsuit", QuickJumpKind.WardrobeItem, NoOp, SearchId: $"Suit{i}", MinQueryLength: 2));

        var empty = QuickJumpMatcher.Match(items, "");
        Assert.Equal(["Appearance", "Markings", "Save"], empty.Select(i => i.Title).ToList());
        Assert.DoesNotContain(empty, i => i.Kind == QuickJumpKind.WardrobeItem);

        // Single character still holds back wardrobe items, while finding markings.
        var oneChar = QuickJumpMatcher.Match(items, "s");
        Assert.Contains(oneChar, i => i.Title == "Scar");
        Assert.DoesNotContain(oneChar, i => i.Kind == QuickJumpKind.WardrobeItem);

        // Two or more characters include wardrobe items, capped cleanly.
        var twoChars = QuickJumpMatcher.Match(items, "ju");
        Assert.Equal(QuickJumpMatcher.DefaultMaxResults, twoChars.Count);
        Assert.All(twoChars, i => Assert.Equal(QuickJumpKind.WardrobeItem, i.Kind));
    }

    [Fact]
    public Task Ctrl_K_hotkey_is_wired_on_MainMenu_under_Edit() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var editMenu = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>()
            .Single(m => m.Header as string == "_Edit");
        var jump = editMenu.Items.OfType<MenuItem>()
            .Single(i => i.Header as string == "_Jump to...");

        var ctrlK = KeyGesture.Parse("Ctrl+K");
        Assert.Equal(ctrlK, jump.InputGesture);
        Assert.Equal(ctrlK, jump.HotKey);
        Assert.True(jump.IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Jumping_to_a_tab_switches_the_active_tab_and_Enter_executes_and_closes() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        Assert.Equal(EditorTab.Appearance, window.ShownTab);

        var dialog = OpenPalette(window);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;

        TypeQuery(dialog, "Markings");
        Assert.Equal("Markings", dialog.ShownItems[0].Title);

        Press(dialog, Key.Enter);

        Assert.True(closed);
        Assert.Equal(EditorTab.Markings, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Escape_closes_without_changing_state_and_arrows_keep_focus_in_search_box() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        Assert.Equal(EditorTab.Appearance, window.ShownTab);

        var dialog = OpenPalette(window);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;

        Assert.True(QueryBox(dialog).IsFocused);
        Assert.Equal(0, ResultsList(dialog).SelectedIndex);

        Press(dialog, Key.Down);
        Assert.Equal(1, ResultsList(dialog).SelectedIndex);
        Assert.True(QueryBox(dialog).IsFocused);

        Press(dialog, Key.Up);
        Assert.Equal(0, ResultsList(dialog).SelectedIndex);
        Assert.True(QueryBox(dialog).IsFocused);

        Press(dialog, Key.Escape);

        Assert.True(closed);
        Assert.Null(dialog.ChosenItem);
        Assert.Equal(EditorTab.Appearance, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Double_clicking_a_row_executes_and_closes() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        var dialog = OpenPalette(window);
        var closed = false;
        dialog.Closed += (_, _) => closed = true;

        TypeQuery(dialog, "Jobs");
        Assert.Equal("Jobs", dialog.ShownItems[0].Title);
        var list = ResultsList(dialog);
        var pointer = new Pointer(0, PointerType.Mouse, true);
        var release = new PointerReleasedEventArgs(list, pointer, dialog, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
        list.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
        Dispatcher.UIThread.RunJobs();

        Assert.True(closed);
        Assert.Equal(EditorTab.Jobs, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Jumping_to_species_and_marking_navigates_cleanly() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        // Species jump opens the species picker on Lizard and previews it without changing the character yet.
        var speciesDialog = OpenPalette(window);
        TypeQuery(speciesDialog, "Lizard");
        Assert.Equal(QuickJumpKind.Species, speciesDialog.ShownItems[0].Kind);
        Press(speciesDialog, Key.Enter);

        Assert.Equal(EditorTab.Appearance, window.ShownTab);
        Assert.True(window.PickingSpecies);
        Assert.Equal("Lizard", editor.TrialSpecies);

        // Marking jump opens Markings on Torso › Chest and filters/selects Scar.
        var markingDialog = OpenPalette(window);
        TypeQuery(markingDialog, "Scar");
        Assert.Equal(QuickJumpKind.Marking, markingDialog.ShownItems[0].Kind);
        Assert.Contains("Torso", markingDialog.ShownItems[0].Subtitle);
        Press(markingDialog, Key.Enter);

        Assert.Equal(EditorTab.Markings, window.ShownTab);
        Assert.Equal("Scar", window.FindControl<TextBox>("MarkingFilter")!.Text);
        var rows = window.FindControl<DataGrid>("MarkingGrid")!.ItemsSource!.Cast<MarkingRow>().ToList();
        Assert.Single(rows);
        Assert.Equal("Scar", rows[0].Id);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Jumping_to_job_and_trait_navigates_cleanly() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        // Job jump sets PreviewJob and opens Jobs tab with that row selected.
        var jobDialog = OpenPalette(window);
        TypeQuery(jobDialog, "Passenger");
        Assert.Equal(QuickJumpKind.Job, jobDialog.ShownItems[0].Kind);
        Press(jobDialog, Key.Enter);

        Assert.Equal("Passenger", editor.PreviewJob);
        Assert.Equal(EditorTab.Jobs, window.ShownTab);
        var selectedJob = window.FindControl<DataGrid>("JobGrid")!.SelectedItem as JobRow;
        Assert.NotNull(selectedJob);
        Assert.Equal("Passenger", selectedJob.Id);

        // Trait jump switches to Traits tab on that trait's category.
        var traitDialog = OpenPalette(window);
        TypeQuery(traitDialog, "Stutter");
        Assert.Equal(QuickJumpKind.Trait, traitDialog.ShownItems[0].Kind);
        Press(traitDialog, Key.Enter);

        Assert.Equal(EditorTab.Traits, window.ShownTab);
        var breadcrumbs = window.FindControl<WrapPanel>("Breadcrumbs")!
            .GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Traits", breadcrumbs);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Wardrobe_items_require_two_characters_and_open_Wardrobe_in_All_slots() => TabTests.OnWindow(TestForks.W, (window, _) =>
    {
        var dialog = OpenPalette(window);
        try
        {
            // Initial empty query has no wardrobe items.
            Assert.DoesNotContain(dialog.ShownItems, i => i.Kind == QuickJumpKind.WardrobeItem);

            // 1 character still does not include wardrobe items.
            TypeQuery(dialog, "s");
            Assert.DoesNotContain(dialog.ShownItems, i => i.Kind == QuickJumpKind.WardrobeItem);

            // 2+ characters match wardrobe items.
            TypeQuery(dialog, "scarf");
            Assert.Contains(dialog.ShownItems, i => i.Kind == QuickJumpKind.WardrobeItem && i.Title.Contains("scarf", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            dialog.Close();
            throw;
        }

        Press(dialog, Key.Enter);

        Assert.True(window.WardrobeOpen);
        Assert.Equal(EditorTab.Wardrobe, window.ShownTab);
        Assert.Contains("scarf", window.FindControl<TextBox>("WardrobeFilter")!.Text!, StringComparison.OrdinalIgnoreCase);
        var inspectorTitle = window.FindControl<TextBlock>("InspectorTitle")!.Text;
        Assert.Equal("Wardrobe: All slots", inspectorTitle);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Pending_typing_is_committed_before_opening_quick_jump() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        editor.Edit(f => f.Name = "Initial Name");
        window.ShowTab(EditorTab.Appearance);
        Dispatcher.UIThread.RunJobs();

        var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == "Initial Name");
        box.Focus();
        Dispatcher.UIThread.RunJobs();
        box.Text = "Committed Name";

        var dialog = OpenPalette(window);
        try
        {
            Assert.Equal("Committed Name", editor.File!.Name);
        }
        finally
        {
            dialog.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Works_cleanly_when_no_fork_is_loaded()
    {
        var ct = TestContext.Current.CancellationToken;
        await HeadlessApp.Session.Dispatch(() =>
        {
            // Mark _started so Opening does not try to touch the real fork store.
            var window = new MainWindow { Width = 1100, Height = 720 };
            typeof(MainWindow).GetField("_started", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(window, true);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var dialog = OpenPalette(window);
                try
                {
                    var titles = dialog.ShownItems.Select(i => i.Title).ToList();
                    Assert.Contains("Open...", titles);
                    Assert.Contains("Forks...", titles);
                    Assert.Contains("Match a server...", titles);
                    Assert.DoesNotContain(dialog.ShownItems, i => i.Kind == QuickJumpKind.Tab);

                    // Executing Open... when no fork is loaded does not crash.
                    TypeQuery(dialog, "Open");
                    Press(dialog, Key.Enter);
                }
                finally
                {
                    if (dialog.IsVisible)
                        dialog.Close();
                }
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    [Fact]
    public Task Saved_wardrobe_sets_and_colour_palettes_appear_and_jump_cleanly() => TabTests.OnWindow(TestForks.W, (window, editor) =>
    {
        // Seed saved wardrobe set and colour palette in settings without touching disk.
        var settingsField = typeof(MainWindow).GetField("_settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var current = (AppSettings)settingsField.GetValue(window)!;
        var set = new SavedWardrobeSet("Night Shift", "w", new Dictionary<string, string?> { ["head"] = "ClothingHeadCap" });
        var palette = new SavedColorPalette("Ocean", ["#225588", "#66AACC"]);
        settingsField.SetValue(window, current with { WardrobeSets = [set], ColorPalettes = [palette] });

        // Palette jump switches to Appearance and reports its colours in the status bar.
        window.ShowTab(EditorTab.Jobs);
        var paletteDialog = OpenPalette(window);
        TypeQuery(paletteDialog, "Ocean");
        Assert.Equal(QuickJumpKind.ColorPalette, paletteDialog.ShownItems[0].Kind);
        Press(paletteDialog, Key.Enter);

        Assert.Equal(EditorTab.Appearance, window.ShownTab);
        Assert.Contains("Ocean", window.FindControl<TextBlock>("StatusText")!.Text!);

        // Saved wardrobe set jump opens Wardrobe and applies the set.
        var setDialog = OpenPalette(window);
        TypeQuery(setDialog, "Night Shift");
        Assert.Equal(QuickJumpKind.WardrobeSet, setDialog.ShownItems[0].Kind);
        Press(setDialog, Key.Enter);
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.WardrobeOpen);
        Assert.Equal(EditorTab.Wardrobe, window.ShownTab);
        Assert.Equal("ClothingHeadCap", editor.DressUp.GetValueOrDefault("head"));
        return Task.CompletedTask;
    });
}
