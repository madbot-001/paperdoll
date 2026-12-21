using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>The character roster: a folder of .yml files, made up here, listed without opening any of them.</summary>
public class RosterWindowTests
{
    private static string Character(string name, string species = "Human") =>
        $"forkId: x\nversion: 2\nprofile:\n  name: {name}\n  species: {species}\n  age: 30\n  sex: Male\n  gender: Male\n";

    // A character in the old appearance model: hair and facial hair in fields of their own.
    private static string OldCharacter(string name) =>
        $"forkId: x\nversion: 1\nprofile:\n  name: {name}\n  species: Human\n  age: 30\n  sex: Male\n  gender: Male\n  appearance:\n    hair: HairShort\n    facialHair: Shaved\n";

    private static string NewFolder()
    {
        var folder = Path.Combine(TestData.Directory, "roster-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private sealed class Calls
    {
        public List<string> Opened { get; } = [];
        public List<IReadOnlyList<string>> Grouped { get; } = [];
        public List<string?> Folders { get; } = [];
    }

    // The window on the folder, with a fork loaded unless none is wanted, once its files are read.
    private static async Task InRoster(string? folder, Func<RosterWindow, Calls, EditorSession, Task> test, bool fork = true)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        if (fork)
        {
            await editor.LoadForkAsync(TestForks.A, update: false, ct: ct);
            editor.NewCharacter("Human");
            editor.Edit(f => f.Name = "Open Doll");
        }
        var calls = new Calls();
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new RosterWindow(fork ? editor : null, folder, calls.Folders.Add, calls.Opened.Add, calls.Grouped.Add) { Width = 820, Height = 560 };
            window.Show();
            try
            {
                await window.Ready;
                Dispatcher.UIThread.RunJobs();
                await test(window, calls, editor);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;

    private static void Click(Window window, string name)
    {
        Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void ShowList(RosterWindow window) => Click(window, "ListButton");

    private static void Select(RosterWindow window, params string[] names)
    {
        ShowList(window);
        var grid = Find<DataGrid>(window, "RosterGrid");
        grid.SelectedItems.Clear();
        foreach (var row in window.ShownRows.Where(r => names.Contains(r.Name)))
            grid.SelectedItems.Add(row);
        Dispatcher.UIThread.RunJobs();
    }

    private static string Fixture(out string folder)
    {
        folder = NewFolder();
        File.WriteAllText(Path.Combine(folder, "Alice.yml"), Character("Alice"));
        File.WriteAllText(Path.Combine(folder, "Bob.yml"), OldCharacter("Bob"));
        File.WriteAllText(Path.Combine(folder, "Mystic.yml"), Character("Mystic", "NoSuchSpecies"));
        File.WriteAllText(Path.Combine(folder, "broken.yml"), "profile: [unclosed\n  - : :");
        File.WriteAllText(Path.Combine(folder, "notacharacter.yml"), "just: some\nother: yaml\n");
        File.WriteAllText(Path.Combine(folder, ".Hidden.yml"), Character("Hidden"));
        File.WriteAllText(Path.Combine(folder, "autosave.yml"), Character("Autosaved"));
        File.WriteAllText(Path.Combine(folder, "autosave.prev.yml"), Character("Previous"));
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "not yaml");
        Directory.CreateDirectory(Path.Combine(folder, "nested.yml"));
        File.WriteAllText(Path.Combine(folder, "Huge.yml"), Character("Huge") + "# " + new string('x', 1_100_000) + "\n");
        return folder;
    }

    [Fact]
    public async Task A_scan_lists_the_characters_marks_unreadable_files_and_skips_the_oversized_one()
    {
        Fixture(out var folder);
        var before = Directory.GetFiles(folder).ToDictionary(f => f, File.ReadAllBytes);
        await InRoster(folder, (window, _, _) =>
        {
            Assert.Equal(["Alice", "Bob", "broken.yml", "Mystic", "notacharacter.yml"], window.AllRows.Select(r => r.Name));
            var alice = window.AllRows.Single(r => r.Name == "Alice");
            Assert.Equal("New", alice.Format);
            Assert.Equal("Old", window.AllRows.Single(r => r.Name == "Bob").Format);
            Assert.Equal(0, alice.IssueCount);
            Assert.False(alice.HasIssues);
            Assert.NotNull(alice.Member);

            // Files that are not characters get a row of their own, and say why.
            foreach (var name in new[] { "broken.yml", "notacharacter.yml" })
            {
                var row = window.AllRows.Single(r => r.Name == name);
                Assert.False(row.Entry.IsCharacter);
                Assert.Equal("Unreadable", row.IssuesText);
                Assert.True(row.HasIssues);
                Assert.NotEmpty(row.Entry.Error!);
            }
            // The hidden file, Paperdoll's own copies, other files, folders and the oversized file are not listed.
            Assert.DoesNotContain(window.AllRows, r => r.Entry.FileName is ".Hidden.yml" or "autosave.yml" or "autosave.prev.yml" or "Huge.yml" or "nested.yml");
            Assert.Contains("1 over 1 MB skipped", Find<TextBlock>(window, "StatusText").Text);
            Assert.Contains("2 could not be read", Find<TextBlock>(window, "StatusText").Text);
            Assert.Equal("5 characters", Find<TextBlock>(window, "CountText").Text);
            Assert.Equal(5, Find<TileGrid>(window, "RosterTiles").Keys.Count);
            return Task.CompletedTask;
        });
        // Looking at the folder changed nothing in it.
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(folder).Order());
        foreach (var (path, bytes) in before)
            Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task A_character_the_fork_changes_shows_its_issues_and_the_open_character_is_not_touched()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, _, editor) =>
        {
            var open = editor.WorkingCopy();
            var mystic = window.AllRows.Single(r => r.Name == "Mystic");
            Assert.True(mystic.IssueCount > 0);
            Assert.True(mystic.HasIssues);
            Assert.Equal(mystic.IssueCount.ToString(), mystic.IssuesText);
            Assert.Contains("Fitted to the fork", mystic.Tip);
            // A species the fork does not know stays as the file writes it.
            Assert.Equal("NoSuchSpecies", mystic.Species);
            // One it knows is named as the fork names it.
            Assert.Equal(editor.DisplayName(editor.Content!.Characters.Species["Human"]), window.AllRows.Single(r => r.Name == "Alice").Species);
            Assert.Equal(open, editor.WorkingCopy());
            Assert.Equal("Open Doll", editor.File!.Name);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task With_no_fork_loaded_the_characters_are_listed_but_not_fitted()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, _, _) =>
        {
            var alice = window.AllRows.Single(r => r.Name == "Alice");
            Assert.Null(alice.Member);
            Assert.Equal("-", alice.IssuesText);
            Assert.Equal("Human", alice.Species);
            Assert.False(alice.HasIssues);
            return Task.CompletedTask;
        }, fork: false);
    }

