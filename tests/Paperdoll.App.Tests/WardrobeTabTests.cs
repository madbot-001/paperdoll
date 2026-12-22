using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;
using static Paperdoll.App.Tests.TabTests;

namespace Paperdoll.App.Tests;

/// <summary>Trying clothing on in the Wardrobe tab, on made-up fork "w".</summary>
public partial class WardrobeTabTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static void PressWardrobe(MainWindow window)
    {
        Find<Button>(window, "WardrobeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    // A window with dress-up switched on from the toolbar, where the fork has clothes to wear.
    private static Task OnWindow(Core.Forks.ForkInfo fork, Func<MainWindow, Core.Editing.EditorSession, Task> test) =>
        TabTests.OnWindow(fork, (window, editor) =>
        {
            // These tests drive the table, which the pictures replace by default.
            Find<Button>(window, "WardrobeListButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Find<Button>(window, "WardrobeButton").IsEnabled)
                PressWardrobe(window);
            return test(window, editor);
        });

    private static TreeView Explorer(MainWindow window) => Find<TreeView>(window, "Explorer");

    private static string HeaderText(TreeViewItem item) =>
        string.Join(" ", ((Panel)item.Header!).Children.OfType<TextBlock>().Select(t => t.Text));

    private static List<string> SideRows(MainWindow window) => Explorer(window).Items.OfType<TreeViewItem>().Select(HeaderText).ToList();

    // Opens the Wardrobe tab on a slot, as clicking its row in the side list does. Downloads start
    // without the pause the window leaves for arrowing down the list.
    private static void OpenSlot(MainWindow window, string name)
    {
        SetPause(window, _ => Task.CompletedTask);
        window.ShowTab(Wardrobe);
        Explorer(window).SelectedItem = Explorer(window).Items.OfType<TreeViewItem>().First(i => HeaderText(i).StartsWith(name + " ", StringComparison.Ordinal));
        Dispatcher.UIThread.RunJobs();
    }

    private static void SetPause(MainWindow window, Func<CancellationToken, Task> pause) =>
        typeof(MainWindow).GetField("_downloadPause", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, pause);

    // Lets downloads released by the test run to their end.
    private static void Settle()
    {
        for (var i = 0; i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Dispatcher.UIThread.RunJobs();
    }

    // The note the strip shows for the open slot.
    private static bool NoteShown(MainWindow window, string start) =>
        Find<TextBlock>(window, "WardrobeStripNote") is { IsVisible: true } note && note.Text?.StartsWith(start, StringComparison.Ordinal) == true;

    private static Button StripButton(MainWindow window, string name) => Find<Button>(window, name);

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static CheckBox WardrobeBox(MainWindow window) => Find<CheckBox>(window, "WardrobeBox");

    private static DataGrid Grid(MainWindow window) => Find<DataGrid>(window, "WardrobeGrid");

    private static List<WardrobeRow> Rows(MainWindow window) => Grid(window).ItemsSource!.Cast<WardrobeRow>().ToList();

    private static void Pick(MainWindow window, string name)
    {
        Grid(window).SelectedItem = Rows(window).First(r => r.Name == name);
        Dispatcher.UIThread.RunJobs();
    }

    private static object? TabTitle(MainWindow window) =>
        Find<TabStripPanel>(window, "TabStrip").Children.OfType<RadioButton>().First(b => (EditorTab)b.Tag! == Wardrobe).Content;

    [Fact]
    public async Task The_wardrobe_takes_the_place_of_every_tab_only_while_it_is_on()
    {
        await TabTests.OnWindow(TestForks.W, (window, editor) =>
        {
            // Off at first: the usual tabs, none of them the Wardrobe.
            Assert.False(editor.DressUpShown);
            Assert.DoesNotContain(Wardrobe, window.TabsShown);
            Assert.Contains(Loadout, window.TabsShown);
            window.ShowTab(Loadout);

            PressWardrobe(window);
            // Source is a tab only with technical details on.
            Assert.Equal([Wardrobe, Credits, Messages], window.TabsShown);
            Assert.Equal(Wardrobe, window.ShownTab);
            Assert.True(EditorTabs.HasSideList(Wardrobe));

            // Off again: the tabs are back, on the one that was open.
            PressWardrobe(window);
            Assert.DoesNotContain(Wardrobe, window.TabsShown);
            Assert.Equal(Loadout, window.ShownTab);
            return Task.CompletedTask;
        });
        await OnWindow(TestForks.A, (window, _) =>
        {
            Assert.DoesNotContain(Loadout, window.TabsShown);
            Assert.DoesNotContain(Wardrobe, window.TabsShown);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task The_Wardrobe_replaces_the_tabs_by_the_windows_state_whatever_the_preview_wears() => OnWindow(TestForks.W, (_, editor) =>
    {
        editor.DressUpShown = true;
        Assert.DoesNotContain(Wardrobe, EditorTabs.Visible(editor, technical: false, wardrobeOpen: false));
        Assert.Equal([Wardrobe, Credits, Messages], EditorTabs.Visible(editor, technical: false, wardrobeOpen: true));
        editor.DressUpShown = false;
        Assert.Equal([Wardrobe, Credits, Messages], EditorTabs.Visible(editor, technical: false, wardrobeOpen: true));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_side_list_has_a_row_per_slot_with_what_it_holds() => OnWindow(TestForks.W, (window, _) =>
    {
        window.ShowTab(Wardrobe);

        // All slots first, then a row per slot.
        Assert.Equal(
            ["All slots search every slot", "Head cap", "Neck nothing", "Jumpsuit clerk uniform", "Back nothing"],
            SideRows(window));
        Assert.Equal("Wardrobe: Head", Find<TextBlock>(window, "InspectorTitle").Text);
        Assert.Equal("Dress-up preview (not saved to character)", Find<TextBlock>(window, "WardrobeStripText").Text);
        // The tall banner and the Slot / Wearing block are gone: the page holds nothing above the list.
        Assert.DoesNotContain(InPage<TextBlock>(window), t => t.Text is "Slot" or "Wearing" or "Dress-up preview only");
        Assert.Equal(["From the job (cap)", "Nothing", "cap", "long scarf", "paper hat"], Rows(window).Select(r => r.Name));
        Assert.Equal("From the job (cap)", ((WardrobeRow)Grid(window).SelectedItem!).Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_toolbar_button_opens_and_closes_the_wardrobe_and_leaves_the_outfit_on() => OnWindow(TestForks.W, (window, editor) =>
    {
        var button = Find<Button>(window, "WardrobeButton");
        var file = editor.File!.ToYaml();
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Assert.True(button.IsEnabled);
        Assert.Contains("on", button.Classes);

        // Closed: the tabs are back, and the preview still wears the scarf.
        PressWardrobe(window);
        Assert.DoesNotContain("on", button.Classes);
        Assert.NotEqual(Wardrobe, window.ShownTab);
        Assert.True(editor.DressUpShown);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.True(WardrobeBox(window).IsVisible);
        Assert.True(WardrobeBox(window).IsChecked);

        // Open again: the same scarf, listed in the side list.
        PressWardrobe(window);
        Assert.Contains("on", button.Classes);
        Assert.Equal(Wardrobe, window.ShownTab);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.Contains("Neck long scarf", SideRows(window));
        Assert.DoesNotContain("*", window.Title);
        Assert.Equal(file, editor.File!.ToYaml());
        return Task.CompletedTask;
    });

    [Fact]
    public Task Picking_an_item_keeps_the_list_where_it_was() => OnWindow(TestForks.W, (window, _) =>
    {
        OpenSlot(window, "Head");
        var shown = Grid(window).ItemsSource;

        Pick(window, "long scarf");

        // The same list, with only the changed rows swapped, so it does not go back to its top.
        Assert.Same(shown, Grid(window).ItemsSource);
        Assert.Equal("Yes", Rows(window).Single(r => r.Name == "long scarf").Worn);
        Assert.Equal("", Rows(window)[0].Worn);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_toolbar_button_counts_what_was_tried_on_and_turns_amber() => OnWindow(TestForks.W, (window, _) =>
    {
        var button = Find<Button>(window, "WardrobeButton");
        Assert.Equal("Wardrobe", button.Content);
        Assert.DoesNotContain("overridden", button.Classes);

        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Assert.Equal("Wardrobe (1)", button.Content);
        Assert.Contains("overridden", button.Classes);

        OpenSlot(window, "Head");
        Pick(window, "paper hat");
        Assert.Equal("Wardrobe (2)", button.Content);

        // Off, the count stays: what was tried on is kept.
        PressWardrobe(window);
        Assert.Equal("Wardrobe (2)", button.Content);

        PressWardrobe(window);
        Click(StripButton(window, "ResetToJobButton"));
        Assert.Equal("Wardrobe", button.Content);
        Assert.DoesNotContain("overridden", button.Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_strip_says_the_dress_up_is_not_saved_and_Back_to_editor_keeps_it_on() => OnWindow(TestForks.W, (window, editor) =>
    {
        // The window opens with the Wardrobe open, from the Appearance tab.
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");

        var back = StripButton(window, "WardrobeBackButton");
        Assert.Equal("Back to editor", back.Content);
        Assert.Contains("primary", back.Classes);
        Assert.Contains("banner", Find<Border>(window, "WardrobeStrip").Classes);
        Assert.Contains("warning", Find<TextBlock>(window, "WardrobeStripText").Classes);
        Assert.Equal("Take all off", StripButton(window, "TakeAllOffButton").Content);
        Assert.Equal("Reset to job (1)", StripButton(window, "ResetToJobButton").Content);

        Click(back);

        Assert.False(window.WardrobeOpen);
        Assert.Equal(Appearance, window.ShownTab);
        // The outfit stays on, and the box in the preview header says so.
        Assert.True(editor.DressUpShown);
        Assert.True(editor.HasDressUp);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        var box = WardrobeBox(window);
        Assert.True(box.IsVisible);
        Assert.True(box.IsChecked);
        Assert.True(box.IsEnabled);
        Assert.Equal("Wardrobe", box.Content);
        return Task.CompletedTask;
    });

    // The strip's words and buttons fit the pane at both sizes: side by side when there is room,
    // else the buttons under the words.
    [Theory]
    [InlineData(1100, 720)]
    [InlineData(900, 600)]
    [InlineData(1500, 900)]
    public Task The_strip_shows_all_its_buttons_inside_the_pane(int width, int height) => TabTests.OnWindow(TestForks.W, (window, _) =>
    {
        PressWardrobe(window);
        Dispatcher.UIThread.RunJobs();
        var strip = Find<Border>(window, "WardrobeStrip");
        var buttons = Find<WrapPanel>(window, "WardrobeStripButtons");
        var text = Find<TextBlock>(window, "WardrobeStripText");
        Assert.True(strip.IsEffectivelyVisible);
        var origin = buttons.TranslatePoint(new Avalonia.Point(0, 0), strip)!.Value;
        Assert.True(origin.X >= 0 && origin.X + buttons.Bounds.Width <= strip.Bounds.Width, $"buttons {origin.X}+{buttons.Bounds.Width} in {strip.Bounds.Width}");
        Assert.True(text.Bounds.Width >= text.DesiredSize.Width);
        // One strip row of words and buttons side by side, or the buttons wrapped onto two lines under the words.
        Assert.True(strip.Bounds.Height < 84, $"strip is {strip.Bounds.Height} high");
        return Task.CompletedTask;
    }, width, height);

    [Fact]
    public Task Back_to_editor_returns_to_the_tab_that_was_open_and_the_outfit_stays_on_while_editing() => OnWindow(TestForks.W, (window, editor) =>
    {
        // Open the Wardrobe from Markings, as the toolbar does.
        window.ShowWardrobe(false);
        window.ShowTab(Markings);
        window.ShowWardrobe(true);
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");

        Click(StripButton(window, "WardrobeBackButton"));

        Assert.Equal(Markings, window.ShownTab);
        Assert.True(editor.DressUpShown);
        Assert.True(WardrobeBox(window).IsChecked);
        // Editing the character with the outfit on keeps it on.
        TabTests.Apply(window, s => s.Edit(f => f.Name = "Quiet Person"));
        Assert.True(editor.DressUpShown);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.True(WardrobeBox(window).IsChecked);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Unticking_the_Wardrobe_box_shows_the_job_outfit_and_ticking_it_puts_the_picks_back() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        OpenSlot(window, "Head");
        Pick(window, "Nothing");
        var box = WardrobeBox(window);
        Assert.True(box.IsChecked);

        box.IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        // The job's outfit again, with both picks kept.
        Assert.False(editor.DressUpShown);
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.False(editor.Outfit()!.ContainsKey("neck"));
        Assert.Equal(2, editor.DressUp.Count);
        Assert.True(box.IsVisible);
        Assert.Equal("Reset to job (2)", StripButton(window, "ResetToJobButton").Content);
        // The pictures follow the box.
        Assert.Empty(editor.CastFromOpen().DressUp);

        box.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(editor.DressUpShown);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.False(editor.Outfit()!.ContainsKey("head"));
        Assert.Equal(2, editor.CastFromOpen().DressUp.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Wardrobe_box_is_unavailable_while_clothes_are_off_and_hidden_with_nothing_tried_on() => OnWindow(TestForks.W, (window, editor) =>
    {
        var box = WardrobeBox(window);
        Assert.False(box.IsVisible);
        Assert.Equal("Show clothes tried on in Wardrobe in the preview and pictures (never saved to the character)", ToolTip.GetTip(box));

        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Assert.True(box.IsVisible);
        Assert.True(box.IsEnabled);

        Find<CheckBox>(window, "ClothesBox").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(box.IsVisible);
        Assert.False(box.IsEnabled);
        Assert.True(box.IsChecked);
        Assert.Contains("Clothes are hidden", Find<TextBlock>(window, "WardrobeStripNote").Text);

        Find<CheckBox>(window, "ClothesBox").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(box.IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Trying_an_item_on_with_the_box_unticked_ticks_it_again() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        WardrobeBox(window).IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.DressUpShown);

        OpenSlot(window, "Head");
        Pick(window, "Nothing");

        Assert.True(editor.DressUpShown);
        Assert.True(WardrobeBox(window).IsChecked);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Opening_the_wardrobe_wears_what_was_tried_on_again() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Click(StripButton(window, "WardrobeBackButton"));
        WardrobeBox(window).IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.DressUpShown);

        PressWardrobe(window);

        Assert.True(editor.DressUpShown);
        Assert.True(WardrobeBox(window).IsChecked);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Take_all_off_puts_nothing_in_every_slot_and_Reset_to_job_brings_the_job_back() => OnWindow(TestForks.W, (window, editor) =>
    {
        var file = editor.File!.ToYaml();
        var slots = editor.WardrobeSlots();
        Assert.True(slots.Count > 1);
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);

        Click(StripButton(window, "TakeAllOffButton"));

        Assert.Equal(slots.Order(), editor.DressUp.Keys.Order());
        Assert.All(editor.DressUp.Values, v => Assert.Null(v));
        Assert.Empty(editor.Outfit()!);
        Assert.True(editor.DressUpShown);
        Assert.True(WardrobeBox(window).IsVisible);
        Assert.Equal($"Reset to job ({slots.Count})", StripButton(window, "ResetToJobButton").Content);
        Assert.Equal($"Wardrobe ({slots.Count})", Find<Button>(window, "WardrobeButton").Content);
        Assert.Contains("Head nothing", SideRows(window));
        Assert.Equal(file, editor.File.ToYaml());

        // Then one piece back on, to build an outfit up from nothing.
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Assert.Equal(["neck"], editor.Outfit()!.Keys);

        Click(StripButton(window, "ResetToJobButton"));

        Assert.False(editor.HasDressUp);
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.False(StripButton(window, "ResetToJobButton").IsEnabled);
        Assert.Equal("Reset to job", StripButton(window, "ResetToJobButton").Content);
        Assert.False(WardrobeBox(window).IsVisible);
        // The Wardrobe stays open.
        Assert.True(window.WardrobeOpen);
        Assert.Equal(Wardrobe, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Reset_to_job_leaves_the_box_hidden_after_the_wardrobe_is_closed() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Click(StripButton(window, "WardrobeBackButton"));
        Assert.True(WardrobeBox(window).IsVisible);

        PressWardrobe(window);
        Click(StripButton(window, "ResetToJobButton"));
        Click(StripButton(window, "WardrobeBackButton"));

        Assert.False(WardrobeBox(window).IsVisible);
        Assert.False(editor.Outfit()!.ContainsKey("neck"));
        return Task.CompletedTask;
    });

    private static MenuItem SlotMenuItem(MainWindow window, string slotName, string header)
    {
        var row = Explorer(window).Items.OfType<TreeViewItem>().First(i => HeaderText(i).StartsWith(slotName + " ", StringComparison.Ordinal));
        var menu = ((Panel)row.Header!).ContextMenu!;
        menu.Open((Control)row.Header!);
        Dispatcher.UIThread.RunJobs();
        return menu.Items.OfType<MenuItem>().Single(m => (string?)m.Header == header);
    }

    private static void Choose(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task A_slot_in_the_side_list_has_a_menu_to_reset_it_or_wear_nothing() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        var headRow = Explorer(window).Items.OfType<TreeViewItem>().First(i => HeaderText(i).StartsWith("Head ", StringComparison.Ordinal));
        Assert.Equal(["Reset to job", "Wear nothing"], ((Panel)headRow.Header!).ContextMenu!.Items.OfType<MenuItem>().Select(m => (string?)m.Header));

        // Reset is only for a slot that was changed.
        Assert.False(SlotMenuItem(window, "Head", "Reset to job").IsEnabled);
        Assert.True(SlotMenuItem(window, "Neck", "Reset to job").IsEnabled);

        Choose(SlotMenuItem(window, "Head", "Wear nothing"));
        Assert.Null(editor.DressUp["head"]);
        Assert.False(editor.Outfit()!.ContainsKey("head"));
        Assert.Contains("Head nothing", SideRows(window));
        // The slot that was open is as it was.
        Assert.Equal("Wardrobe: Neck", Find<TextBlock>(window, "InspectorTitle").Text);

        Choose(SlotMenuItem(window, "Head", "Reset to job"));
        Assert.False(editor.DressUp.ContainsKey("head"));
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);

        Choose(SlotMenuItem(window, "Neck", "Reset to job"));
        Assert.False(editor.HasDressUp);
        Assert.False(WardrobeBox(window).IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task In_the_side_list_the_job_item_is_muted_and_an_item_tried_on_is_amber() => OnWindow(TestForks.W, (window, _) =>
    {
        OpenSlot(window, "Neck");
        Pick(window, "long scarf");

        TextBlock Worn(string slot) => ((Panel)Explorer(window).Items.OfType<TreeViewItem>().First(i => HeaderText(i).StartsWith(slot + " ", StringComparison.Ordinal)).Header!)
            .Children.OfType<TextBlock>().Last();

        Assert.Equal("long scarf", Worn("Neck").Text);
        Assert.Contains("warning", Worn("Neck").Classes);
        Assert.Equal(1.0, Worn("Neck").Opacity);
        Assert.Equal("cap", Worn("Head").Text);
        Assert.DoesNotContain("warning", Worn("Head").Classes);
        Assert.Equal(0.6, Worn("Head").Opacity);
        Assert.DoesNotContain(SideRows(window), r => r.Contains("from the job"));
        return Task.CompletedTask;
    });

    // The page takes the height it needs, so the table of items fills the rest of the pane.
    [Fact]
    public Task The_item_table_fills_the_pane_under_a_page_that_keeps_to_its_height() => OnWindow(TestForks.W, (window, _) =>
    {
        OpenSlot(window, "Neck");
        var rows = Find<Grid>(window, "PageArea").RowDefinitions;
        Assert.True(rows[0].Height.IsAuto);
        Assert.True(rows[2].Height.IsStar);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_toolbar_button_is_off_limits_where_nothing_is_worn() => OnWindow(TestForks.A, (window, _) =>
    {
        Assert.False(Find<Button>(window, "WardrobeButton").IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Picking_an_item_puts_it_on_and_marks_the_tab_until_reset() => OnWindow(TestForks.W, (window, editor) =>
    {
        var file = editor.File!.ToYaml();
        OpenSlot(window, "Neck");
        Assert.Equal("Wardrobe", TabTitle(window));

        Pick(window, "long scarf");

        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.Contains("Neck long scarf", SideRows(window));
        Assert.Equal("Wardrobe *", TabTitle(window));
        Assert.Equal("Yes", Rows(window).Single(r => r.Name == "long scarf").Worn);
        // Not a change to the character.
        Assert.DoesNotContain("*", window.Title);
        Assert.Equal(file, editor.File!.ToYaml());

        var reset = StripButton(window, "ResetToJobButton");
        Assert.Equal("Reset to job (1)", reset.Content);
        Assert.True(reset.IsEnabled);
        Click(reset);

        Assert.False(editor.HasDressUp);
        Assert.False(editor.Outfit()!.ContainsKey("neck"));
        Assert.Equal("Wardrobe", TabTitle(window));
        Assert.False(StripButton(window, "ResetToJobButton").IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Nothing_takes_the_job_item_off() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Head");

        Pick(window, "Nothing");

        Assert.False(editor.Outfit()!.ContainsKey("head"));
        Assert.Equal("Head nothing", SideRows(window)[1]);

        Pick(window, "From the job (cap)");
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.False(editor.HasDressUp);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_search_box_filters_the_list_and_keeps_focus() => OnWindow(TestForks.W, (window, _) =>
    {
        OpenSlot(window, "Head");
        var search = Find<TextBox>(window, "WardrobeFilter");

        Type(search, "SCARF");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["From the job (cap)", "Nothing", "long scarf"], Rows(window).Select(r => r.Name));
        Assert.True(search.IsFocused);

        // By id too.
        search.Text = "HeadPaper";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["From the job (cap)", "Nothing", "paper hat"], Rows(window).Select(r => r.Name));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_hat_with_no_picture_for_the_slot_says_so() => OnWindow(TestForks.W, (window, editor) =>
    {
        OpenSlot(window, "Head");

        Pick(window, "paper hat");

        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        Assert.True(NoteShown(window, "No picture of the paper hat for this body, so nothing is drawn."));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_failed_download_leaves_the_slot_and_says_so() => OnWindow(TestForks.W, (window, editor) =>
    {
        ((MemoryForkStore)editor.Store).FetchFails = new HttpRequestException("No network.");
        OpenSlot(window, "Back");

        Pick(window, "tall backpack");

        Assert.False(editor.Outfit()!.ContainsKey("back"));
        Assert.False(editor.HasDressUp);
        Assert.Equal("Wardrobe", TabTitle(window));
        Assert.True(NoteShown(window, "The pictures of the tall backpack could not be downloaded, so the slot is as it was. No network."));
        Assert.Equal("From the job (nothing)", ((WardrobeRow)Grid(window).SelectedItem!).Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Credits_list_the_sprites_of_clothing_tried_on() => OnWindow(TestForks.W, (window, _) =>
    {
        OpenSlot(window, "Back");
        Pick(window, "tall backpack");

        window.ShowTab(Credits);

        Assert.Contains(Find<DataGrid>(window, "CreditsGrid").ItemsSource!.Cast<CreditRow>(), r => r.Rsi == "Clothing/Back/tall.rsi");
        return Task.CompletedTask;
    });

    [Fact]
    public Task Downloads_in_different_slots_each_finish() => OnWindow(TestForks.W, (window, editor) =>
    {
        var store = (MemoryForkStore)editor.Store;
        var hold = store.FetchHold = new TaskCompletionSource();
        OpenSlot(window, "Head");
        Pick(window, "paper hat");
        Assert.True(NoteShown(window, "Downloading the pictures of the paper hat"));

        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        hold.SetResult();
        Settle();

        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        Assert.Equal("ClothingNeckScarf", editor.Outfit()!["neck"]);
        Assert.False(NoteShown(window, "Downloading"));
        return Task.CompletedTask;
    });

    // Types in the description while something the wardrobe is fetching is on its way.
    private static void TypesThroughADownload(MainWindow window, Core.Editing.EditorSession editor, TaskCompletionSource hold)
    {
        window.ShowWardrobe(false);
        window.ShowTab(Description);
        Dispatcher.UIThread.RunJobs();
        var box = InPage<TextBox>(window).Single(t => t.AcceptsReturn);
        box.Focus();
        window.KeyTextInput("Half a ");
        Dispatcher.UIThread.RunJobs();

        hold.SetResult();
        Settle();
        window.KeyTextInput("sentence");
        window.ShowTab(Appearance);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Half a sentence", editor.File!.FlavorText);
    }

    [Fact]
    public Task A_finished_download_keeps_what_is_being_typed_on_another_tab() => OnWindow(TestForks.W, (window, editor) =>
    {
        var hold = ((MemoryForkStore)editor.Store).FetchHold = new TaskCompletionSource();
        OpenSlot(window, "Head");
        Pick(window, "paper hat");
        Assert.True(NoteShown(window, "Downloading the pictures of the paper hat"));

        TypesThroughADownload(window, editor, hold);

        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_finished_outfit_keeps_what_is_being_typed_on_another_tab() => OnWindow(TestForks.W, (window, editor) =>
    {
        var hold = ((MemoryForkStore)editor.Store).FetchHold = new TaskCompletionSource();
        var set = new Core.Outfits.SavedWardrobeSet("Papers", null, new Dictionary<string, string?> { ["head"] = "ClothingHeadPaper" });
        typeof(MainWindow).GetMethod("ApplyOutfit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [set.Name, (Func<int, CancellationToken, Task<Core.Editing.OutfitResult>>)((round, ct) => editor.WearSavedSetAsync(set, round, ct))]);
        Dispatcher.UIThread.RunJobs();

        TypesThroughADownload(window, editor, hold);

        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Picking_what_the_slot_wears_during_a_download_keeps_it() => OnWindow(TestForks.W, (window, editor) =>
    {
        var hold = ((MemoryForkStore)editor.Store).FetchHold = new TaskCompletionSource();
        OpenSlot(window, "Head");
        Pick(window, "paper hat");

        Pick(window, "From the job (cap)");
        hold.SetResult();
        Settle();

        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.False(editor.HasDressUp);
        Assert.False(NoteShown(window, "Downloading"));
        Assert.Equal("From the job (cap)", ((WardrobeRow)Grid(window).SelectedItem!).Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Arrowing_down_the_list_downloads_only_the_row_it_stops_on() => OnWindow(TestForks.W, (window, editor) =>
    {
        var store = (MemoryForkStore)editor.Store;
        OpenSlot(window, "Head");
        var pause = new TaskCompletionSource();
        SetPause(window, ct => pause.Task.WaitAsync(ct));

        Pick(window, "long scarf");
        Pick(window, "paper hat");
        Assert.Empty(store.Fetches);
        pause.SetResult();
        Settle();

        Assert.Equal(["Resources/Textures/Clothing/Head/paper.rsi/meta.json"], Assert.Single(store.Fetches));
        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_message_about_a_pick_goes_when_dress_up_is_cleared() => OnWindow(TestForks.W, (window, editor) =>
    {
        ((MemoryForkStore)editor.Store).FetchFails = new HttpRequestException("No network.");
        OpenSlot(window, "Back");
        Pick(window, "tall backpack");
        Assert.True(NoteShown(window, "The pictures of the tall backpack could not be downloaded"));

        Apply(window, s =>
        {
            s.NewCharacter("Human");
            return s.LastFixes;
        });
        OpenSlot(window, "Back");

        Assert.False(NoteShown(window, "The pictures of the tall backpack"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_pick_waiting_to_download_goes_with_a_random_character() => OnWindow(TestForks.W, (window, editor) =>
    {
        var store = (MemoryForkStore)editor.Store;
        OpenSlot(window, "Head");
        var pause = new TaskCompletionSource();
        SetPause(window, ct => pause.Task.WaitAsync(ct));
        Pick(window, "paper hat");

        Apply(window, s => s.Randomize(Core.Characters.RandomParts.Name, new Random(1)));
        pause.SetResult();
        Settle();

        Assert.False(editor.HasDressUp);
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.Empty(store.Fetches);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Searching_while_an_item_downloads_does_not_stop_it() => OnWindow(TestForks.W, (window, editor) =>
    {
        var hold = ((MemoryForkStore)editor.Store).FetchHold = new TaskCompletionSource();
        OpenSlot(window, "Head");
        Pick(window, "paper hat");

        Type(Find<TextBox>(window, "WardrobeFilter"), "cap");
        Settle();
        hold.SetResult();
        Settle();

        Assert.Equal("ClothingHeadPaper", editor.Outfit()!["head"]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_download_that_fails_after_dress_up_was_cleared_says_nothing() => OnWindow(TestForks.W, (window, editor) =>
    {
        var store = (MemoryForkStore)editor.Store;
        var hold = store.FetchHold = new TaskCompletionSource();
        store.FetchFails = new HttpRequestException("No network.");
        OpenSlot(window, "Back");
        Pick(window, "tall backpack");

        Apply(window, s => s.Randomize(Core.Characters.RandomParts.Name, new Random(1)));
        hold.SetResult();
        Settle();
        OpenSlot(window, "Back");

        Assert.False(NoteShown(window, "The pictures of the tall backpack"));
        Assert.DoesNotContain("Could not download", Find<TextBlock>(window, "StatusText").Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_download_stopped_by_other_store_work_is_not_a_failure() => OnWindow(TestForks.W, (window, editor) =>
    {
        var hold = ((MemoryForkStore)editor.Store).FetchHold = new TaskCompletionSource();
        OpenSlot(window, "Head");
        Pick(window, "paper hat");

        var cleanUp = editor.CleanUpStoreAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.False(cleanUp.IsCompleted);
        hold.SetResult();
        Settle();

        Assert.True(cleanUp.IsCompletedSuccessfully);
        Assert.Equal("ClothingHeadCap", editor.Outfit()!["head"]);
        Assert.False(NoteShown(window, "The pictures of the paper hat"));
        Assert.False(NoteShown(window, "Downloading"));
        Assert.Equal("Stopped downloading the pictures of the paper hat.", Find<TextBlock>(window, "StatusText").Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Trying_clothes_on_and_Reset_all_add_no_undo_step_as_dress_up_is_not_the_character() => OnWindow(TestForks.W, (window, editor) =>
    {
        // One real edit first, so that there is a step to tell apart from none.
        TabTests.Apply(window, s => s.Edit(f => f.Name = "Quiet Person"));
        var file = editor.File!.ToYaml();
        Assert.True(editor.CanUndo);

        OpenSlot(window, "Neck");
        Pick(window, "long scarf");
        Assert.True(editor.HasDressUp);
        Assert.Equal(file, editor.File.ToYaml());

        Click(StripButton(window, "ResetToJobButton"));
        Assert.False(editor.HasDressUp);

        // The only step is still the name: the undo button, the file and the title are as the name left them.
        Assert.Equal(file, editor.File.ToYaml());
        Assert.DoesNotContain("*", window.Title!.Replace(" * - Paperdoll", ""));
        Assert.True(editor.Undo());
        Assert.False(editor.CanUndo);
        return Task.CompletedTask;
    });
}
