using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>Double-clicking a table's header sorts it both ways, and must not act on the row that is chosen.</summary>
public class TableHeaderTests
{
    private static void DoubleClick(Window window, Visual on)
    {
        // Near its left end: the middle of a Jobs row holds buttons of its own.
        var at = on.TranslatePoint(new Point(20, on.Bounds.Height / 2), window)!.Value;
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(at, MouseButton.Left);
            // A window that closes with its answer does so on the second press.
            if (!window.IsVisible)
                break;
            window.MouseUp(at, MouseButton.Left);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void DoubleClickHeader(Window window, DataGrid grid)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        DoubleClick(window, grid.GetVisualDescendants().OfType<DataGridColumnHeader>().First(h => h.IsVisible && h.Bounds.Width > 40));
    }

    private static void DoubleClickChosenRow(Window window, DataGrid grid)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        DoubleClick(window, grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => r.IsVisible && r.DataContext == grid.SelectedItem));
    }

    // Opens a window that closes with an answer, and says whether each double-click closed it.
    private static Task<(bool Header, bool Row)> Closes<T>(Func<T> make, Func<T, DataGrid> choose) where T : Window =>
        HeadlessApp.Session.Dispatch(async () =>
        {
            var owner = new Window();
            owner.Show();
            var window = make();
            var shown = window.ShowDialog<object?>(owner);
            var grid = choose(window);
            DoubleClickHeader(window, grid);
            var header = shown.IsCompleted;
            var row = header;
            if (!header)
            {
                DoubleClickChosenRow(window, grid);
                row = shown.IsCompleted;
            }
            window.Close();
            owner.Close();
            await shown;
            return (header, row);
        }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Forks()
    {
        await using var editor = TestForks.Session();

        Assert.Equal((false, true), await Closes(() => new ForksWindow(editor) { Width = 800, Height = 440 }, window =>
        {
            var grid = window.FindControl<DataGrid>("ForkGrid")!;
            DemoRoomTests.WaitFor(() => grid.ItemsSource != null);
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().First(r => r.Fork.Id == "upstream");
            return grid;
        }));
    }

    [Fact]
    public async Task Servers()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();

        Assert.Equal((false, true), await Closes(() => new ForksWindow(session, initialTab: ForksTab.Servers) { Width = 840, Height = 520 }, window =>
        {
            var grid = window.FindControl<DataGrid>("ServerGrid")!;
            DemoRoomTests.WaitFor(() => grid.ItemsSource?.Cast<ServerRow>().Any() == true);
            grid.SelectedItem = grid.ItemsSource!.Cast<ServerRow>().Single(r => r.Name == "Ward Not Downloaded");
            DemoRoomTests.WaitFor(() => window.FindControl<Button>("MatchButton")!.IsEnabled);
            return grid;
        }));
    }

    [Fact]
    public async Task Launcher_builds()
    {
        var launcher = new TestLauncher(Path.Combine(TestData.Directory, "launcher-" + Guid.NewGuid().ToString("N")));
        launcher.AddBuild("wizards", TestGameFolders.Commit, new DateTime(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc), TestLauncher.Build("b"));
        var scan = Core.Store.LauncherCache.Scan([launcher.Folder]);

        // The only build it holds is chosen already.
        Assert.Equal((false, true), await Closes(() => new LauncherBuildsWindow(scan, null), window => window.FindControl<DataGrid>("BuildGrid")!));
    }

    // Chooses the table's first row, then double-clicks its header and the row, reading what the main window shows after each.
    private static void ActsOnRowsOnly<T>(MainWindow window, string table, Func<T> read, object? row = null)
    {
        var grid = window.FindControl<DataGrid>(table)!;
        Dispatcher.UIThread.RunJobs();
        grid.SelectedItem = row ?? grid.ItemsSource!.Cast<object>().First();
        Dispatcher.UIThread.RunJobs();
        var before = read();
        DoubleClickHeader(window, grid);
        Assert.Equal(before, read());
        // Sorted twice, the row may be out of view.
        grid.ScrollIntoView(grid.SelectedItem, null);
        DoubleClickChosenRow(window, grid);
        Assert.NotEqual(before, read());
    }

    [Fact]
    public Task Traits() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        window.ShowTab(EditorTab.Traits);
        ActsOnRowsOnly(window, "TraitGrid", () => string.Join(',', editor.SelectedTraits()));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Jobs() => TabTests.OnWindow(TestForks.C, (window, editor) =>
    {
        window.ShowTab(EditorTab.Jobs);
        ActsOnRowsOnly(window, "JobGrid", () => editor.PreviewJob);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Markings() => TabTests.OnWindow(TestForks.A, (window, editor) =>
    {
        window.ShowTab(EditorTab.Markings);
        window.ShowPart("Torso/Chest");
        window.FindControl<Button>("MarkingsListButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ActsOnRowsOnly(window, "MarkingGrid", () => editor.Look!.Markings.Values.Sum(o => o.Values.Sum(l => l.Count)));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Species() => TabTests.OnWindow(TestForks.C, (window, _) =>
    {
        window.ShowSpeciesPicker();
        window.FindControl<Button>("SpeciesListButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ActsOnRowsOnly(window, "SpeciesGrid", () => window.PickingSpecies);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Gear()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var editor = new Core.Editing.EditorSession(TestForks.Store().Add("c", "Resources/Prototypes/hats.yml", """
            - type: roleLoadout
              id: JobPassenger
              groups: [ Hats ]
            - type: loadoutGroup
              id: Hats
              name: Hats
              loadouts: [ Cap ]
            - type: loadout
              id: Cap
              equipment:
                head: CapItem
            - type: entity
              id: CapItem
              name: cap
            """));
        await editor.LoadForkAsync(TestForks.C, update: false, ct: ct);
        editor.NewCharacter("Human");
        editor.PreviewJob = "Passenger";
        await HeadlessApp.Session.Dispatch(() =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.ShowPart("Outfit");
            Dispatcher.UIThread.RunJobs();
            var row = window.FindControl<DataGrid>("GearGrid")!.ItemsSource!.Cast<GearRow>().First(r => r.Group == "Hats");
            // The row opens its loadout group's page.
            ActsOnRowsOnly(window, "GearGrid", () => window.FindControl<TextBlock>("InspectorTitle")!.Text, row);
            window.Close();
            return Task.FromResult(true);
        }, ct);
    }
}
