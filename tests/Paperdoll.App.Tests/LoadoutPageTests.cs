using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

/// <summary>The Outfit page of the Loadout tab, on made-up fork "w".</summary>
public class LoadoutPageTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static Button? SetHigh(MainWindow window) =>
        TabTests.InPage<Button>(window).FirstOrDefault(b => b.Content as string == "Set High");

    [Fact]
    public Task The_page_does_not_repeat_the_spawn_list_the_table_shows() => TabTests.OnWindow(TestForks.W, (window, _) =>
    {
        window.ShowTab(Loadout);

        Assert.DoesNotContain(TabTests.InPage<TextBlock>(window), t => t.Text == "Spawns with");
        Assert.True(Find<DataGrid>(window, "GearGrid").IsEffectivelyVisible);
        Assert.NotEmpty(Find<DataGrid>(window, "GearGrid").ItemsSource!.Cast<GearRow>());
        // The page keeps its height to what it holds, and the table has the rest.
        var rows = Find<Grid>(window, "PageArea").RowDefinitions;
        Assert.True(rows[0].Height.IsAuto);
        Assert.True(rows[2].Height.IsStar);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_previewed_job_set_to_Never_says_so_and_Set_High_fixes_it_through_the_session() => TabTests.OnWindow(TestForks.W, (window, editor) =>
    {
        var job = editor.DressedJob()!;
        window.ShowTab(Loadout);
        editor.SetJobPriority(job, "Medium");
        window.ShowTab(Appearance);
        window.ShowTab(Loadout);
        Assert.Null(SetHigh(window));

        editor.SetJobPriority(job, "Never");
        editor.PreviewJob = job;
        window.ShowTab(Appearance);
        window.ShowTab(Loadout);
        Assert.Contains(TabTests.InPage<TextBlock>(window), t => t.Text?.EndsWith(" is set to Never on the Jobs tab") == true);

        SetHigh(window)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("High", editor.JobPriority(job));
        Assert.Null(SetHigh(window));
        Assert.DoesNotContain(TabTests.InPage<TextBlock>(window), t => t.Text?.EndsWith(" is set to Never on the Jobs tab") == true);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Set_High_is_one_undo_step() => TabTests.OnWindow(TestForks.W, (window, editor) =>
    {
        var job = editor.DressedJob()!;
        editor.SetJobPriority(job, "Never");
        editor.PreviewJob = job;
        window.ShowTab(Appearance);
        window.ShowTab(Loadout);
        var never = editor.File!.ToYaml();

        SetHigh(window)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("High", editor.JobPriority(job));

        Assert.True(editor.Undo());
        Assert.Equal(never, editor.File.ToYaml());
        Assert.Equal("Never", editor.JobPriority(job));
        // The step before it is the one that set Never.
        Assert.True(editor.CanUndo);
        return Task.CompletedTask;
    });
}
