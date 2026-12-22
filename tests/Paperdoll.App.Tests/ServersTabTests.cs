using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Servers;
using Paperdoll.Core.Store;
using Paperdoll.Core.Tests;

namespace Paperdoll.App.Tests;

/// <summary>The Match a server tab of the Forks window, over made-up servers (see <see cref="FakeServers"/>).</summary>
public sealed class ServersTabTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("paperdoll-servers-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly ForkInfo DeltaV = KnownForks.Find("deltav")!;
    private static readonly ForkInfo Upstream = KnownForks.Find("upstream")!;

    // A session whose Delta-V is downloaded at this commit.
    private static async Task<(EditorSession Session, FakeServers Servers, MemoryForkStore Downloads)> WithDeltaVAt(string commit)
    {
        var servers = new FakeServers();
        var downloads = new MemoryForkStore();
        await downloads.SyncToCommitAsync(DeltaV, commit, TestContext.Current.CancellationToken);
        return (servers.Session(downloads), servers, downloads);
    }

    private static Task<T> OnWindow<T>(EditorSession session, Func<ForksWindow, Task<T>> test, ForksTab tab = ForksTab.Servers, bool showAdult = false,
        bool technical = false, IReadOnlyDictionary<string, MatchedServer>? matched = null, Action<bool>? adultChanged = null) =>
        HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new ForksWindow(session, showAdult: showAdult, adultChanged: adultChanged, showTechnical: technical, initialTab: tab, matched: matched) { Width = 840, Height = 520 };
            window.Show();
            try
            {
                return await test(window);
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);

    private static T Find<T>(ForksWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static List<ServerRow> Servers(ForksWindow window) => Find<DataGrid>(window, "ServerGrid").ItemsSource?.Cast<ServerRow>().ToList() ?? [];

    private static void WaitForServers(ForksWindow window) => DemoRoomTests.WaitFor(() => Servers(window).Count > 0);

    private static void WaitForForks(ForksWindow window) => DemoRoomTests.WaitFor(() => Find<DataGrid>(window, "ForkGrid").ItemsSource != null);

    private static string Runs(ForksWindow window) => Find<TextBlock>(window, "RunsText").Text ?? "";

    private static string CopyLine(ForksWindow window) => Find<TextBlock>(window, "CopyText").IsVisible ? Find<TextBlock>(window, "CopyText").Text ?? "" : "";

    private static string Distance(ForksWindow window) => Find<TextBlock>(window, "DistanceText").IsVisible ? Find<TextBlock>(window, "DistanceText").Text ?? "" : "";

    private static bool CanMatch(ForksWindow window) => Find<Button>(window, "MatchButton").IsEnabled;

    // Picks a server in the list and waits until the strip has its answer.
    private static void Pick(ForksWindow window, string name)
    {
        WaitForServers(window);
        Find<DataGrid>(window, "ServerGrid").SelectedItem = Servers(window).Single(r => r.Name == name);
        WaitForAnswer(window);
    }

    private static void WaitForAnswer(ForksWindow window) =>
        DemoRoomTests.WaitFor(() => Runs(window) is { Length: > 0 } text && text != ForksWindow.StripHint && !text.StartsWith("Checking", StringComparison.Ordinal));

    private static void Click(ForksWindow window, string button) =>
        Find<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    // On the chosen row, where a double-click that chose it lands.
    private static void DoubleTap(DataGrid grid, Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var row = grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => r.IsVisible && r.DataContext == grid.SelectedItem);
        var pointer = new Pointer(0, PointerType.Mouse, true);
        var release = new PointerReleasedEventArgs(grid, pointer, window, default, 0, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left);
        row.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, release));
    }

    [Fact]
    public async Task The_Forks_tab_makes_no_request_and_the_hub_is_asked_once_when_the_other_tab_is_first_shown()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();

        await OnWindow(session, async window =>
        {
            WaitForForks(window);
            Assert.Equal(ForksTab.Forks, window.Tab);
            Assert.Empty(servers.Requests);

            var tabs = Find<TabControl>(window, "Tabs");
            tabs.SelectedItem = Find<TabItem>(window, "ServersPage");
            WaitForServers(window);
            Assert.Equal(1, servers.HubRequests);

            tabs.SelectedItem = Find<TabItem>(window, "ForksPage");
            tabs.SelectedItem = Find<TabItem>(window, "ServersPage");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, servers.HubRequests);
            return true;
        }, tab: ForksTab.Forks);
    }

    [Fact]
    public async Task Opening_on_the_Match_a_server_tab_asks_the_hub_once_and_lists_servers_most_played_first()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();

        var names = await OnWindow(session, window =>
        {
            WaitForServers(window);
            // Nothing picked: the strip says what to do, and nothing can be matched.
            Assert.Equal(ForksWindow.StripHint, Runs(window));
            Assert.False(CanMatch(window));
            Assert.False(Find<Button>(window, "CheckButton").IsEnabled);
            return Task.FromResult(Servers(window).Select(s => s.Name).ToList());
        });

        Assert.Equal(1, servers.HubRequests);
        Assert.Equal(["Bar Same Build", "Bar Other Build", "Ward Not Downloaded", "Wizards Folder", "Mystery Fork", "Marines", "Odd Version", "Offline Server", "Quiet Corner"], names);
    }

    [Fact]
    public async Task The_list_has_no_Players_column_and_the_Address_column_only_with_technical_details()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();

        string[] Headers(ForksWindow window) =>
            Find<DataGrid>(window, "ServerGrid").Columns.Where(c => c.IsVisible).Select(c => (string)c.Header).ToArray();

        Assert.Equal(["Server"], await OnWindow(session, window => Task.FromResult(Headers(window))));
        Assert.Equal(["Server", "Address"], await OnWindow(session, window => Task.FromResult(Headers(window)), technical: true));
    }

    [Fact]
    public async Task The_one_18_plus_box_filters_the_servers_by_the_hubs_tags_and_the_forks_too()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();
        var reported = new List<bool>();

        await OnWindow(session, window =>
        {
            WaitForServers(window);
            WaitForForks(window);
            var box = Find<CheckBox>(window, "AdultBox");
            Assert.Equal("Show 18+", box.Content);
            Assert.Equal(9, Servers(window).Count);
            Assert.DoesNotContain(Servers(window), s => s.Adult);
            // "18+:false" is a server saying it is not 18+.
            Assert.Contains(Servers(window), s => s.Name == "Bar Other Build");
            Assert.Equal("9 servers on the hub. 2 listed as 18+ are hidden; tick Show 18+ to see them.", Find<TextBlock>(window, "ServerStatusText").Text);
            Assert.DoesNotContain(Find<DataGrid>(window, "ForkGrid").ItemsSource!.Cast<ForkRow>(), r => r.Fork.Adult);

            box.IsChecked = true;
            Assert.Equal(11, Servers(window).Count);
            Assert.Equal(["Night Bar [18+]", "Velvet Room"], Servers(window).Where(s => s.Adult).Select(s => s.Name).Order());
            DemoRoomTests.WaitFor(() => Find<DataGrid>(window, "ForkGrid").ItemsSource!.Cast<ForkRow>().Any(r => r.Fork.Adult));

            box.IsChecked = false;
            Assert.Equal(9, Servers(window).Count);
            return Task.FromResult(true);
        }, adultChanged: reported.Add);

        Assert.Equal([true, false], reported);
    }

    [Fact]
    public async Task Typing_in_the_search_box_narrows_the_list_and_clears_a_pick_that_drops_out()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();

        await OnWindow(session, window =>
        {
            Pick(window, "Wizards Folder");
            Assert.NotEmpty(Runs(window));

            Find<TextBox>(window, "FilterBox").Text = "bar";

            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Bar Same Build", "Bar Other Build"], Servers(window).Select(s => s.Name));
            Assert.Null(Find<DataGrid>(window, "ServerGrid").SelectedItem);
            Assert.Equal(ForksWindow.StripHint, Runs(window));
            Assert.False(CanMatch(window));
            return Task.FromResult(true);
        });
    }

    [Theory]
    // Name, what it runs, what it says of the copy, whether Match is on.
    [InlineData("Bar Same Build", "Runs Delta-V, build aaaaaaaa. Paperdoll can edit it.", "Matches your downloaded Delta-V (aaaaaaaa).", true)]
    [InlineData("Bar Other Build", "Runs Delta-V, build bbbbbbbb. Paperdoll can edit it.", "Server runs bbbbbbbb; your copy is aaaaaaaa. Match will move your copy to the server's build.", true)]
    [InlineData("Ward Not Downloaded", "Runs Trauma, build cccccccc. Paperdoll can edit it.", "Trauma is not downloaded yet. Match will download build cccccccc.", true)]
    [InlineData("Wizards Folder", "Runs Wizard's Den (upstream), build dddddddd. Paperdoll can edit it.", "Wizard's Den (upstream) is read from a game folder as it is on disk, so it cannot be moved to the server's version. To match this server, switch Wizard's Den (upstream) back to Download on the Forks tab.", false)]
    [InlineData("Mystery Fork", "This server runs hardlight, which Paperdoll does not know.", "", false)]
    [InlineData("Marines", "This server runs RMC-14, which Paperdoll cannot edit yet.", "", false)]
    [InlineData("Odd Version", "This server gives its version as 2.0.1, not a git commit, so it cannot be matched.", "", false)]
    public async Task Picking_a_server_says_what_it_runs_how_that_compares_with_the_copy_and_turns_Match_on_or_off(string name, string runs, string copy, bool matchable)
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;
        var folder = TestGameFolders.Write(Directory.CreateDirectory(Path.Combine(_root, "wd")).FullName, "b");
        TestGameFolders.Git(folder, "https://github.com/space-wizards/space-station-14");
        await session.UseFolderAsync(Upstream, folder, TestContext.Current.CancellationToken);

        await OnWindow(session, window =>
        {
            Assert.False(CanMatch(window));
            Pick(window, name);

            Assert.Equal(runs, Runs(window));
            Assert.Equal(copy, CopyLine(window));
            Assert.Equal(matchable, CanMatch(window));
            // The button is always called Match, however the copy compares.
            Assert.Equal("Match", Find<Button>(window, "MatchButton").Content);
            return Task.FromResult(true);
        });

        Assert.Equal(1, servers.InfoRequests(FakeServers.Listed.Single(s => s.Name == name).Key));
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_says_so_and_Match_stays_off_until_Check_finds_it()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            Pick(window, "Offline Server");

            Assert.StartsWith("Could not ask Offline Server what it runs:", Runs(window));
            Assert.False(CanMatch(window));

            servers.Builds["down"] = ("delta-v", FakeServers.B);
            Click(window, "CheckButton");
            DemoRoomTests.WaitFor(() => Runs(window).StartsWith("Runs Delta-V", StringComparison.Ordinal));
            Assert.True(CanMatch(window));
            return Task.FromResult(true);
        });

        Assert.Equal(2, servers.InfoRequests("down"));
    }

    [Fact]
    public async Task While_a_server_is_being_asked_the_strip_says_so_and_Match_is_off()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            WaitForServers(window);
            var hold = servers.Handler.Hold = new TaskCompletionSource();
            Find<DataGrid>(window, "ServerGrid").SelectedItem = Servers(window).Single(r => r.Name == "Bar Same Build");

            Assert.Equal("Checking what Bar Same Build runs...", Runs(window));
            Assert.False(CanMatch(window));

            hold.SetResult();
            WaitForAnswer(window);
            Assert.True(CanMatch(window));
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task Servers_already_asked_are_not_asked_again_when_picked_back_but_Check_asks_again()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            Pick(window, "Bar Same Build");
            Pick(window, "Bar Other Build");
            Pick(window, "Bar Same Build");
            Assert.Equal(1, servers.InfoRequests("same"));
            Assert.Equal(1, servers.InfoRequests("other"));
            Assert.Equal("Matches your downloaded Delta-V (aaaaaaaa).", CopyLine(window));

            Click(window, "CheckButton");
            DemoRoomTests.WaitFor(() => servers.InfoRequests("same") == 2);
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task A_server_on_another_build_than_the_copy_shows_how_many_commits_apart_when_GitHub_says_and_asks_once()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;
        var asked = new List<(string Local, string Server)>();
        servers.Compare = (local, server) =>
        {
            asked.Add((local, server));
            return """{"status":"ahead","ahead_by":12,"behind_by":0,"commits":[{}]}""";
        };

        await OnWindow(session, window =>
        {
            Pick(window, "Bar Other Build");
            DemoRoomTests.WaitFor(() => Distance(window).Length > 0);
            Assert.Equal("The server is 12 commits ahead of your copy.", Distance(window));
            Assert.StartsWith("Server runs bbbbbbbb; your copy is aaaaaaaa.", CopyLine(window));

            // Away and back: neither the server nor GitHub is asked again.
            Pick(window, "Bar Same Build");
            Assert.Equal("", Distance(window));
            Pick(window, "Bar Other Build");
            DemoRoomTests.WaitFor(() => Distance(window).Length > 0);
            return Task.FromResult(true);
        });

        Assert.Equal([(FakeServers.A, FakeServers.B)], asked);
        Assert.Equal(1, servers.CompareRequests);
    }

    [Fact]
    public async Task Without_an_answer_from_GitHub_the_strip_just_leaves_the_commit_distance_out()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            Pick(window, "Bar Other Build");
            DemoRoomTests.WaitFor(() => servers.CompareRequests == 1);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("", Distance(window));
            Assert.StartsWith("Server runs bbbbbbbb; your copy is aaaaaaaa.", CopyLine(window));
            Assert.True(CanMatch(window));

            // Same build, not downloaded, refused: GitHub is not asked.
            Pick(window, "Bar Same Build");
            Pick(window, "Ward Not Downloaded");
            Pick(window, "Wizards Folder");
            Assert.Equal(1, servers.CompareRequests);
            return Task.FromResult(true);
        });
    }

    [Fact]
    public void The_commit_distance_reads_ahead_behind_or_both_in_plain_words()
    {
        Assert.Equal("The server is 1 commit ahead of your copy.", ForksWindow.DescribeDistance(new CommitDistance("ahead", 1, 0)));
        Assert.Equal("The server is 3 commits behind your copy.", ForksWindow.DescribeDistance(new CommitDistance("behind", 0, 3)));
        Assert.Equal("The server is 3 commits ahead of your copy and 4 behind it.", ForksWindow.DescribeDistance(new CommitDistance("diverged", 3, 4)));
        Assert.Null(ForksWindow.DescribeDistance(new CommitDistance("identical", 0, 0)));
        Assert.Null(ForksWindow.DescribeDistance(null));
    }

    [Fact]
    public void A_launcher_copy_is_described_as_such_matching_on_its_commit_and_refused_otherwise()
    {
        var build = new ServerBuild("delta-v", FakeServers.A, null);
        var launcher = ForkSource.FromLauncher("/launcher");
        IReadOnlyDictionary<string, string> Versions(string commit) => new Dictionary<string, string> { ["deltav"] = ForkVersions.OfLauncher(commit, "9f8e7d6c5b4a", 1) };

        var same = ServerMatch.Check(build, _ => launcher, Versions(FakeServers.A));
        var other = ServerMatch.Check(build, _ => launcher, Versions(FakeServers.B));

        Assert.Equal(("Runs Delta-V, build aaaaaaaa. Paperdoll can edit it.", "Matches your Delta-V copied from the SS14 launcher (aaaaaaaa (launcher))."), ForksWindow.Describe(build, same, launcher));
        var (runs, copy) = ForksWindow.Describe(build, other, launcher);
        Assert.Equal("Runs Delta-V, build aaaaaaaa. Paperdoll can edit it.", runs);
        Assert.Equal(other.Reason, copy);
        Assert.Contains("Delta-V is a copy of the SS14 launcher's bbbbbbbb (launcher), not of the server's version aaaaaaaa.", copy);
    }

    [Fact]
    public async Task A_typed_address_asks_nobody_until_Check_or_Enter_and_Match_takes_it_as_typed()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            WaitForServers(window);
            var box = Find<TextBox>(window, "AddressBox");
            Pick(window, "Bar Other Build");
            Assert.True(Find<Button>(window, "CheckButton").IsEnabled);

            box.Text = "ss14://sa";

            Dispatcher.UIThread.RunJobs();
            box.Text = "ss14://same.example.org";
            Dispatcher.UIThread.RunJobs();
            // The list is put aside, and a half-typed name made no request.
            Assert.Null(Find<DataGrid>(window, "ServerGrid").SelectedItem);
            Assert.Equal(0, servers.InfoRequests("same"));
            Assert.Equal("Press Check to see what it runs.", Runs(window));
            Assert.True(CanMatch(window));

            Click(window, "CheckButton");
            WaitForAnswer(window);
            Assert.Equal("Matches your downloaded Delta-V (aaaaaaaa).", CopyLine(window));
            Assert.Equal(1, servers.InfoRequests("same"));

            // Enter in the box checks again, and does not take the window's default button.
            box.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            DemoRoomTests.WaitFor(() => servers.InfoRequests("same") == 2);
            Assert.True(window.IsVisible);
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task A_typed_address_that_names_a_refused_server_turns_Match_off_once_checked_and_a_bad_one_is_said_so()
    {
        var (session, _, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;

        await OnWindow(session, window =>
        {
            WaitForServers(window);
            var box = Find<TextBox>(window, "AddressBox");
            box.Text = "ss14://mystery.example.org";
            Dispatcher.UIThread.RunJobs();
            Click(window, "CheckButton");
            WaitForAnswer(window);
            Assert.Equal("This server runs hardlight, which Paperdoll does not know.", Runs(window));
            Assert.False(CanMatch(window));

            box.Text = "https://nonsense.example.org";

            Dispatcher.UIThread.RunJobs();
            Click(window, "CheckButton");
            Assert.Contains("is not a server address", Runs(window));
            Assert.False(CanMatch(window));
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task Switching_a_fork_back_to_Download_on_the_Forks_tab_rechecks_the_picked_server_on_return_without_asking_it_again()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;
        var folder = TestGameFolders.Write(Directory.CreateDirectory(Path.Combine(_root, "wd")).FullName, "b");
        TestGameFolders.Git(folder, "https://github.com/space-wizards/space-station-14");
        await session.UseFolderAsync(Upstream, folder, TestContext.Current.CancellationToken);

        await OnWindow(session, window =>
        {
            Pick(window, "Wizards Folder");
            Assert.False(CanMatch(window));
            Assert.Contains("switch Wizard's Den (upstream) back to Download", CopyLine(window));
            Assert.Equal(1, servers.InfoRequests("folder"));

            var tabs = Find<TabControl>(window, "Tabs");
            tabs.SelectedItem = Find<TabItem>(window, "ForksPage");
            WaitForForks(window);
            var grid = Find<DataGrid>(window, "ForkGrid");
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().Single(r => r.Fork.Id == "upstream");
            Click(window, "DownloadButton");
            DemoRoomTests.WaitFor(() => session.SourceOf("upstream").Kind == ForkSourceKind.Download);

            tabs.SelectedItem = Find<TabItem>(window, "ServersPage");
            DemoRoomTests.WaitFor(() => CanMatch(window));
            Assert.Equal("Wizard's Den (upstream) is not downloaded yet. Match will download build dddddddd.", CopyLine(window));
            Assert.Equal(1, servers.InfoRequests("folder"));
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task Match_closes_the_window_with_the_server_picked_or_the_address_typed()
    {
        var (session, _, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;
        var ct = TestContext.Current.CancellationToken;

        var (picked, typed, cancelled) = await HeadlessApp.Session.Dispatch(async () =>
        {
            async Task<ForksResult?> Run(Action<ForksWindow> act)
            {
                var owner = new Window();
                owner.Show();
                var window = new ForksWindow(session, initialTab: ForksTab.Servers) { Width = 840, Height = 520 };
                var shown = window.ShowDialog<ForksResult?>(owner);
                act(window);
                DemoRoomTests.WaitFor(() => shown.IsCompleted);
                owner.Close();
                return await shown;
            }

            return (await Run(w =>
                {
                    Pick(w, "Bar Same Build");
                    Click(w, "MatchButton");
                }),
                await Run(w =>
                {
                    WaitForServers(w);
                    Find<TextBox>(w, "AddressBox").Text = " ss14://mystery.example.org ";
                    Dispatcher.UIThread.RunJobs();
                    Click(w, "MatchButton");
                }),
                await Run(w =>
                {
                    WaitForServers(w);
                    Click(w, "ServersCloseButton");
                }));
        }, ct);

        Assert.Equal(new ForksResult(null, new ServerChoice("Bar Same Build", "ss14://same.example.org/")), picked);
        Assert.Equal(new ForksResult(null, new ServerChoice("ss14://mystery.example.org", "ss14://mystery.example.org")), typed);
        Assert.Null(cancelled);
    }

    [Fact]
    public async Task Double_clicking_a_server_matches_it_even_before_the_answer_but_not_one_that_cannot_be_matched()
    {
        var (session, servers, _) = await WithDeltaVAt(FakeServers.A);
        await using var _s = session;
        var ct = TestContext.Current.CancellationToken;

        var (quick, refused) = await HeadlessApp.Session.Dispatch(async () =>
        {
            var owner = new Window();
            owner.Show();
            var window = new ForksWindow(session, initialTab: ForksTab.Servers) { Width = 840, Height = 520 };
            var shown = window.ShowDialog<ForksResult?>(owner);
            WaitForServers(window);
            var grid = Find<DataGrid>(window, "ServerGrid");

            // A server that cannot be matched stays: the strip says why.
            Pick(window, "Marines");
            DoubleTap(grid, window);
            Dispatcher.UIThread.RunJobs();
            var stayed = !shown.IsCompleted;

            // A double-click lands before the answer does: it waits for it.
            var hold = servers.Handler.Hold = new TaskCompletionSource();
            grid.SelectedItem = Servers(window).Single(r => r.Name == "Bar Other Build");
            DoubleTap(grid, window);
            Dispatcher.UIThread.RunJobs();
            var waiting = !shown.IsCompleted;
            hold.SetResult();
            DemoRoomTests.WaitFor(() => shown.IsCompleted);
            var result = await shown;
            owner.Close();
            return ((waiting, result), stayed);
        }, ct);

        Assert.True(refused);
        Assert.True(quick.waiting);
        Assert.Equal(new ForksResult(null, new ServerChoice("Bar Other Build", "ss14://other.example.org/")), quick.result);
    }

    [Fact]
    public async Task Closing_the_window_stops_the_hub_request_and_a_check_that_was_under_way()
    {
        var servers = new FakeServers();
        await using var session = servers.Session();
        var ct = TestContext.Current.CancellationToken;

        await HeadlessApp.Session.Dispatch(() =>
        {
            // The hub held: closing cancels the request, and nothing is written after.
            var hold = servers.Handler.Hold = new TaskCompletionSource();
            var window = new ForksWindow(session, initialTab: ForksTab.Servers) { Width = 840, Height = 520 };
            window.Show();
            DemoRoomTests.WaitFor(() => servers.HubRequests == 1);
            window.Close();
            DemoRoomTests.WaitFor(() => servers.Handler.Cancelled == 1);
            hold.SetResult();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Getting the server list", Find<TextBlock>(window, "ServerStatusText").Text);

            // A check held: the same.
            servers.Handler.Hold = null;
            var second = new ForksWindow(session, initialTab: ForksTab.Servers) { Width = 840, Height = 520 };
            second.Show();
            WaitForServers(second);
            servers.Handler.Hold = hold = new TaskCompletionSource();
            Find<DataGrid>(second, "ServerGrid").SelectedItem = Servers(second).Single(r => r.Name == "Bar Same Build");
            DemoRoomTests.WaitFor(() => servers.InfoRequests("same") == 1);
            second.Close();
            DemoRoomTests.WaitFor(() => servers.Handler.Cancelled == 2);
            hold.SetResult();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Checking what Bar Same Build runs...", Runs(second));
            return Task.FromResult(true);
        }, ct);
    }

    [Fact]
    public async Task A_hub_that_fails_says_so_and_is_asked_again_when_the_tab_is_shown_again()
    {
        var servers = new FakeServers { HubDown = true };
        await using var session = servers.Session();

        await OnWindow(session, window =>
        {
            DemoRoomTests.WaitFor(() => Find<TextBlock>(window, "ServerStatusText").Text?.StartsWith("Could not get the server list", StringComparison.Ordinal) == true);
            Assert.Contains("You can still type an address.", Find<TextBlock>(window, "ServerStatusText").Text);

            servers.HubDown = false;
            var tabs = Find<TabControl>(window, "Tabs");
            tabs.SelectedItem = Find<TabItem>(window, "ForksPage");
            tabs.SelectedItem = Find<TabItem>(window, "ServersPage");
            WaitForServers(window);
            Assert.Equal(2, servers.HubRequests);
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task The_Source_column_says_Server_for_a_download_still_at_the_matched_servers_commit_and_the_status_line_names_the_server()
    {
        var servers = new FakeServers();
        var downloads = new MemoryForkStore();
        var ct = TestContext.Current.CancellationToken;
        await downloads.SyncToCommitAsync(DeltaV, FakeServers.A, ct);
        await downloads.SyncToCommitAsync(KnownForks.Find("trauma")!, FakeServers.C, ct);
        await downloads.SyncToCommitAsync(KnownForks.Find("carpmosia")!, FakeServers.C, ct);
        await using var session = servers.Session(downloads);
        var folder = TestGameFolders.Write(Directory.CreateDirectory(Path.Combine(_root, "wd")).FullName, "b");
        TestGameFolders.Git(folder, "https://github.com/space-wizards/space-station-14");
        await session.UseFolderAsync(Upstream, folder, ct);
        var matched = new Dictionary<string, MatchedServer>
        {
            ["deltav"] = new("Bar Same Build", FakeServers.A),
            // Moved on since: no longer what the server runs.
            ["trauma"] = new("Ward Not Downloaded", FakeServers.B),
            // Read from a folder now: keeps its own name.
            ["upstream"] = new("Wizards Folder", FakeServers.D),
            ["carpmosia"] = new("Carp Room", FakeServers.C),
        };

        await OnWindow(session, window =>
        {
            WaitForForks(window);
            var rows = Find<DataGrid>(window, "ForkGrid").ItemsSource!.Cast<ForkRow>().ToDictionary(r => r.Fork.Id);
            Assert.Equal("Server", rows["deltav"].SourceText);
            // What the window acts on is not changed by how it is shown.
            Assert.Equal("Download", rows["deltav"].Source);
            Assert.False(rows["deltav"].FromLauncher);
            Assert.Equal("Download", rows["trauma"].SourceText);
            Assert.Equal("Folder", rows["upstream"].SourceText);
            Assert.Equal("Server", rows["carpmosia"].SourceText);
            Assert.Equal("Download", rows["floof"].SourceText);

            var grid = Find<DataGrid>(window, "ForkGrid");
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().Single(r => r.Fork.Id == "deltav");
            Assert.Equal("Matched to Bar Same Build (aaaaaaaa).", Find<TextBlock>(window, "StatusText").Text);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(grid.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Server");
            grid.SelectedItem = grid.ItemsSource!.Cast<ForkRow>().Single(r => r.Fork.Id == "trauma");
            Assert.StartsWith("Trauma: github.com/", Find<TextBlock>(window, "StatusText").Text);
            return Task.FromResult(true);
        }, tab: ForksTab.Forks, showAdult: true, matched: matched);
    }

    // The main window over these servers, on a new character in fork A.
    private static Task OnMain(Func<MainWindow, FakeServers, Task> test) => OnMain((window, servers, _) => test(window, servers));

    private static async Task OnMain(Func<MainWindow, FakeServers, EditorSession, Task> test)
    {
        var ct = TestContext.Current.CancellationToken;
        var servers = new FakeServers();
        await using var editor = new EditorSession(TestForks.Store()) { ServerHttp = servers.Client };
        await editor.LoadForkAsync(TestForks.A, update: false, ct: ct);
        editor.NewCharacter("Human");
        await HeadlessApp.Session.Dispatch(async () =>
        {
            var window = new MainWindow(editor) { Width = 1100, Height = 720 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                await test(window, servers, editor);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToList())
                    owned.Close();
                window.Close();
            }
            return true;
        }, ct);
    }

    [Fact]
    public Task The_Forks_button_opens_the_Forks_tab_and_Fork_Match_a_Server_opens_the_other_with_no_hub_request_until_then() => OnMain((window, servers) =>
    {
        var forks = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Forks...");
        forks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DemoRoomTests.WaitFor(() => window.OwnedWindows.OfType<ForksWindow>().Any());
        var first = window.OwnedWindows.OfType<ForksWindow>().Single();
        Assert.Equal(ForksTab.Forks, first.Tab);
        Assert.Empty(servers.Requests);
        first.Close();
        DemoRoomTests.WaitFor(() => !window.OwnedWindows.OfType<ForksWindow>().Any());

        var item = window.GetLogicalDescendants().OfType<MenuItem>().Single(m => m.Header as string == "_Match a Server...");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        DemoRoomTests.WaitFor(() => window.OwnedWindows.OfType<ForksWindow>().Any());
        var second = window.OwnedWindows.OfType<ForksWindow>().Single();
        Assert.Equal(ForksTab.Servers, second.Tab);
        DemoRoomTests.WaitFor(() => servers.HubRequests == 1);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_server_chosen_in_the_window_is_matched_by_the_main_window_and_a_refusal_is_reported() => OnMain(async (window, servers) =>
    {
        var item = window.GetLogicalDescendants().OfType<MenuItem>().Single(m => m.Header as string == "_Match a Server...");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        DemoRoomTests.WaitFor(() => window.OwnedWindows.OfType<ForksWindow>().Any());
        var forks = window.OwnedWindows.OfType<ForksWindow>().Single();

        // Typed, so nothing has asked the server yet: the match itself refuses it, in the check's words.
        Find<TextBox>(forks, "AddressBox").Text = "ss14://mystery.example.org";
        Dispatcher.UIThread.RunJobs();
        Click(forks, "MatchButton");
        DemoRoomTests.WaitFor(() => !window.OwnedWindows.OfType<ForksWindow>().Any());
        DemoRoomTests.WaitFor(() => window.FindControl<TextBlock>("StatusText")!.Text?.StartsWith("Could not match", StringComparison.Ordinal) == true);

        Assert.Equal("Could not match ss14://mystery.example.org: This server runs hardlight, which Paperdoll does not know.", window.FindControl<TextBlock>("StatusText")!.Text);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Opening_the_Forks_window_from_the_toolbar_commits_unsaved_typing_before_showing_it() => OnMain((window, _, editor) =>
    {
        var nameBox = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Name (required in the game)");
        nameBox.Focus();
        nameBox.Text = "Typed Name";
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("Typed Name", editor.File!.Name);

        var forks = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Forks...");
        forks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DemoRoomTests.WaitFor(() => window.OwnedWindows.OfType<ForksWindow>().Any());

        Assert.Equal("Typed Name", editor.File!.Name);
        return Task.CompletedTask;
    });
}
