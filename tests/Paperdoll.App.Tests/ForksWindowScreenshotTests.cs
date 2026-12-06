using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Servers;
using Paperdoll.Core.Store;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

public sealed class ForksWindowScreenshotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("paperdoll-forkshots-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Save(Window window, string folder, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
        frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    /// <summary>
    /// Takes pictures of the Forks window on both tabs at its default size, over made-up servers and
    /// downloads (nothing is fetched). Set PAPERDOLL_FORKS_OUT to a folder.
    /// </summary>
    [Fact]
    public async Task Forks_window_screenshots()
    {
        var output = Environment.GetEnvironmentVariable("PAPERDOLL_FORKS_OUT");
        Assert.SkipWhen(output == null, "Set PAPERDOLL_FORKS_OUT to a folder to take pictures of the Forks window.");
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(output!);

        var servers = new FakeServers
        {
            Compare = (_, _) => """{"status":"ahead","ahead_by":12,"behind_by":0}""",
        };
        var downloads = new MemoryForkStore();
        await downloads.SyncToCommitAsync(KnownForks.Find("deltav")!, FakeServers.A, ct);
        await downloads.SyncToCommitAsync(KnownForks.Find("carpmosia")!, FakeServers.C, ct);
        await using var session = servers.Session(downloads);
        var folder = TestGameFolders.Write(Directory.CreateDirectory(Path.Combine(_root, "wd")).FullName, "b");
        TestGameFolders.Git(folder, "https://github.com/space-wizards/space-station-14");
        await session.UseFolderAsync(KnownForks.Find("upstream")!, folder, ct);
        var matched = new Dictionary<string, MatchedServer> { ["deltav"] = new("Bar Same Build", FakeServers.A) };

        await HeadlessApp.Session.Dispatch(() =>
        {
            ForksWindow Open(ForksTab tab, bool technical = false)
            {
                var window = new ForksWindow(session, showTechnical: technical, initialTab: tab, matched: matched) { Width = 840, Height = 520 };
                window.Show();
                return window;
            }

            var forks = Open(ForksTab.Forks);
            DemoRoomTests.WaitFor(() => forks.FindControl<DataGrid>("ForkGrid")!.ItemsSource != null);
            var grid = forks.FindControl<DataGrid>("ForkGrid")!;
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().Single(r => r.Fork.Id == "deltav");
            Save(forks, output!, "forks-tab");
            forks.Close();

            var window = Open(ForksTab.Servers);
            var list = window.FindControl<DataGrid>("ServerGrid")!;
            DemoRoomTests.WaitFor(() => list.ItemsSource != null);
            Save(window, output!, "servers-tab-nothing-picked");
            foreach (var (name, picture) in new[]
            {
                ("Bar Same Build", "servers-matched"),
                ("Bar Other Build", "servers-different-build"),
                ("Ward Not Downloaded", "servers-not-downloaded"),
                ("Wizards Folder", "servers-folder-copy"),
                ("Mystery Fork", "servers-unknown-fork"),
                ("Offline Server", "servers-unreachable"),
            })
            {
                list.SelectedItem = list.ItemsSource!.Cast<ServerRow>().Single(r => r.Name == name);
                DemoRoomTests.WaitFor(() => window.FindControl<TextBlock>("RunsText")!.Text is { Length: > 0 } text && !text.StartsWith("Checking", StringComparison.Ordinal));
                if (name == "Bar Other Build")
                    DemoRoomTests.WaitFor(() => window.FindControl<TextBlock>("DistanceText")!.IsVisible);
                Save(window, output!, picture);
            }
            window.FindControl<CheckBox>("AdultBox")!.IsChecked = true;
            Save(window, output!, "servers-18-plus-shown");
            window.Close();

            var technical = Open(ForksTab.Servers, technical: true);
            DemoRoomTests.WaitFor(() => technical.FindControl<DataGrid>("ServerGrid")!.ItemsSource != null);
            Save(technical, output!, "servers-technical-details");
            technical.Close();
            return Task.FromResult(true);
        }, ct);
    }
}
