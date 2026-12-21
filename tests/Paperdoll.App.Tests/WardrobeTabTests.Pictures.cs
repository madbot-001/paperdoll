using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Outfits;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

/// <summary>The Wardrobe as pictures, with categories, props, All slots and outfits, on made-up fork "v".</summary>
public partial class WardrobeTabTests
{
    // A window on fork V's clerk, with its store to see what was fetched; the Wardrobe is not opened.
    internal static async Task OnV(Func<MainWindow, EditorSession, Core.Tests.MemoryForkStore, Task> test, string job = "Clerk", double width = 1100, double height = 720)
    {
        var (editor, store) = await WardrobeFork.Opened(job);
        await using var _ = editor;
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new MainWindow(editor) { Width = width, Height = height };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                await test(window, editor, store);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    private static TileGrid Tiles(MainWindow window) => Find<TileGrid>(window, "WardrobeTiles");

    // Opens the Wardrobe on a row of the side list ("Head", "All slots") and lets the tiles be laid out.
    private static void OpenRow(MainWindow window, string name)
    {
        window.ShowWardrobe(true);
        var explorer = Explorer(window);
        explorer.SelectedItem = explorer.Items.OfType<TreeViewItem>().First(i => HeaderText(i).StartsWith(name + " ", StringComparison.Ordinal));
        Layout();
    }

    private static void Layout()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    // Waits for work that runs on the dispatcher and in the background, up to a few seconds.
    private static void WaitUntil(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static Button Tile(MainWindow window, string key) => (Button)Tiles(window).TileFor(key)!;

    private static void ClickTile(MainWindow window, string key)
    {
        Click(Tile(window, key));
    }

    private static List<string> Names(MainWindow window) => Rows(window).Where(r => r.Entity != null).Select(r => r.Name).ToList();

    private static string TipText(Button tile)
    {
        var tip = ToolTip.GetTip(((StackPanel)tile.Content!)) as Control;
        return string.Join("\n", tip!.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
    }

    [Fact]
    public Task The_wardrobe_opens_as_pictures_with_the_job_and_nothing_first_and_a_two_line_name_under_each() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");

        var tiles = Tiles(window);
        Assert.True(window.WardrobeAsGrid);
        Assert.True(tiles.IsVisible);
        Assert.False(Grid(window).IsVisible);
        // The scroll viewer's template applies, or nothing in it would scroll.
        Assert.True(tiles.Viewport.Height > 0);
        Assert.Equal(88, tiles.TileWidth);
        Assert.Equal(96, tiles.TileHeight);
        Assert.Equal(["*job", "*nothing"], tiles.Keys.Take(2));
        Assert.Contains("ClothingHeadCapRed", tiles.Keys);
        // Only the tiles in view are built.
        Assert.True(tiles.BuiltCount > 0 && tiles.BuiltCount <= tiles.Keys.Count);
        var picture = (Border)((StackPanel)Tile(window, "ClothingHeadCapRed").Content!).Children[0];
        Assert.Equal(48, picture.Width);
        Assert.Equal(48, picture.Height);
        await Task.CompletedTask;
    });

    [Fact]
    public Task A_click_on_a_tile_wears_the_item_at_once_without_the_keyboard_pause() => OnV(async (window, editor, _) =>
    {
        // A pause that never ends would hold a download in the table's arrow-key path, not a click.
        SetPause(window, ct => Task.Delay(Timeout.Infinite, ct));
        OpenRow(window, "Head");
        Assert.NotEmpty(editor.MissingSprites("ClothingHeadCapRed"));

        ClickTile(window, "ClothingHeadCapRed");
        WaitUntil(() => editor.DressUp.ContainsKey("head"));

        Assert.Equal("ClothingHeadCapRed", editor.DressUp["head"]);
        Assert.True(editor.DressUpShown);
        Assert.Equal("ClothingHeadCapRed", Tiles(window).SelectedKey);

        // The job's tile gives the slot back, and Nothing takes it off.
        ClickTile(window, "*nothing");
        Assert.Null(editor.DressUp["head"]);
        Assert.Equal("*nothing", Tiles(window).SelectedKey);
        ClickTile(window, "*job");
        Assert.False(editor.HasDressUp);
        Assert.Equal("*job", Tiles(window).SelectedKey);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Tiles_in_view_fetch_only_the_picture_they_draw_in_one_batch_and_the_others_are_left() => OnV(async (window, editor, store) =>
    {
        var before = store.Fetches.Count;
        OpenRow(window, "Head");
        Assert.NotEmpty(editor.MissingWardrobeIcons(["ClothingHeadCapRed", "ClothingHeadCapBlue"]));

        WaitUntil(() => editor.MissingWardrobeIcons(["ClothingHeadCapRed", "ClothingHeadCapBlue"]).Count == 0);

        var batch = Assert.Single(store.Fetches.Skip(before));
        // The folder's meta.json and the icon state, not the equipped or hand pictures.
        Assert.Contains(batch, p => p.EndsWith("Clothing/Head/cap.rsi/icon.png", StringComparison.Ordinal));
        Assert.Contains(batch, p => p.EndsWith("Clothing/Head/cap.rsi/meta.json", StringComparison.Ordinal));
        Assert.DoesNotContain(batch, p => p.Contains("cap.rsi/equipped-", StringComparison.Ordinal) || p.Contains("cap.rsi/inhand", StringComparison.Ordinal));
        // The props are hidden, so their picture is not asked for.
        Assert.DoesNotContain(batch, p => p.Contains("plush.rsi", StringComparison.Ordinal));
        // The picture is on the tile.
        WaitUntil(() => ((Border)((StackPanel)Tile(window, "ClothingHeadCapRed").Content!).Children[0]).Child != null);
        Assert.NotNull(((Border)((StackPanel)Tile(window, "ClothingHeadCapRed").Content!).Children[0]).Child);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Props_and_novelty_stay_hidden_until_the_box_is_ticked_and_the_count_says_how_many() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");
        var box = Find<CheckBox>(window, "WardrobePropsBox");
        var count = Find<TextBlock>(window, "WardrobeCount");

        Assert.False(box.IsChecked);
        Assert.DoesNotContain("PlushieHat", Tiles(window).Keys);
        Assert.Contains("1 props hidden", count.Text);

        box.IsChecked = true;
        Layout();
        Assert.Contains("PlushieHat", Tiles(window).Keys);
        Assert.DoesNotContain("props hidden", count.Text);
        Assert.Contains("plush hat", Names(window));

        box.IsChecked = false;
        Layout();
        Assert.DoesNotContain("PlushieHat", Tiles(window).Keys);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Hidden_items_such_as_a_coats_hood_show_only_with_technical_details() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");
        Assert.DoesNotContain("ClothingHeadHood", Tiles(window).Keys);
        Assert.DoesNotContain("ClothingHeadMarker", Tiles(window).Keys);

        window.ShowTechnicalDetails = true;
        Layout();
        Assert.Contains("ClothingHeadHood", Tiles(window).Keys);
        Assert.Contains("ClothingHeadMarker", Tiles(window).Keys);
        // The tile's tip then holds the id.
        Assert.Contains("ClothingHeadCapRed", TipText(Tile(window, "ClothingHeadCapRed")));

        window.ShowTechnicalDetails = false;
        Layout();
        Assert.DoesNotContain("ClothingHeadHood", Tiles(window).Keys);
        Assert.DoesNotContain("ClothingHeadCapRed", TipText(Tile(window, "ClothingHeadCapRed")));
        await Task.CompletedTask;
    });

    [Fact]
    public Task Items_with_the_same_name_are_told_apart_by_a_suffix_or_a_tail_of_the_id() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");

        var names = Names(window);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("cap (Red)", names);
        Assert.Contains("cap (Green)", names);
        // Two "plain hat"s with the same suffix: the end of their ids.
        Assert.Contains("plain hat (One)", names);
        Assert.Contains("plain hat (Two)", names);
        // A name nothing else has stays as it is.
        Assert.Contains("job hat", names);
        Assert.Equal(Names(window).Count, Tiles(window).Keys.Count - 2);
        await Task.CompletedTask;
    });

    [Fact]
    public Task A_tooltip_has_the_name_and_description_and_no_id_without_technical_details() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");

        var tip = TipText(Tile(window, "ClothingHeadCapRed"));
        Assert.Contains("cap (Red)", tip);
        Assert.Contains("A red cap.", tip);
        Assert.DoesNotContain("ClothingHeadCapRed", tip);
        // The fork's translation of the name and description beat the prototype's (a name nothing else has gets no suffix).
        Assert.Contains("blue cap", Names(window));
        Assert.Contains("dyed by hand", TipText(Tile(window, "ClothingHeadCapBlue")));
        await Task.CompletedTask;
    });

    [Fact]
    public Task The_Category_box_narrows_the_list_and_is_left_out_where_there_is_one_category_or_none_to_choose() => OnV(async (window, editor, _) =>
    {
        OpenRow(window, "Head");
        var box = Find<ComboBox>(window, "WardrobeCategory");
        Assert.True(box.IsVisible);
        Assert.Equal("All", box.SelectedItem);
        Assert.Contains("Hardsuits", box.Items.OfType<string>());

        box.SelectedItem = "Hardsuits";
        Layout();
        Assert.Equal(["ClothingHeadHardHelmet"], Tiles(window).Keys.Skip(2));
        Assert.Equal(["hard helmet"], Names(window));

        box.SelectedItem = "All";
        Layout();
        Assert.True(Tiles(window).Keys.Count > 4);

        // A slot of one category has nothing to choose, and nor does All slots.
        OpenRow(window, "Jumpsuit");
        Assert.False(box.IsVisible);
        OpenRow(window, "All slots");
        Assert.False(box.IsVisible);
        await Task.CompletedTask;
    });

    [Fact]
    public Task All_slots_searches_every_slot_labels_each_tile_and_wears_the_item_in_its_own_slot() => OnV(async (window, editor, _) =>
    {
        SetPause(window, _ => Task.CompletedTask);
        OpenRow(window, "All slots");
        var search = Find<TextBox>(window, "WardrobeFilter");

        search.Text = "scarf";
        Layout();

        // The scarf fits the neck and the head: a tile for each, with no job or Nothing tile.
        Assert.Equal(["head\tClothingNeckScarf", "neck\tClothingNeckScarf"], Tiles(window).Keys);
        var slotLabels = Tiles(window).Keys.Select(k => ((StackPanel)Tile(window, k).Content!).Children.OfType<TextBlock>().Last().Text).ToList();
        Assert.Equal(["Head", "Neck"], slotLabels);
        Assert.Contains("Slot: Neck", TipText(Tile(window, "neck\tClothingNeckScarf")));

        ClickTile(window, "neck\tClothingNeckScarf");
        WaitUntil(() => editor.DressUp.ContainsKey("neck"));

        Assert.Equal("ClothingNeckScarf", editor.DressUp["neck"]);
        Assert.False(editor.DressUp.ContainsKey("head"));
        // The results stay: still All slots, the same search, the scarf marked as worn in its slot.
        Assert.Equal(EditorTab.Wardrobe, window.ShownTab);
        Assert.Equal("scarf", search.Text);
        Assert.Equal(["head\tClothingNeckScarf", "neck\tClothingNeckScarf"], Tiles(window).Keys);
        Assert.Equal(["neck"], Rows(window).Where(r => r.Worn == "Yes").Select(r => r.Slot));
        Assert.Contains("neck", SideRows(window).Single(r => r.StartsWith("Neck ", StringComparison.Ordinal)).ToLowerInvariant());
        Assert.Contains("long scarf", SideRows(window).Single(r => r.StartsWith("Neck ", StringComparison.Ordinal)));

        // A search finds a slot by its name too.
        search.Text = "jumpsuit";
        Layout();
        Assert.Equal(["jumpsuit\tClothingUniformClerk"], Tiles(window).Keys);
        await Task.CompletedTask;
    });

    [Fact]
    public Task The_table_shows_the_slot_column_for_All_slots_only_and_picks_there_too() => OnV(async (window, editor, _) =>
    {
        SetPause(window, _ => Task.CompletedTask);
        OpenRow(window, "Head");
        Click(Find<Button>(window, "WardrobeListButton"));
        var slot = Grid(window).Columns.First(c => c.Header as string == "Slot");
        Assert.False(slot.IsVisible);
        Assert.True(Grid(window).IsVisible);
        Assert.False(Tiles(window).IsVisible);

        OpenRow(window, "All slots");
        Assert.True(slot.IsVisible);
        Find<TextBox>(window, "WardrobeFilter").Text = "scarf";
        Layout();
        Assert.Equal(["Head", "Neck"], Rows(window).Select(r => r.SlotText));
        Grid(window).SelectedItem = Rows(window).First(r => r.Slot == "neck");
        WaitUntil(() => editor.DressUp.ContainsKey("neck"));
        Assert.Equal("ClothingNeckScarf", editor.DressUp["neck"]);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Switching_the_view_keeps_the_worn_item_chosen_in_the_view_that_shows() => OnV(async (window, editor, _) =>
    {
        SetPause(window, _ => Task.CompletedTask);
        OpenRow(window, "Head");
        ClickTile(window, "ClothingHeadCapRed");
        WaitUntil(() => editor.DressUp.ContainsKey("head"));

        Click(Find<Button>(window, "WardrobeListButton"));
        Assert.Equal("cap (Red)", ((WardrobeRow)Grid(window).SelectedItem!).Name);
        Assert.Equal("ClothingHeadCapRed", editor.DressUp["head"]);

        Click(Find<Button>(window, "WardrobeGridButton"));
        Layout();
        Assert.Equal("ClothingHeadCapRed", Tiles(window).SelectedKey);
        await Task.CompletedTask;
    });
}

/// <summary>The Wardrobe's choices kept in the settings file of a folder of its own.</summary>
[Collection(nameof(OwnFolder))]
public class WardrobeSetsTests
{
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static AppSettings Saved(string data) =>
        JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path.Combine(data, "settings.json")))!;

    private static void LoadSettings(MainWindow window) =>
        typeof(MainWindow).GetMethod("LoadSettings", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, []);

    private static async Task InFolder(Func<string, Task> test)
    {
        var data = Path.Combine(TestData.Directory, "wardrobe-" + Guid.NewGuid().ToString("N"));
        var before = Environment.GetEnvironmentVariable("PAPERDOLL_DATA");
        Environment.SetEnvironmentVariable("PAPERDOLL_DATA", data);
        try
        {
            await test(data);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PAPERDOLL_DATA", before);
        }
    }

    // The flyout's controls, as the user sees them once it is open.
    private static IEnumerable<T> InMenu<T>(MainWindow window) where T : Control =>
        ((Flyout)window.WardrobePresets.Flyout!).Content is Control root ? root.GetLogicalDescendants().OfType<T>() : [];

    private static Button MenuButton(MainWindow window, string text) =>
        InMenu<Button>(window).First(b => b.Content as string == text);

    private static void OpenMenu(MainWindow window)
    {
        window.WardrobePresets.Flyout!.ShowAt(window.WardrobePresets);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Wait(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";

    [Fact]
    public Task The_view_choice_is_kept_in_the_settings_and_starts_as_pictures() => InFolder(async data =>
    {
        await WardrobeTabTests.OnV((window, _, _) =>
        {
            LoadSettings(window);
            Assert.True(window.WardrobeAsGrid);
            window.ShowWardrobe(true);
            Click(window.FindControl<Button>("WardrobeListButton")!);
            Assert.False(window.WardrobeAsGrid);
            Assert.True(window.FindControl<DataGrid>("WardrobeGrid")!.IsVisible);
            Assert.False(window.FindControl<TileGrid>("WardrobeTiles")!.IsVisible);
            return Task.CompletedTask;
        });
        Assert.True(Saved(data).WardrobeAsList);

        await WardrobeTabTests.OnV((window, _, _) =>
        {
            LoadSettings(window);
            Assert.False(window.WardrobeAsGrid);
            Assert.Contains("on", window.FindControl<Button>("WardrobeListButton")!.Classes);
            Click(window.FindControl<Button>("WardrobeGridButton")!);
            Assert.True(window.WardrobeAsGrid);
            return Task.CompletedTask;
        });
        Assert.False(Saved(data).WardrobeAsList);

        // Settings from before the Wardrobe had a view choice open as pictures.
        File.WriteAllText(Path.Combine(data, "settings.json"), """{"Autosave":true}""");
        await WardrobeTabTests.OnV((window, _, _) =>
        {
            LoadSettings(window);
            Assert.True(window.WardrobeAsGrid);
            Assert.Empty(window.FindControl<TileGrid>("WardrobeTiles")!.Keys);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task A_saved_set_is_kept_in_the_settings_applied_replaced_and_removed_and_the_character_file_never_changes() => InFolder(async data =>
    {
        await WardrobeTabTests.OnV(async (window, editor, store) =>
        {
            LoadSettings(window);
            window.ShowWardrobe(true);
            var character = editor.Export();

            // Dress up, then save what is worn under a name.
            await editor.WearAsync("neck", "ClothingNeckScarf", editor.DressUpCleared, TestContext.Current.CancellationToken);
            editor.WearNothing("head");
            OpenMenu(window);
            Assert.Contains(InMenu<TextBlock>(window), t => t.Text?.StartsWith("None yet", StringComparison.Ordinal) == true);
            Click(MenuButton(window, "Save current outfit..."));
            InMenu<TextBox>(window).First(t => t.PlaceholderText == "Name for this outfit").Text = "Winter Warder";
            Click(MenuButton(window, "Save"));

            var set = Assert.Single(Saved(data).WardrobeSets);
            Assert.Equal("Winter Warder", set.Name);
            Assert.Equal("v", set.ForkId);
            Assert.Equal("ClothingNeckScarf", set.Slots["neck"]);
            Assert.Equal("ClothingUniformClerk", set.Slots["jumpsuit"]);
            Assert.False(set.Slots.ContainsKey("head"));
            Assert.Equal("Saved the outfit as 'Winter Warder'.", Status(window));

            // The same name asks before it replaces, and replacing keeps one set.
            Click(MenuButton(window, "Save current outfit..."));
            InMenu<TextBox>(window).First(t => t.PlaceholderText == "Name for this outfit").Text = "winter warder";
            Click(MenuButton(window, "Save"));
            Assert.Contains(InMenu<TextBlock>(window), t => t.Text?.Contains("exists", StringComparison.Ordinal) == true);
            Assert.Single(Saved(data).WardrobeSets);
            editor.WearNothing("neck");
            Click(MenuButton(window, "Replace"));
            var replaced = Assert.Single(Saved(data).WardrobeSets);
            Assert.False(replaced.Slots.ContainsKey("neck"));
            // Put the scarf back for the rest.
            editor.WearFromJob("neck");
            await editor.WearAsync("neck", "ClothingNeckScarf", editor.DressUpCleared, TestContext.Current.CancellationToken);
            Click(MenuButton(window, "Save current outfit..."));
            InMenu<TextBox>(window).First(t => t.PlaceholderText == "Name for this outfit").Text = "Winter Warder";
            Click(MenuButton(window, "Save"));
            Click(MenuButton(window, "Replace"));
            Assert.Equal("ClothingNeckScarf", Saved(data).WardrobeSets.Single().Slots["neck"]);

            // Take everything off, then put the set on again from the menu.
            editor.TakeAllOff();
            Assert.Empty(editor.WornOutfit());
            Click(MenuButton(window, "Winter Warder"));
            Wait(() => editor.DressUp.GetValueOrDefault("neck") != null);
            Assert.Equal("Applied 'Winter Warder'.", Status(window));
            Assert.Equal("ClothingNeckScarf", editor.WornOutfit()["neck"]);
            Assert.Equal("ClothingUniformClerk", editor.WornOutfit()["jumpsuit"]);
            Assert.False(editor.WornOutfit().ContainsKey("head"));

            // The set stays in the next run's settings; removing it leaves none.
            OpenMenu(window);
            Click(MenuButton(window, "Remove"));
            Assert.Empty(Saved(data).WardrobeSets);
            Assert.Equal("Removed the saved set 'Winter Warder'.", Status(window));

            // None of it touched the character.
            Assert.Equal(character, editor.Export());
            Assert.DoesNotContain("ClothingNeckScarf", editor.Export());
            Assert.DoesNotContain("Winter Warder", editor.Export());
        });
    });

    [Fact]
    public Task A_saved_sets_item_the_fork_lacks_leaves_its_slot_on_the_jobs_item_and_the_status_counts_it() => InFolder(async data =>
    {
        Directory.CreateDirectory(data);
        var set = new SavedWardrobeSet("Old look", "elsewhere", new Dictionary<string, string?>
        {
            ["jumpsuit"] = "ClothingUniformClerk",
            ["head"] = "ClothingHatThatIsGone",
            ["neck"] = "ClothingNeckScarf",
        });
        File.WriteAllText(Path.Combine(data, "settings.json"), JsonSerializer.Serialize(new AppSettings { WardrobeSets = [set] }));

        await WardrobeTabTests.OnV((window, editor, _) =>
        {
            LoadSettings(window);
            window.ShowWardrobe(true);
            OpenMenu(window);

            Click(MenuButton(window, "Old look"));
            Wait(() => editor.DressUp.GetValueOrDefault("neck") != null);

            Assert.Equal("Applied 'Old look' (1 item not in this fork).", Status(window));
            // The head keeps the clerk's own hat, not nothing.
            Assert.False(editor.DressUp.ContainsKey("head"));
            Assert.Equal("ClothingHeadHatJob", editor.WornOutfit()["head"]);
            Assert.Equal("ClothingNeckScarf", editor.WornOutfit()["neck"]);
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task A_fork_outfit_is_put_on_from_the_menus_jobs_and_other_outfits_and_the_search_narrows_them() => InFolder(async _ =>
    {
        await WardrobeTabTests.OnV((window, editor, _) =>
        {
            LoadSettings(window);
            window.ShowWardrobe(true);
            OpenMenu(window);

            var texts = InMenu<TextBlock>(window).Select(t => t.Text).ToList();
            Assert.Contains("Jobs (2)", texts);
            Assert.Contains("Other outfits (2)", texts);
            Assert.Equal(["Clerk of works", "Warder", "Ghost gear", "Syndicate operative gear full"],
                InMenu<Button>(window).Select(b => b.Content as string).Where(c => c is "Clerk of works" or "Warder" or "Ghost gear" or "Syndicate operative gear full"));

            var search = InMenu<TextBox>(window).First(t => t.PlaceholderText == "Search outfits");
            search.Text = "syndicate";
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(InMenu<Button>(window), b => b.Content as string == "Warder");
            Assert.Contains(InMenu<Button>(window), b => b.Content as string == "Syndicate operative gear full");

            Click(MenuButton(window, "Syndicate operative gear full"));
            Wait(() => editor.DressUp.Count > 0);
            Assert.Equal("Applied 'Syndicate operative gear full'.", Status(window));
            Assert.Equal("ClothingBackpackTall", editor.WornOutfit()["back"]);
            Assert.True(editor.DressUpShown);
            return Task.CompletedTask;
        }, job: "Usher");
    });
}

/// <summary>The Wardrobe's lists on real Delta-V data; skipped unless PAPERDOLL_STORE names a download.</summary>
public class WardrobeRealForkTests
{
    [Fact]
    public async Task On_Delta_V_the_ID_slot_lists_its_props_the_head_hides_them_and_All_slots_finds_the_winter_coats()
    {
        var store = Environment.GetEnvironmentVariable("PAPERDOLL_STORE");
        Assert.SkipWhen(store == null, "Set PAPERDOLL_STORE to a download of Delta-V to check the Wardrobe on it.");
        var ct = TestContext.Current.CancellationToken;
        await using var editor = await EditorSession.OpenAsync(store, ct);
        await editor.LoadForkAsync(Core.Forks.KnownForks.Find("deltav")!, update: false, ct: ct);
        editor.Open(await File.ReadAllTextAsync(ScreenshotTests.DefaultCharacterPath, ct));
        editor.PreviewJob = "Bartender";

        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var count = Find<TextBlock>(window, "WardrobeCount");
                // The ID slot holds almost no clothing: its props are listed with a word about it.
                OpenRow(window, "ID");
                Assert.False(Find<CheckBox>(window, "WardrobePropsBox").IsChecked);
                Assert.Contains("props shown as few clothes fit here", count.Text);
                Assert.True(Tiles(window).Keys.Count > 20);

                // The head has plenty of clothing: its props wait for the box.
                OpenRow(window, "Head");
                Assert.Matches(@"props hidden", count.Text);
                Assert.True(Find<ComboBox>(window, "WardrobeCategory").IsVisible);

                OpenRow(window, "All slots");
                Find<TextBox>(window, "WardrobeFilter").Text = "winter";
                Layout();
                Assert.Contains(Tiles(window).Keys, k => k.StartsWith("outerClothing\t", StringComparison.Ordinal));
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static void OpenRow(MainWindow window, string name)
    {
        window.ShowWardrobe(true);
        var explorer = Find<TreeView>(window, "Explorer");
        explorer.SelectedItem = explorer.Items.OfType<TreeViewItem>().First(i => string.Join(" ", ((Panel)i.Header!).Children.OfType<TextBlock>().Select(t => t.Text)).StartsWith(name + " ", StringComparison.Ordinal));
        Layout();
    }

    private static void Layout()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static TileGrid Tiles(MainWindow window) => Find<TileGrid>(window, "WardrobeTiles");
}
