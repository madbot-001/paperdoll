using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Controls;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

// Undo, recent files, the character counter, the Messages tab label, the toolbar's new buttons
// and the first question.
public class EditorWorkflowTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Button Tool(MainWindow window, string content) =>
        Find<Border>(window, "Toolbar").GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == content);

    private static List<T> InPage<T>(MainWindow window) where T : Control => Find<Grid>(window, "Inspector").GetVisualDescendants().OfType<T>().ToList();

    private static void Keys(MainWindow window, Key key, PhysicalKey physical, string symbol, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, physical, symbol);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Private<T>(MainWindow window, string method, params object?[] args) =>
        (T)typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args)!;

    private static string[] RecentNames(MainWindow window) =>
        Find<MenuItem>(window, "RecentMenu").Items.OfType<MenuItem>().Select(i => i.Header as string ?? "").ToArray();

    [Fact]
    public Task Random_then_Undo_gives_the_character_back_and_Redo_takes_it_forward() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var undo = Tool(window, "Undo");
        var start = editor.File!.ToYaml();
        Assert.False(undo.IsEnabled);
        Assert.False(Find<MenuItem>(window, "UndoItem").IsEnabled);

        Click(Tool(window, "Random"));
        var random = editor.File!.ToYaml();
        Assert.NotEqual(start, random);
        Assert.True(undo.IsEnabled);
        Assert.True(Find<MenuItem>(window, "UndoItem").IsEnabled);
        Assert.False(Find<MenuItem>(window, "RedoItem").IsEnabled);

        Click(undo);
        Assert.Equal(start, editor.File!.ToYaml());
        Assert.False(undo.IsEnabled);
        Assert.True(Find<MenuItem>(window, "RedoItem").IsEnabled);

        Find<MenuItem>(window, "RedoItem").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(random, editor.File!.ToYaml());
        Assert.True(undo.IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Ctrl_Z_undoes_and_Ctrl_Y_and_Ctrl_Shift_Z_redo() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var start = editor.File!.ToYaml();
        Click(Tool(window, "Random"));
        var random = editor.File!.ToYaml();

        Keys(window, Key.Z, PhysicalKey.Z, "z", RawInputModifiers.Control);
        Assert.Equal(start, editor.File!.ToYaml());
        Keys(window, Key.Y, PhysicalKey.Y, "y", RawInputModifiers.Control);
        Assert.Equal(random, editor.File!.ToYaml());
        Keys(window, Key.Z, PhysicalKey.Z, "z", RawInputModifiers.Control);
        Assert.Equal(start, editor.File!.ToYaml());
        Keys(window, Key.Z, PhysicalKey.Z, "Z", RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(random, editor.File!.ToYaml());
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_slider_drag_is_one_step_for_the_window_too() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var start = editor.File!.ToYaml();
        var apply = typeof(MainWindow).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var age in new[] { 21, 22, 23 })
            apply.Invoke(window, [(Func<EditorSession, IReadOnlyList<Core.Profiles.RuleFix>>)(s => s.Edit(f => f.Age = age)), true]);
        // The pause after a drag, which the window's timer notices.
        editor.EndLiveEdit();
        TabTests.Apply(window, s => s.Edit(f => f.Name = "After Drag"));

        Click(Tool(window, "Undo"));
        Assert.Equal(23, editor.File!.Age);
        Click(Tool(window, "Undo"));
        Assert.Equal(start, editor.File!.ToYaml());
        Assert.False(Tool(window, "Undo").IsEnabled);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Undo_marks_the_character_unsaved_and_a_new_character_starts_a_new_history() => TabTests.OnWindow(TestForks.A, async (window, editor) =>
    {
        Click(Tool(window, "Random"));
        Click(Tool(window, "Random"));
        Click(Tool(window, "Undo"));
        Assert.EndsWith(" * - Paperdoll", window.Title);
        Assert.True(editor.CanUndo);

        editor.NewCharacter("Human");
        TabTests.Apply(window, s => s.LastFixes);
        Assert.False(editor.CanUndo);
        Assert.False(Tool(window, "Undo").IsEnabled);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Undo_after_adding_a_marking_leaves_a_page_that_still_shows() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        TabTests.Apply(window, s => s.ChangeSpecies("Lizard"));
        window.ShowTab(Markings);
        TabTests.Apply(window, s => s.AddMarking("Torso", "Chest", "Scar"));
        Assert.Equal("Scar", Assert.Single(editor.Look!.Markings["Torso"]["Chest"]).Id);

        Click(Tool(window, "Undo"));
        Dispatcher.UIThread.RunJobs();

        Assert.False(editor.Look!.Markings.TryGetValue("Torso", out var torso) && torso.TryGetValue("Chest", out var chest) && chest.Count > 0);
        Assert.Equal(Markings, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Recent_lists_the_newest_files_once_each_up_to_eight_and_Clear_list_empties_it() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        Assert.Equal(["(none yet)"], RecentNames(window));

        for (var i = 1; i <= 10; i++)
            Private<object?>(window, "AddRecent", $"/made/up/folder/person{i}.yml");
        Private<object?>(window, "AddRecent", "/made/up/folder/person5.yml");

        var names = RecentNames(window);
        Assert.Equal(["person5.yml", "person10.yml", "person9.yml", "person8.yml", "person7.yml", "person6.yml", "person4.yml", "person3.yml"], names.Take(8));
        Assert.Equal(["Clear list"], names.Skip(8).Where(n => n != ""));

        var items = Find<MenuItem>(window, "RecentMenu").Items.OfType<MenuItem>().ToList();
        Assert.Equal("/made/up/folder/person5.yml", ToolTip.GetTip(items[0]));
        items[^1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["(none yet)"], RecentNames(window));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Two_recent_files_of_one_name_show_their_folders() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        Private<object?>(window, "AddRecent", "/made/up/one/person.yml");
        Private<object?>(window, "AddRecent", "/made/up/two/person.yml");

        Assert.Equal(["person.yml  (two)", "person.yml  (one)"], RecentNames(window).Take(2));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_recent_file_that_is_gone_is_dropped_with_a_word_about_it() => TabTests.OnWindow(TestForks.A, async (window, editor) =>
    {
        var folder = Directory.CreateTempSubdirectory("paperdoll-recent-").FullName;
        try
        {
            var here = Path.Combine(folder, "person.yml");
            File.WriteAllText(here, editor.Normalized(editor.File!.ToYaml()));
            var gone = Path.Combine(folder, "gone.yml");
            Private<object?>(window, "AddRecent", here);
            Private<object?>(window, "AddRecent", gone);

            await Private<Task>(window, "OpenRecentAsync", gone);
            Assert.Equal("person.yml", RecentNames(window)[0]);
            Assert.DoesNotContain("gone.yml", RecentNames(window));
            Assert.Equal("gone.yml is no longer there, so it is off the list.", Find<TextBlock>(window, "StatusText").Text);

            editor.Edit(f => f.Name = "Other Person");
            await Private<Task>(window, "OpenRecentAsync", here);
            Assert.StartsWith("Opened person.yml", Find<TextBlock>(window, "StatusText").Text);
            Assert.NotEqual("Other Person", editor.File!.Name);
            Assert.False(editor.CanUndo);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task The_description_counts_its_characters_against_the_fork_limit_and_turns_amber_near_it() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var max = editor.Fork!.MaxFlavorTextLength;
        window.ShowTab(Description);
        var counter = InPage<TextBlock>(window).Single(t => t.Text?.EndsWith($" / {max}") == true);
        var box = InPage<TextBox>(window).Single(t => t.AcceptsReturn);
        Assert.Equal($"0 / {max}", counter.Text);
        Assert.DoesNotContain("warning", counter.Classes);

        box.Text = new string('a', 100);
        Assert.Equal($"100 / {max}", counter.Text);
        Assert.DoesNotContain("warning", counter.Classes);

        box.Text = new string('a', (int)(max * 0.95));
        Assert.Contains("warning", counter.Classes);
        Assert.Null(ToolTip.GetTip(counter));

        box.Text = new string('a', max + 5);
        Assert.Contains("warning", counter.Classes);
        Assert.Equal($"The game keeps the first {max} characters.", ToolTip.GetTip(counter));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_physical_description_on_IC_Info_has_a_counter_and_the_other_texts_have_none() => TabTests.OnWindow(TestForks.D, (window, editor) =>
    {
        window.ShowTab(IcInfo);

        var counters = InPage<TextBlock>(window).Where(t => t.Text is { } text && System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d+ / \d+$")).ToList();
        Assert.Equal($"0 / {editor.Fork!.MaxFlavorTextLength}", Assert.Single(counters).Text);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Messages_tab_is_amber_while_it_has_messages() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        var messages = Find<TabStripPanel>(window, "TabStrip").Children.OfType<RadioButton>().Single(b => (EditorTab)b.Tag! == Messages);
        TabTests.Apply(window, s => s.Edit(f => f.Name = "Quiet Person"));
        Assert.Empty(editor.LastFixes);
        Assert.Equal("Messages", messages.Content);
        Assert.DoesNotContain("alert", messages.Classes);

        // An age the game would not take, which the rules change and say so.
        TabTests.Apply(window, s => s.Edit(f => f.Age = 5000));
        Assert.NotEmpty(editor.LastFixes);
        Assert.Equal($"Messages ({editor.LastFixes.Count})", messages.Content);
        Assert.Contains("alert", messages.Classes);

        TabTests.Apply(window, s => s.Edit(f => f.Name = "Quiet Person Again"));
        Assert.Equal("Messages", messages.Content);
        Assert.DoesNotContain("alert", messages.Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_toolbar_has_Save_beside_Open_and_Export_and_one_Forks_button_beside_the_fork() => TabTests.OnWindow(TestForks.A, (window, _) =>
    {
        var toolbar = Find<Border>(window, "Toolbar").GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).ToList();

        Assert.Equal(["Open...", "Save", "Export..."], toolbar.Skip(toolbar.IndexOf("Open...")).Take(3));
        Assert.Equal(["Update", "Forks..."], toolbar.Skip(toolbar.IndexOf("Update")).Take(2));
        Assert.DoesNotContain("Match server...", toolbar);
        Assert.Equal("Choose a fork, match a server, or manage downloads", ToolTip.GetTip(Find<Border>(window, "Toolbar").GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Forks...")) as string);
        Assert.Equal(["Random", "▾", "Undo"], toolbar.Skip(toolbar.IndexOf("Random")).Take(3));
        Assert.Contains("click Import", ToolTip.GetTip(Find<Button>(window, "ExportButton")) as string);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_button_shows_its_word_for_a_moment_and_gets_its_own_back() => TabTests.OnWindow(TestForks.A, async (window, _) =>
    {
        var save = Find<Button>(window, "SaveButton");

        Private<object?>(window, "Flash", save, "Save", "Saved");
        Assert.Equal("Saved", save.Content);

        var until = DateTime.UtcNow.AddSeconds(6);
        while (save.Content as string != "Save" && DateTime.UtcNow < until)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal("Save", save.Content);
    });

    // Opens the first question over a window, lets the test choose, presses Continue and gives its answer.
    private static async Task<SourceChoice?> Ask(string? noLauncher, bool ready, Action<SourceWindow> test)
    {
        SourceChoice? answer = null;
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var owner = new Window { Width = 300, Height = 200 };
            owner.Show();
            var ask = new SourceWindow(noLauncher, ready);
            var shown = ask.ShowDialog<SourceChoice?>(owner);
            Dispatcher.UIThread.RunJobs();
            test(ask);
            ask.FindControl<Button>("ContinueButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            answer = await shown;
            owner.Close();
            return true;
        }, TestContext.Current.CancellationToken);
        return answer;
    }

    [Fact]
    public async Task The_first_question_offers_matching_a_server_beside_the_other_choices()
    {
        var answer = await Ask(null, false, ask =>
        {
            var server = ask.FindControl<RadioButton>("ServerChoice")!;
            Assert.True(server.IsEnabled);
            Assert.Equal("Match a server", server.Content);
            Assert.True(ask.FindControl<RadioButton>("DownloadChoice")!.IsChecked);
            Assert.False(ask.FindControl<TextBlock>("LauncherReady")!.IsVisible);
            server.IsChecked = true;
        });

        Assert.Equal(SourceChoice.Server, answer);
    }

    [Fact]
    public async Task Download_is_the_default_answer_unless_the_launcher_is_recommended()
    {
        Assert.Equal(SourceChoice.Download, await Ask(null, false, _ => { }));
        Assert.Equal(SourceChoice.Download, await Ask("No SS14 launcher was found on this computer.", true, _ => { }));
    }

    [Fact]
    public async Task A_recommended_launcher_is_already_chosen_and_another_choice_still_wins()
    {
        Assert.Equal(SourceChoice.Launcher, await Ask(null, true, ask =>
            Assert.True(ask.FindControl<RadioButton>("LauncherChoice")!.IsChecked)));
        Assert.Equal(SourceChoice.Download, await Ask(null, true, ask =>
            ask.FindControl<RadioButton>("DownloadChoice")!.IsChecked = true));
    }

    [Fact]
    public async Task A_launcher_that_was_found_is_recommended_in_one_line()
    {
        var answer = await Ask(null, true, ask =>
        {
            var line = ask.FindControl<TextBlock>("LauncherReady")!;
            Assert.True(line.IsVisible);
            Assert.Equal("Recommended: found your SS14 launcher. A fork it already holds needs no download.", line.Text);
            ask.FindControl<RadioButton>("LauncherChoice")!.IsChecked = true;
        });

        Assert.Equal(SourceChoice.Launcher, answer);
    }

    [Fact]
    public async Task A_missing_launcher_is_not_recommended_and_cannot_be_chosen()
    {
        var answer = await Ask("No SS14 launcher was found on this computer.", true, ask =>
        {
            Assert.False(ask.FindControl<RadioButton>("LauncherChoice")!.IsEnabled);
            Assert.False(ask.FindControl<TextBlock>("LauncherReady")!.IsVisible);
            ask.FindControl<RadioButton>("LauncherChoice")!.IsChecked = true;
        });

        Assert.Equal(SourceChoice.Download, answer);
    }
}
