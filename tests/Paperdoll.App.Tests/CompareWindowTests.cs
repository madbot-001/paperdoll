using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>The Compare window, on made-up fork "a" with fork "b" downloaded beside it.</summary>
public class CompareWindowTests
{
    // The main window on a Lizard with a Scar in fork A; fork B is downloaded but not loaded.
    private static async Task OnWindow(Func<MainWindow, EditorSession, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = TestForks.Store();
        await store.SyncAsync(TestForks.B, ct);
        await using var editor = new EditorSession(store);
        await editor.LoadForkAsync(TestForks.A, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.Edit(f => f.Name = "Kept Person");
        editor.ChangeSpecies("Lizard");
        editor.AddMarking("Torso", "Chest", "Scar");

        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                await test(window, editor);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, ct);
    }

    private static CompareWindow Open(EditorSession session, CompareMode mode, string? saved = null)
    {
        var dialog = new CompareWindow(session, mode, saved, _ => Task.FromResult<IReadOnlyList<ForkInfo>>([TestForks.B]));
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    // A fork list starts the preview of its first fork, which is then what is pending.
    private static async Task Settle(CompareWindow dialog)
    {
        await dialog.Pending;
        Dispatcher.UIThread.RunJobs();
    }

    private static string Text(Window dialog, string name) => dialog.FindControl<TextBlock>(name)!.Text ?? "";

    private static int GridRows(Window dialog) => dialog.FindControl<DataGrid>("DiffGrid")!.ItemsSource!.Cast<object>().Count();

    private static string TempFile(string text)
    {
        var path = Path.Combine(TestData.Directory, $"compare-{Guid.NewGuid():N}.yml");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public Task The_menu_items_are_there() => OnWindow((window, _) =>
    {
        var headers = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>()).Select(m => m.Header as string).ToList();

        Assert.Contains("Co_mpare...", headers);
        Assert.Contains("_Preview on another fork...", headers);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Saved_file_mode_lists_the_edits_since_saving() => OnWindow(async (window, editor) =>
    {
        var saved = TempFile(editor.Export());
        editor.Edit(f => f.Name = "Renamed Person");
        editor.SetEyes(Core.Rendering.Rgba.Parse("#336699"));

        var dialog = Open(editor, CompareMode.SavedFile, saved);
        try
        {
            await Settle(dialog);

            Assert.Equal(CompareMode.SavedFile, dialog.Mode);
            Assert.Contains(new CharacterDiffRow("Identity", "Name", "Kept Person", "Renamed Person", CharacterDiffKind.Changed), dialog.Rows);
            Assert.Contains(dialog.Rows, r => r is { Area: "Colours", Field: "Eyes", After: "#336699" });
            Assert.Equal("2 changes", Text(dialog, "SummaryText"));
            Assert.Equal(2, GridRows(dialog));
            Assert.True(dialog.HasBeforePicture);
            Assert.True(dialog.HasAfterPicture);
            Assert.False(dialog.FindControl<Button>("SwitchButton")!.IsVisible);
        }
        finally
        {
            dialog.Close();
        }
        Assert.False(dialog.HasBeforePicture);
        Assert.False(dialog.HasAfterPicture);
        // The character is as it was.
        Assert.Equal("Renamed Person", editor.File!.Name);
    });

    [Fact]
    public Task Without_a_saved_file_the_window_says_so() => OnWindow(async (window, _) =>
    {
        var dialog = (CompareWindow)typeof(MainWindow).GetMethod("MakeCompareWindow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [CompareMode.SavedFile])!;
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await Settle(dialog);
            Assert.Empty(dialog.Rows);
            Assert.Contains("not been saved", Text(dialog, "StatusText"));
            Assert.Equal("No differences", Text(dialog, "SummaryText"));
        }
        finally
        {
            dialog.Close();
        }
    });

    [Fact]
    public Task File_mode_reads_another_yml_and_the_filters_narrow_the_table() => OnWindow(async (window, editor) =>
    {
        var other = TempFile(editor.Export().Replace("Kept Person", "Someone Else", StringComparison.Ordinal).Replace("Lizard", "Human", StringComparison.Ordinal));
        var dialog = Open(editor, CompareMode.SavedFile);
        try
        {
            await dialog.CompareWithFileAsync(other);
            await Settle(dialog);

            Assert.Equal(CompareMode.OtherFile, dialog.Mode);
            Assert.Contains(new CharacterDiffRow("Identity", "Name", "Someone Else", "Kept Person", CharacterDiffKind.Changed), dialog.Rows);
            Assert.Contains(new CharacterDiffRow("Identity", "Species", "Human", "Lizard", CharacterDiffKind.Changed), dialog.Rows);
            var all = dialog.Rows.Count;
            Assert.Equal($"{all} changes", Text(dialog, "SummaryText"));

            dialog.FindControl<TextBox>("SearchBox")!.Text = "species";
            Dispatcher.UIThread.RunJobs();
            var shown = Assert.Single(dialog.ShownRows);
            Assert.Equal("Species", shown.Field);
            Assert.Equal(1, GridRows(dialog));
            Assert.Equal($"{all} changes (1 shown)", Text(dialog, "SummaryText"));

            dialog.FindControl<TextBox>("SearchBox")!.Text = "";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(all, GridRows(dialog));

            // A file that is not a character says so, and lists nothing.
            await dialog.CompareWithFileAsync(TempFile("just: text\n"));
            await Settle(dialog);
            Assert.Empty(dialog.Rows);
            Assert.Contains("not a character file", Text(dialog, "StatusText"));
        }
        finally
        {
            dialog.Close();
        }
    });

    [Fact]
    public Task Fork_mode_previews_a_downloaded_fork_without_switching() => OnWindow(async (window, editor) =>
    {
        var before = editor.Export();
        var dialog = Open(editor, CompareMode.Fork);
        try
        {
            await Settle(dialog);

            var picker = dialog.FindControl<ComboBox>("ForkPicker")!;
            Assert.True(picker.IsVisible);
            Assert.Equal([TestForks.B], picker.Items.OfType<ForkInfo>());
            Assert.Same(TestForks.B, picker.SelectedItem);
            Assert.Contains(new CharacterDiffRow("Identity", "Species", "Lizard", "Human", CharacterDiffKind.Changed), dialog.Rows);
            Assert.Contains(dialog.Rows, r => r.Kind == CharacterDiffKind.RuleFix && r.Field == "species");
            Assert.Matches(@"^\d+ changes?, \d+ rule fix(es)?$", Text(dialog, "SummaryText"));
            Assert.True(dialog.HasAfterPicture);
            Assert.True(dialog.FindControl<Button>("SwitchButton")!.IsEnabled);

            // Only changes leaves the rule fixes out.
            dialog.FindControl<CheckBox>("OnlyChangesBox")!.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(dialog.ShownRows, r => r.Kind == CharacterDiffKind.RuleFix);
            Assert.EndsWith("shown)", Text(dialog, "SummaryText"));

            // Nothing was switched or changed.
            Assert.Equal("a", editor.Fork!.Id);
            Assert.Equal(before, editor.Export());
        }
        finally
        {
            dialog.Close();
        }
    });

    [Fact]
    public Task Closing_while_a_fork_loads_does_not_throw() => OnWindow(async (window, editor) =>
    {
        var store = (MemoryForkStore)editor.Store;
        store.CommitHold = new TaskCompletionSource();
        var dialog = Open(editor, CompareMode.Fork);
        // The list is made and its first fork picked; the preview now waits on the store.
        Dispatcher.UIThread.RunJobs();
        var loading = dialog.Pending;
        Assert.False(loading.IsCompleted);

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
        await loading;
        store.CommitHold = null;

        Assert.False(dialog.HasBeforePicture);
        Assert.False(dialog.HasAfterPicture);
        Assert.Null(dialog.Choice);
        Assert.Equal("a", editor.Fork!.Id);
    });

    [Fact]
    public Task Switch_closes_with_the_fork_and_the_main_window_loads_it() => OnWindow(async (window, editor) =>
    {
        var dialog = Open(editor, CompareMode.Fork);
        await Settle(dialog);
        var switchButton = dialog.FindControl<Button>("SwitchButton")!;

        switchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Same(TestForks.B, dialog.Choice);
        Assert.False(dialog.IsVisible);
        var switched = (Task<bool>)typeof(MainWindow).GetMethod("SwitchAfterCompareAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [dialog.Choice])!;
        Assert.True(await switched);
        Assert.Equal("b", editor.Fork!.Id);
        Assert.Equal("Human", editor.Look!.Species);
        // Switching back restores what fork B's rules dropped, as any switch does.
        Assert.True(editor.ChangedBySwitch);
    });

    [Fact]
    public void Only_downloaded_editable_forks_other_than_the_loaded_one_are_offered()
    {
        var deltav = KnownForks.Find("deltav")!;
        var upstream = KnownForks.Find("upstream")!;
        var adult = KnownForks.All.FirstOrDefault(f => f.Adult && new ForkStatus(f, null).Editable);
        var statuses = new List<ForkStatus> { new(deltav, "c1"), new(upstream, "c2"), new(KnownForks.All.First(f => f.Id is not ("deltav" or "upstream")), null) };
        if (adult != null)
            statuses.Add(new ForkStatus(adult, "c3"));

        Assert.Equal([upstream], CompareWindow.Choosable(statuses, deltav, showAdult: false));
        if (adult != null)
            Assert.Contains(adult, CompareWindow.Choosable(statuses, deltav, showAdult: true));
    }
}
