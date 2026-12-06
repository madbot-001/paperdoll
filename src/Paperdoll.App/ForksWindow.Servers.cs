using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Servers;
using Paperdoll.Core.Store;

namespace Paperdoll.App;

/// <param name="Adult">Whether the hub lists it as 18+.</param>
public sealed record ServerRow(string Name, string Address, bool Adult = false);

/// <summary>The Match a server tab: the hub's list, what the picked server runs, and how that compares with the copy held.</summary>
public partial class ForksWindow
{
    private static readonly HttpClient FallbackHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    // Stops the hub request and every check when the window closes.
    private readonly CancellationTokenSource _close = new();

    private bool _opened;
    private bool _hubStarted;
    private List<ServerRow> _servers = [];
    private string _hubSummary = "";

    // What servers said they run this time, by address, so going back and forth asks once. Check asks again.
    private readonly Dictionary<string, ServerBuild> _asked = new(StringComparer.OrdinalIgnoreCase);

    // How far apart two commits are, by fork, the copy and the server, kept as asked (null where GitHub had no answer).
    private readonly Dictionary<(string Fork, string Local, string Server), CommitDistance?> _distances = [];

    // The server being looked at, and how far the look has got.
    private sealed record Look(string Name, string Address, bool Pending, ServerBuild? Build = null, ServerMatchCheck? Match = null, string? Failure = null);

    private Look? _look;
    private CancellationTokenSource? _checking;

    // Set while the list or the address box is changed by the window itself, not the player.
    private bool _settingServers;

    // A double-click on a row that was still being checked: match as soon as it is found matchable.
    private bool _matchWhenChecked;

    // A fork's source or download changed on the Forks tab, so any checked server is compared again on return.
    private bool _forksChanged;

    private HttpClient Http => _session?.ServerHttp ?? FallbackHttp;

    /// <summary>The tab being shown.</summary>
    public ForksTab Tab => Tabs.SelectedItem == ServersPage ? ForksTab.Servers : ForksTab.Forks;

