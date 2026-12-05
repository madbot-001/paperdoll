using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Tests;
using static Paperdoll.App.EditorTab;

namespace Paperdoll.App.Tests;

/// <summary>The priority buttons, colours and Preview link in each row of the Jobs table, on made-up fork "c".</summary>
public class JobsTableTests
{
    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static DataGrid Grid(MainWindow window) => Find<DataGrid>(window, "JobGrid");

    private static void Show(MainWindow window)
    {
        window.ShowTab(Jobs);
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();
    }

    // The H, M, L and – buttons of the row, in order.
    private static List<Button> PriorityButtons(MainWindow window, JobRow row) =>
        Grid(window).GetVisualDescendants().OfType<DataGridRow>().First(r => r.DataContext is JobRow j && j.Id == row.Id)
            .GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("prio")).ToList();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task Each_row_has_four_buttons_and_the_one_set_is_coloured() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        var job = editor.Content!.Outfits.SelectableJobs().First().Id;
        editor.SetJobPriority(job, "Medium");
        Show(window);
        var row = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);

        var buttons = PriorityButtons(window, row);

        Assert.Equal(["H", "M", "L", "–"], buttons.Select(b => (string)b.Content!));
        Assert.Equal(["medium"], buttons.SelectMany(b => b.Classes).Where(c => c is "high" or "medium" or "low" or "never"));
        Assert.Contains("medium", buttons[1].Classes);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_priority_button_sets_that_priority_for_the_row() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        var job = editor.Content!.Outfits.SelectableJobs().First().Id;
        Show(window);
        var row = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);
        Assert.Equal("Never", editor.JobPriority(job));

        Click(PriorityButtons(window, row)[0]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("High", editor.JobPriority(job));

        // The row moved up with its priority; its buttons show the new one.
        row = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);
        Assert.Contains("high", PriorityButtons(window, row)[0].Classes);

        Click(PriorityButtons(window, row)[3]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Never", editor.JobPriority(job));
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_name_is_bold_only_while_the_job_is_set() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        var job = editor.Content!.Outfits.SelectableJobs().First().Id;
        editor.SetJobPriority(job, "Low");
        Show(window);
        FontWeight Weight()
        {
            var r = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);
            return Grid(window).GetVisualDescendants().OfType<DataGridRow>().First(x => ReferenceEquals(x.DataContext, r))
                .GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == r.Name).FontWeight;
        }

        Assert.Equal(FontWeight.SemiBold, Weight());
        TabTests.Apply(window, s => s.SetJobPriority(job, "Never"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(FontWeight.Normal, Weight());
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_Preview_link_dresses_the_preview_for_the_row_without_changing_the_priority() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        var job = editor.Content!.Outfits.SelectableJobs().Last().Id;
        Show(window);
        var row = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);
        var link = Grid(window).GetVisualDescendants().OfType<DataGridRow>().First(r => ReferenceEquals(r.DataContext, row))
            .GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("link"));

        Click(link);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(job, editor.PreviewJob);
        Assert.Equal("Never", editor.JobPriority(job));
        Assert.Equal(Jobs, window.ShownTab);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_priority_button_is_one_undo_step() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        var job = editor.Content!.Outfits.SelectableJobs().First().Id;
        Show(window);
        var start = editor.File!.ToYaml();
        var row = Grid(window).ItemsSource!.Cast<JobRow>().First(r => r.Id == job);

        Click(PriorityButtons(window, row)[0]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("High", editor.JobPriority(job));

        Assert.True(editor.Undo());
        Assert.Equal(start, editor.File.ToYaml());
        Assert.False(editor.CanUndo);
        Assert.True(editor.Redo());
        Assert.Equal("High", editor.JobPriority(job));
        return Task.CompletedTask;
    });
}