    [Fact]
    public async Task A_missing_or_empty_folder_says_so_without_throwing()
    {
        await InRoster(Path.Combine(TestData.Directory, "no-such-" + Guid.NewGuid().ToString("N")), (window, _, _) =>
        {
            Assert.Empty(window.AllRows);
            Assert.StartsWith("Could not read the folder", Find<TextBlock>(window, "StatusText").Text);
            return Task.CompletedTask;
        });
        await InRoster(NewFolder(), (window, _, _) =>
        {
            Assert.Empty(window.AllRows);
            Assert.Equal("There are no character .yml files in this folder.", Find<TextBlock>(window, "EmptyText").Text);
            Assert.False(Find<Button>(window, "OpenButton").IsEnabled);
            return Task.CompletedTask;
        });
        await InRoster(null, (window, _, _) =>
        {
            Assert.Contains("Choose the folder", Find<TextBlock>(window, "EmptyText").Text);
            Assert.False(Find<Button>(window, "RefreshButton").IsEnabled);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task The_search_narrows_the_rows_by_name_species_or_file_and_clearing_it_brings_them_back()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, _, _) =>
        {
            var search = Find<TextBox>(window, "SearchBox");
            search.Text = "ali";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Alice"], window.ShownRows.Select(r => r.Name));
            Assert.Equal(["Alice"], Find<TileGrid>(window, "RosterTiles").Keys.Select(Path.GetFileNameWithoutExtension));
            Assert.Equal("1 of 5", Find<TextBlock>(window, "CountText").Text);

            search.Text = "nosuchspecies";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Mystic"], window.ShownRows.Select(r => r.Name));

            search.Text = "bob.yml";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Bob"], window.ShownRows.Select(r => r.Name));

            search.Text = "zzz";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.ShownRows);
            Assert.Equal("Nothing matches the search.", Find<TextBlock>(window, "EmptyText").Text);

            search.Text = "";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(5, window.ShownRows.Count);
            Assert.False(Find<TextBlock>(window, "EmptyText").IsVisible);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task The_Grid_and_List_buttons_switch_views_and_keep_the_choice_of_character()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, _, _) =>
        {
            var tiles = Find<TileGrid>(window, "RosterTiles");
            var grid = Find<DataGrid>(window, "RosterGrid");
            Assert.True(window.GridShown);
            Assert.True(tiles.IsVisible);
            Assert.False(grid.IsVisible);
            Assert.Contains("on", Find<Button>(window, "GridButton").Classes);

            Click(window, "ListButton");
            Assert.False(window.GridShown);
            Assert.False(tiles.IsVisible);
            Assert.True(grid.IsVisible);
            Assert.Contains("on", Find<Button>(window, "ListButton").Classes);
            Assert.DoesNotContain("on", Find<Button>(window, "GridButton").Classes);
            Assert.Equal(window.ShownRows, grid.ItemsSource!.Cast<RosterRow>());

            grid.SelectedItem = window.ShownRows.Single(r => r.Name == "Bob");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([window.ShownRows.Single(r => r.Name == "Bob").Entry.Path], window.Chosen);
            Click(window, "GridButton");
            Assert.True(window.GridShown);
            Assert.Equal(window.Chosen[0], tiles.SelectedKey);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task The_buttons_wait_for_a_character_that_can_be_read()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, _, _) =>
        {
            var (open, copy, group) = (Find<Button>(window, "OpenButton"), Find<Button>(window, "DuplicateButton"), Find<Button>(window, "GroupButton"));
            Assert.False(open.IsEnabled || copy.IsEnabled || group.IsEnabled);

            Select(window, "broken.yml");
            Assert.False(open.IsEnabled || copy.IsEnabled || group.IsEnabled);

            Select(window, "Alice");
            Assert.True(open.IsEnabled && copy.IsEnabled && group.IsEnabled);

            // Two at once: they can go in a picture, but not be opened or copied together.
            Select(window, "Alice", "Bob");
            Assert.False(open.IsEnabled || copy.IsEnabled);
            Assert.True(group.IsEnabled);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Open_hands_the_chosen_path_to_the_caller_and_closes_the_window()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, calls, _) =>
        {
            var closed = false;
            window.Closed += (_, _) => closed = true;
            Select(window, "Alice");
            Click(window, "OpenButton");
            Assert.Equal([Path.Combine(folder, "Alice.yml")], calls.Opened);
            Assert.True(closed);
            Assert.Empty(calls.Grouped);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Double_clicking_a_character_opens_it_but_a_file_that_cannot_be_read_does_not()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, calls, _) =>
        {
            var tiles = Find<TileGrid>(window, "RosterTiles");
            var broken = tiles.TileFor(Path.Combine(folder, "broken.yml"))!;
            DoubleTap(window, broken);
            Assert.Empty(calls.Opened);

            var alice = tiles.TileFor(Path.Combine(folder, "Alice.yml"))!;
            DoubleTap(window, alice);
            Assert.Equal([Path.Combine(folder, "Alice.yml")], calls.Opened);
            return Task.CompletedTask;
        });
    }

    private static void DoubleTap(Window window, Control target)
    {
        var pointer = new Pointer(0, PointerType.Mouse, true);
        var release = new PointerReleasedEventArgs(target, pointer, window, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
        target.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public async Task Add_to_Group_Picture_hands_every_chosen_character_to_the_caller()
    {
        Fixture(out var folder);
        await InRoster(folder, (window, calls, _) =>
        {
            Select(window, "Alice", "Bob", "broken.yml");
            Click(window, "GroupButton");
            Assert.Single(calls.Grouped);
            // The file that could not be read is left out.
            Assert.Equal([Path.Combine(folder, "Alice.yml"), Path.Combine(folder, "Bob.yml")], calls.Grouped[0].Order());
            Assert.Empty(calls.Opened);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Duplicate_makes_a_copy_beside_the_file_never_over_one_and_leaves_the_original_alone()
    {
        Fixture(out var folder);
        var original = Path.Combine(folder, "Alice.yml");
        var bytes = File.ReadAllBytes(original);
        var modified = File.GetLastWriteTimeUtc(original);
        await InRoster(folder, async (window, calls, _) =>
        {
            Select(window, "Alice");
            Click(window, "DuplicateButton");
            var first = Path.Combine(folder, "Alice (copy).yml");
            DemoRoomTests.WaitFor(() => window.Chosen is [var only] && only == first && window.Ready.IsCompleted && window.AllRows.Count == 6);
            Assert.Equal(bytes, File.ReadAllBytes(first));
            Assert.Equal(["Alice", "Alice", "Bob", "broken.yml", "Mystic", "notacharacter.yml"], window.AllRows.Select(r => r.Name));
            // The copy is chosen once listed, so it can be opened or copied at once.
            Assert.Equal([first], window.Chosen);
            Assert.Contains("Alice (copy).yml", Find<TextBlock>(window, "StatusText").Text);

            // A name taken already is not written over.
            File.WriteAllText(Path.Combine(folder, "Alice (copy 2).yml"), "taken");
            Find<DataGrid>(window, "RosterGrid").SelectedItem = window.ShownRows.Single(r => r.Entry.FileName == "Alice.yml");
            Dispatcher.UIThread.RunJobs();
            await window.DuplicateAsync();
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(folder, "Alice (copy 3).yml")));
            Assert.Equal("taken", File.ReadAllText(Path.Combine(folder, "Alice (copy 2).yml")));
            Assert.Equal(bytes, File.ReadAllBytes(first));
            // No temporary file is left behind.
            Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith(".tmp"));
            Assert.Empty(calls.Opened);
        });
        Assert.Equal(bytes, File.ReadAllBytes(original));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(original));
    }

    [Fact]
    public void A_copy_is_refused_for_a_file_over_the_size_a_character_may_be_and_leaves_nothing_behind()
    {
        var folder = NewFolder();
        var huge = Path.Combine(folder, "Huge.yml");
        File.WriteAllText(huge, Character("Huge") + "# " + new string('x', 1_100_000) + "\n");
        Assert.Throws<FormatException>(() => RosterScan.Duplicate(huge));
        Assert.Equal([huge], Directory.GetFiles(folder));
        Assert.Throws<FileNotFoundException>(() => RosterScan.Duplicate(Path.Combine(folder, "gone.yml")));
        Assert.Equal([huge], Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Refresh_reads_the_folder_again_and_keeps_the_choice_that_is_still_there()
    {
        Fixture(out var folder);
        await InRoster(folder, async (window, _, _) =>
        {
            Select(window, "Bob");
            File.WriteAllText(Path.Combine(folder, "Carol.yml"), Character("Carol"));
            File.Delete(Path.Combine(folder, "Mystic.yml"));
            Click(window, "RefreshButton");
            await window.Ready;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Alice", "Bob", "broken.yml", "Carol", "notacharacter.yml"], window.AllRows.Select(r => r.Name));
            Assert.Equal([Path.Combine(folder, "Bob.yml")], window.Chosen);
            Assert.True(Find<Button>(window, "OpenButton").IsEnabled);
        });
    }

    [Fact]
    public async Task Another_folder_replaces_the_rows_and_is_reported_to_be_kept()
    {
        Fixture(out var folder);
        var other = NewFolder();
        File.WriteAllText(Path.Combine(other, "Zed.yml"), Character("Zed"));
        await InRoster(folder, async (window, calls, _) =>
        {
            await window.SetFolderAsync(other);
            Assert.Equal(["Zed"], window.AllRows.Select(r => r.Name));
            Assert.Equal(other, window.Folder);
            Assert.Equal(other, Find<TextBlock>(window, "FolderText").Text);
            Assert.Equal([other], calls.Folders);
            Assert.Empty(window.Chosen);
        });
    }

    [Fact]
    public async Task Closing_while_the_folder_is_being_read_or_fitted_neither_throws_nor_draws_afterwards()
    {
        var folder = NewFolder();
        for (var i = 0; i < 300; i++)
            File.WriteAllText(Path.Combine(folder, $"Person {i:000}.yml"), Character($"Person {i:000}"));
        var ct = TestContext.Current.CancellationToken;
        await using var editor = TestForks.Session();
        await editor.LoadForkAsync(TestForks.A, update: false, ct: ct);
        editor.NewCharacter("Human");
        await HeadlessApp.Session.Dispatch(async () =>
        {
            // Closed straight away, before the read finishes.
            var early = new RosterWindow(editor, folder, _ => { }, _ => { }, _ => { });
            early.Show();
            early.Close();
            await early.Ready;

            // Closed part way through fitting.
            var late = new RosterWindow(editor, folder, _ => { }, _ => { }, _ => { });
            late.Show();
            for (var i = 0; i < 400 && late.AllRows.Count == 0; i++)
                await Task.Delay(5, ct);
            late.Close();
            await late.Ready;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(300, late.AllRows.Count);
            return true;
        }, ct);
    }

    [Fact]
    public async Task Refreshing_over_and_over_lets_go_of_the_old_pictures_without_error()
    {
        Fixture(out var folder);
        await InRoster(folder, async (window, _, _) =>
        {
            for (var i = 0; i < 5; i++)
            {
                await window.RefreshAsync();
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(5, window.AllRows.Count);
            Assert.All(window.AllRows.Where(r => r.Entry.IsCharacter), r => Assert.NotNull(r.Member));
        });
    }

    [Fact]
    public void The_roster_folder_is_kept_with_the_settings_and_older_settings_still_read()
    {
        var kept = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { RosterFolder = "/some/folder", Autosave = false }))!;
        Assert.Equal("/some/folder", kept.RosterFolder);
        Assert.False(kept.Autosave);
        Assert.Null(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings()))!.RosterFolder);
        // A settings file from before there was a roster.
        var older = JsonSerializer.Deserialize<AppSettings>("""{ "Autosave": false, "ShowAdultForks": true }""")!;
        Assert.Null(older.RosterFolder);
        Assert.False(older.Autosave);
        Assert.True(older.ShowAdultForks);
    }

    [Fact]
    public Task The_File_menu_has_a_Character_Roster_item() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var file = (MenuItem)window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().First(m => (string?)m.Header == "_File");
        Assert.Contains(file.Items.OfType<MenuItem>(), m => (string?)m.Header == "Character _Roster...");
        return Task.CompletedTask;
    });
}