    // Cancels what is under way, so nothing answers into controls that are gone.
    private void StopServerWork()
    {
        _close.Cancel();
        _checking?.Cancel();
    }

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        // The lists inside the tabs raise this too.
        if (e.Source != Tabs)
            return;
        OpenButton.IsDefault = Tab == ForksTab.Forks;
        MatchButton.IsDefault = Tab == ForksTab.Servers;
        if (_opened && Tab == ForksTab.Servers)
        {
            _ = EnsureHubAsync();
            if (_forksChanged)
            {
                _forksChanged = false;
                if (_look is { Pending: false, Failure: null } look)
                    _ = CheckAsync(look.Name, look.Address, force: false);
            }
        }
    }

    // Asks the hub for its servers, the first time the tab is shown (and again after a failure).
    private async Task EnsureHubAsync()
    {
        if (_hubStarted)
            return;
        _hubStarted = true;
        ServerStatusText.Text = "Getting the server list";
        try
        {
            var listed = await new GameServers(Http).ListAsync(_close.Token);
            if (_close.IsCancellationRequested)
                return;
            _servers = listed.Select(s => new ServerRow(s.Name, s.Address, s.Adult)).ToList();
            FilterServers();
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (_close.IsCancellationRequested)
                return;
            _hubStarted = false;
            ServerStatusText.Text = $"Could not get the server list ({e.Message}). You can still type an address.";
        }
    }

    // The servers whose name has the typed text, leaving out 18+ ones unless asked for.
    private void FilterServers()
    {
        if (_servers.Count == 0)
            return;
        var text = FilterBox.Text?.Trim() ?? "";
        var adult = AdultBox.IsChecked == true;
        var listed = _servers.Where(r => (adult || !r.Adult) && (text.Length == 0 || r.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var picked = ServerGrid.SelectedItem as ServerRow;
        _settingServers = true;
        try
        {
            ServerGrid.ItemsSource = listed;
            // A server still listed stays picked, and is not looked at again.
            ServerGrid.SelectedItem = listed.FirstOrDefault(r => r == picked);
        }
        finally
        {
            _settingServers = false;
        }
        if (picked != null && ServerGrid.SelectedItem == null && string.IsNullOrWhiteSpace(AddressBox.Text))
            ResetLook();
        var hidden = adult ? 0 : _servers.Count(r => r.Adult);
        _hubSummary = $"{_servers.Count - hidden} servers on the hub." + (hidden > 0 ? $" {hidden} listed as 18+ are hidden; tick Show 18+ to see them." : "");
        ServerStatusText.Text = _hubSummary;
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => FilterServers();

    private void OnServerSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_settingServers)
            return;
        if (ServerGrid.SelectedItem is ServerRow row)
        {
            // One server is looked at at a time: the picked one or the typed one.
            SetAddress("");
            _ = CheckAsync(row.Name, row.Address, force: false);
        }
        else if (string.IsNullOrWhiteSpace(AddressBox.Text))
            ResetLook();
        UpdateMatch();
    }

    // The address as last seen, so a change the window made itself (which the box may report late) is not taken for typing.
    private string _addressSeen = "";

    private void SetAddress(string text)
    {
        _addressSeen = text;
        AddressBox.Text = text;
    }

    private void OnAddressChanged(object? sender, TextChangedEventArgs e)
    {
        var now = AddressBox.Text ?? "";
        if (now == _addressSeen)
            return;
        _addressSeen = now;
        // Typing an address puts the list aside; nothing is asked until Check or Enter, so a half-typed name asks nobody.
        _checking?.Cancel();
        _matchWhenChecked = false;
        _look = null;
        _settingServers = true;
        ServerGrid.SelectedItem = null;
        _settingServers = false;
        ShowStrip(string.IsNullOrWhiteSpace(AddressBox.Text) ? "" : "Press Check to see what it runs.", "", "");
        UpdateMatch();
    }

    private void OnAddressKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        // Enter in the box checks the address, rather than matching on a name that was never looked at.
        e.Handled = true;
        OnCheck(sender, e);
    }

    private void OnCheck(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(AddressBox.Text))
        {
            var address = AddressBox.Text.Trim();
            try
            {
                GameServers.InfoUri(address);
            }
            catch (FormatException ex)
            {
                _look = new Look(address, address, false, Failure: ex.Message);
                ShowStrip(ex.Message, "", "");
                UpdateMatch();
                return;
            }
            _ = CheckAsync(address, address, force: true);
        }
        else if (ServerGrid.SelectedItem is ServerRow row)
            _ = CheckAsync(row.Name, row.Address, force: true);
    }

    private void ResetLook()
    {
        _checking?.Cancel();
        _matchWhenChecked = false;
        _look = null;
        ShowStrip("", "", "");
        UpdateMatch();
    }

    /// <summary>What the strip says before a server is picked.</summary>
    public const string StripHint = "Pick a server, or type an address and press Check, to see what it runs and how that compares with your copy.";

    private void ShowStrip(string runs, string copy, string distance)
    {
        if (runs.Length == 0)
            runs = StripHint;
        RunsText.Classes.Set("muted", runs == StripHint);
        RunsText.Text = runs;
        CopyText.Text = copy;
        DistanceText.Text = distance;
        CopyText.IsVisible = copy.Length > 0;
        DistanceText.IsVisible = distance.Length > 0;
    }

    // Asks what the server runs and works out what matching it would do; only the latest look is shown.
    private async Task CheckAsync(string name, string address, bool force)
    {
        if (_close.IsCancellationRequested)
            return;
        _checking?.Cancel();
        var cancel = _checking = CancellationTokenSource.CreateLinkedTokenSource(_close.Token);
        var token = cancel.Token;
        _look = new Look(name, address, Pending: true);
        ShowStrip($"Checking what {name} runs...", "", "");
        UpdateMatch();
        var session = _session;
        try
        {
            if (session == null)
                return;
            if (force || !_asked.TryGetValue(address, out var build))
                _asked[address] = build = await new GameServers(Http).BuildAsync(address, token);
            var check = await session.CheckServerAsync(build, token);
            if (token.IsCancellationRequested)
                return;
            _look = new Look(name, address, false, build, check);
            var (runs, copy) = Describe(build, check, check.Fork == null ? ForkSource.Download : session.SourceOf(check.Fork.Id));
            ShowStrip(runs, copy, "");
            UpdateMatch();
            if (_matchWhenChecked && check.CanMatch)
            {
                OnMatch(null, new RoutedEventArgs());
                return;
            }
            _matchWhenChecked = false;
            // How far apart the builds are is only a hint, and is asked of GitHub only once the rest is shown.
            if (check is { Fork: { } fork, LocalCommit: { } local, Copy: LocalCopy.OtherBuild } && check.Problem != ServerMatchProblem.GameFolder && build.IsCommit)
            {
                var distance = await DistanceAsync(session, fork, local, build.Version!, token);
                if (!token.IsCancellationRequested && DescribeDistance(distance) is { } line)
                {
                    DistanceText.Text = line;
                    DistanceText.IsVisible = true;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested)
                return;
            _matchWhenChecked = false;
            _look = new Look(name, address, false, Failure: e.Message);
            ShowStrip($"Could not ask {name} what it runs: {e.Message}", "", "");
            UpdateMatch();
        }
        finally
        {
            if (_checking == cancel)
                _checking = null;
            cancel.Dispose();
        }
    }

    private async Task<CommitDistance?> DistanceAsync(EditorSession session, ForkInfo fork, string local, string server, CancellationToken ct)
    {
        var key = (fork.Id, local, server);
        if (_distances.TryGetValue(key, out var known))
            return known;
        var distance = await new GitHubForkStore(session.Store.Directory, session.ServerHttp).CompareCommitsAsync(fork, local, server, ct);
        return _distances[key] = distance;
    }

    /// <summary>What the strip says about the fork a server runs, and about the copy held of it.</summary>
    public static (string Runs, string Copy) Describe(ServerBuild build, ServerMatchCheck check, ForkSource source)
    {
        if (check.Fork is not { } fork || check.Problem is ServerMatchProblem.UnknownFork or ServerMatchProblem.NotEditable or ServerMatchProblem.NotACommit)
            return (check.Reason ?? "", "");
        var server = ForkVersions.Short(build.Version!);
        var runs = $"Runs {fork.Name}, build {server}. Paperdoll can edit it.";
        if (check.Problem != ServerMatchProblem.None)
            return (runs, check.Reason!);
        var local = check.LocalVersion == null ? "" : ForkVersions.Short(check.LocalVersion);
        return (runs, check.Copy switch
        {
            LocalCopy.SameBuild => source.Kind == ForkSourceKind.Launcher
                ? $"Matches your {fork.Name} copied from the SS14 launcher ({local})."
                : $"Matches your downloaded {fork.Name} ({local}).",
            LocalCopy.OtherBuild => $"Server runs {server}; your copy is {local}. Match will move your copy to the server's build.",
            _ => $"{fork.Name} is not downloaded yet. Match will download build {server}.",
        });
    }

    /// <summary>The line for how far apart the server's build and the copy are, or null when there is nothing to say.</summary>
    public static string? DescribeDistance(CommitDistance? distance)
    {
        static string Commits(int n) => n == 1 ? "1 commit" : $"{n} commits";
        return distance switch
        {
            { AheadBy: > 0, BehindBy: 0 } => $"The server is {Commits(distance.AheadBy)} ahead of your copy.",
            { AheadBy: 0, BehindBy: > 0 } => $"The server is {Commits(distance.BehindBy)} behind your copy.",
            { AheadBy: > 0, BehindBy: > 0 } => $"The server is {Commits(distance.AheadBy)} ahead of your copy and {distance.BehindBy} behind it.",
            _ => null,
        };
    }

    // Match is on for the server looked at once it is found matchable; for a typed address nobody has checked, it is on.
    private void UpdateMatch()
    {
        var typed = AddressBox.Text?.Trim() ?? "";
        var picked = typed.Length == 0 ? ServerGrid.SelectedItem as ServerRow : null;
        CheckButton.IsEnabled = typed.Length > 0 || picked != null;
        if (_session == null)
            MatchButton.IsEnabled = typed.Length > 0 || picked != null;
        else if (typed.Length > 0)
            MatchButton.IsEnabled = _look is not { } look || !string.Equals(look.Address, typed, StringComparison.OrdinalIgnoreCase) || look is { Pending: false, Match.CanMatch: true };
        else
            MatchButton.IsEnabled = picked != null && _look is { Pending: false, Match.CanMatch: true } found && found.Address == picked.Address;
    }

    private void OnMatch(object? sender, RoutedEventArgs e)
    {
        if (!MatchButton.IsEnabled)
            return;
        if (!string.IsNullOrWhiteSpace(AddressBox.Text))
        {
            var address = AddressBox.Text.Trim();
            try
            {
                GameServers.InfoUri(address);
            }
            catch (FormatException ex)
            {
                ServerStatusText.Text = ex.Message;
                return;
            }
            Close(new ForksResult(null, new ServerChoice(address, address)));
        }
        else if (ServerGrid.SelectedItem is ServerRow row)
            Close(new ForksResult(null, new ServerChoice(row.Name, row.Address)));
    }

    // As the Match button, once the server has been looked at: a double-click lands before the answer does.
    private void OnServerDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ServerGrid.SelectedItem is not ServerRow row)
            return;
        if (MatchButton.IsEnabled)
            OnMatch(sender, e);
        else if (_look is { Pending: true } look && look.Address == row.Address)
            _matchWhenChecked = true;
    }
}
