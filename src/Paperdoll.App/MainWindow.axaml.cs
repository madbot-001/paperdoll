using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Store;

namespace Paperdoll.App;

/// <summary>
/// Preview on the left; on the right the tabs of the lobby's character editor, each with its page,
/// and a list of parts or a table where it has them. Changes go through <see cref="EditorSession"/>
/// so the game's rules apply, then the window refreshes.
/// </summary>
public partial class MainWindow : Window
{
    private EditorSession? _session;
    private bool _refreshing;

    /// <summary>Finishes when the window has opened its store and loaded a fork (if any).</summary>
    public Task Startup { get; private set; } = Task.CompletedTask;

    public MainWindow()
    {
        InitializeComponent();
        SetUpPreview();
        SetUpCleanup();
        SetUpTables();
        SetUpFiles();
        SetUpTechnicalDetails();
        SetUpExplorerDrag();
        ArrangeForTab();
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            // A drag has paused: whatever it changes next is a step of its own.
            _session?.EndLiveEdit();
            RefreshAll(keepInspector: true);
        };
        _liveColor = (color, apply) =>
        {
            _keepInspector = true;
            try
            {
                apply(color);
            }
            finally
            {
                _keepInspector = false;
            }
        };
        Opened += (_, _) =>
        {
            if (_session == null && !_started)
                Startup = StartAsync();
        };
    }

    /// <summary>A window on a session that already has a fork loaded (used for screenshots).</summary>
    public MainWindow(EditorSession session) : this()
    {
        _session = session;
        if (session.Fork != null)
        {
            _refreshing = true;
            ForkBox.ItemsSource = new[] { session.Fork };
            ForkBox.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ForkInfo.Name));
            ForkBox.SelectedIndex = 0;
            _refreshing = false;
            OnForkLoaded();
        }
    }

    // The first load has begun, here or behind the splash.
    private bool _started;

    private async Task StartAsync()
    {
        _started = true;
        // Nothing but the first load until it has started: a fork chosen meanwhile would load
        // alongside it.
        _loading = true;
        SetBusy(true);
        try
        {
            LoadSettings();
            _restorePending = _settings.Autosave && File.Exists(AutosavePath);
            SetStatus("Opening the fork store");
            _session = await Task.Run(_openSession ?? (() => EditorSession.OpenAsync(Environment.GetEnvironmentVariable("PAPERDOLL_STORE"))));
            await _session.RestoreSourcesAsync(_settings.Sources);
            var statuses = await _session.ForkStatusesAsync();
            await RefreshForkBoxAsync();

            // PAPERDOLL_START_FORK names a fork to open at start, downloading it if needed.
            var start = Environment.GetEnvironmentVariable("PAPERDOLL_START_FORK") is { } id ? KnownForks.Find(id) : null;
            // Otherwise the fork the autosaved character was made for, if it is downloaded.
            if (start == null && _settings.Autosave && AutosaveForkId() is { } savedFork && KnownForks.FindByServerForkId(savedFork) is { } forFile
                && statuses.Any(s => s.Downloaded && s.Editable && s.Fork.Id == forFile.Id))
                start = forFile;
            start ??= statuses.FirstOrDefault(s => s.Downloaded && s.Editable && s.Fork.Id == "deltav")?.Fork
                ?? statuses.FirstOrDefault(s => s.Downloaded && s.Editable)?.Fork;

            _loading = false;
            SetBusy(false);
            // The working copy is reopened on the first fork that loads.
            if (start != null)
                await LoadForkAsync(start, update: false);
            else
            {
                SetStatus("No fork downloaded yet. Choose Fork > Forks... to download one or to read one from a game folder.");
                await LeaveSplashAsync();
                // With no fork from anywhere yet, first ask where forks are to come from.
                if (statuses.Any(s => s.Downloaded) || _session.Sources().Count > 0)
                    await ShowForksAsync();
                else
                    await ShowFirstRunAsync();
            }
        }
        catch (Exception e)
        {
            SetStatus($"Could not start: {e.Message}");
        }
        finally
        {
            _loading = false;
            SetBusy(false);
            await LeaveSplashAsync();
        }
    }

    /// <summary>
    /// Loads a fork: read and fitted in the background while the window keeps showing the session
    /// unchanged, then taken into use at once. True if it loaded.
    /// </summary>
    private Task<bool> LoadForkAsync(ForkInfo fork, bool update) =>
        LoadAsync(fork, (session, source, progress, ct) => session.PrepareForkAsync(fork, update, source, progress, ct));

    // How a load reads its fork: the character to fit in, where to report progress, and when to stop.
    private delegate Task<ForkLoad> Prepare(EditorSession session, string? source, IProgress<string> progress, CancellationToken ct);

    // Stops the download under way, if there is one.
    private CancellationTokenSource? _busyCancel;

    // While downloading or loading: everything but the status bar, where Cancel is, waits.
    private void SetBusy(bool busy, CancellationTokenSource? cancel = null)
    {
        MainMenu.IsEnabled = Toolbar.IsEnabled = Workspace.IsEnabled = !busy;
        _busyCancel = busy ? cancel : null;
        CancelButton.IsVisible = _busyCancel != null;
        CancelButton.IsEnabled = true;
        _splash?.SetCancel(CancelButton.IsVisible, enabled: true);
    }

    private void OnCancelLoad(object? sender, RoutedEventArgs e)
    {
        _busyCancel?.Cancel();
        CancelButton.IsEnabled = false;
        _splash?.SetCancel(CancelButton.IsVisible, enabled: false);
        SetStatus("Stopping...");
    }

    /// <returns>True when the fork loaded and the window took it in without trouble.</returns>
    private async Task<bool> LoadAsync(ForkInfo fork, Prepare prepare)
    {
        if (_session == null || _loading)
            return false;
        CommitTyping();
        // The working copy is written now; nothing may write it while the fork loads.
        if (_autosave.IsEnabled)
        {
            _autosave.Stop();
            WriteAutosave();
        }
        var session = _session;
        var loaded = false;
        var complete = false;
        _loading = true;
        using var cancel = new CancellationTokenSource();
        SetBusy(true, cancel);
        try
        {
            var source = session.CharacterSource();
            var progress = new Progress<string>(SetStatus);
            var load = await Task.Run(() => prepare(session, source, progress, cancel.Token));
            session.Use(load);
            loaded = true;
            // The working copy is reopened even if showing the fork went wrong, so a later load
            // cannot reopen it over newer edits.
            Exception? showing = null;
            try
            {
                OnForkLoaded();
            }
            catch (Exception e)
            {
                showing = e;
            }
            await RestoreAutosaveAsync();
            if (showing != null)
                throw showing;
            complete = true;
        }
        // Only Cancel stops a load; a download that timed out failed like any other.
        catch (OperationCanceledException) when (!loaded && cancel.IsCancellationRequested)
        {
            SetStatus($"Stopped. {fork.Name} stays as it was.");
        }
        catch (Exception e)
        {
            SetStatus(loaded ? $"{fork.Name} loaded, but: {e.Message}" : $"Could not load {fork.Name}: {e.Message}");
        }
        finally
        {
            _loading = false;
            SetBusy(false);
        }
        try
        {
            await RefreshForkBoxAsync();
        }
        catch (Exception e)
        {
            SetStatus($"Could not list the downloaded forks: {e.Message}");
        }
        return complete;
    }

    // A fork load is under way: the session is not to be saved or edited until it is done.
    private bool _loading;

    /// <summary>Rebuilds what depends on the fork, then the rest.</summary>
    private void OnForkLoaded()
    {
        var session = _session!;
        if (session.PreviewJob != null && !session.Content!.Outfits.Jobs.ContainsKey(session.PreviewJob))
            session.PreviewJob = null;
        BuildJobList();
        ShowFloorSettings();
        _staleTabs.Add(EditorTab.Appearance);
        ClearLoadoutPictures();
        Controls.ColorSliders.ClearKept();
        _tab = EditorTab.Appearance;
        _picking = false;
        _lastNode.Clear();
        _selected = new Node(NodeKind.Character);
        RefreshAll();
        var changes = session.LastFixes.Count;
        var skipped = session.FolderSkipped(session.Fork!.Id);
        var leftOut = skipped.Count == 0 ? "" : $" Left out of the game folder: {skipped[0]}{(skipped.Count > 1 ? $", and {skipped.Count - 1} more" : "")}.";
        SetStatus((changes == 0
            ? $"{session.Fork!.Name} loaded. Work through {session.File?.Name ?? "the character"} in the tabs, or choose a species with Change... on Appearance."
            : session.ChangedBySwitch
                ? $"{session.Fork!.Name} loaded. {session.File?.Name} was fitted to it ({changes} change{(changes == 1 ? "" : "s")} in Messages); switching back restores it, editing or saving here keeps the changes."
                : $"{session.Fork!.Name} loaded. {session.File?.Name} was checked against it; {changes} change{(changes == 1 ? "" : "s")} listed in Messages.") + leftOut);
    }

    private async Task RefreshForkBoxAsync()
    {
        if (_session == null)
            return;
        var downloaded = (await _session.ForkStatusesAsync()).Where(s => s.Downloaded && s.Editable).Select(s => s.Fork).ToList();
        _refreshing = true;
        ForkBox.ItemsSource = downloaded;
        ForkBox.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ForkInfo.Name));
        ForkBox.SelectedItem = downloaded.FirstOrDefault(f => f.Id == _session.Fork?.Id);
        _refreshing = false;
    }

    /// <summary>
    /// Redraws every pane from the session. Skips the inspector while a control in it is being
    /// dragged, so only the preview follows until dragging stops.
    /// </summary>
    private void RefreshAll(bool keepInspector = false, bool previewOnly = false)
    {
        if (_session?.Content == null || _session.Look == null)
            return;
        UpdateUndoState();
        _refreshing = true;
        try
        {
            if (previewOnly)
            {
                RefreshPreview();
                _settle.Stop();
                _settle.Start();
                return;
            }
            _settle.Stop();
            WardrobeButton.Classes.Set("on", _session.DressUpShown);
            WardrobeButton.IsEnabled = _session.DressedJob() != null;
            BuildStrip();
            // The open tab went away (the dressed job did, say): Appearance takes over, or the
            // Wardrobe while it is the only tab.
            if (!_tabsShown.Contains(_tab))
            {
                _tab = _tabsShown.Contains(EditorTab.Appearance) ? EditorTab.Appearance : _tabsShown[0];
                _selected = _lastNode.GetValueOrDefault(_tab) ?? TopNode(_tab);
            }
            BuildExplorer();
            if (!keepInspector)
                BuildInspector();
            BuildBreadcrumbs();
            ArrangeForTab();
            RefreshPreview();
            RefreshTables();

            UpdateTitle();
            var matched = _settings.MatchedServers.TryGetValue(_session.Fork!.Id, out var server) && server.Commit == _session.Content.Commit
                ? $", as on {server.Name}" : "";
            var commit = _session.Content.Commit;
            StatusFork.Text = ForkVersions.IsFolder(commit) || ForkVersions.IsLauncher(commit)
                ? $"{_session.Fork!.Name} {ForkVersions.Short(commit)}"
                : $"{_session.Fork!.Name} {ForkVersions.Short(commit)}{matched} via {_session.StoreKind}";
            var source = _session.SourceOf(_session.Fork.Id);
            ToolTip.SetTip(StatusFork, source.Kind == ForkSourceKind.Launcher ? $"Copied from the SS14 launcher in {source.Launcher}" : source.Folder);
            StatusCounts.Text = $"{_session.Selectable().Count} species, {_session.Content.Characters.Markings.Count} markings";
        }
        finally
        {
            _refreshing = false;
        }
    }

    private bool _keepInspector;

    // Fires once dragging has paused, to refresh what a live change skipped.
    private readonly Avalonia.Threading.DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Runs an edit through the session and shows the result, or the error.</summary>
    private void Apply(Func<EditorSession, IReadOnlyList<RuleFix>> edit, bool keepInspector = false)
    {
        // Shortcut keys still reach here while a fork loads, which must not change anything.
        if (_session?.File == null || _refreshing || _loading)
            return;
        var live = keepInspector || _keepInspector;
        try
        {
            // Ticks of a slider drag are one step to undo.
            _session.LiveEdit = live;
            var fixes = edit(_session);
            _session.LiveEdit = false;
            MarkChanged();
            RefreshAll(live, previewOnly: live);
            if (fixes.Count > 0)
                SetStatus(fixes[^1].Message);
        }
        catch (Exception e)
        {
            _session.LiveEdit = false;
            SetStatus(e.Message);
        }
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        ToolTip.SetTip(StatusText, text);
        _splash?.SetStatus(text);
    }

    private async void OnForkChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading)
            return;
        if (_refreshing || ForkBox.SelectedItem is not ForkInfo fork || fork.Id == _session?.Fork?.Id)
            return;
        await LoadForkAsync(fork, update: false);
    }

    private async void OnMatchServer(object? sender, RoutedEventArgs e)
    {
        if (!_loading)
            await ShowForksAsync(ForksTab.Servers);
    }

    /// <summary>Loads the fork a chosen server runs, at the version it runs. True if the fork loaded.</summary>
    private async Task<bool> MatchServerAsync(ServerChoice choice)
    {
        if (_session == null)
            return false;
        ForkInfo fork;
        string commit;
        string? previous;
        using (var cancel = new CancellationTokenSource())
        {
            SetBusy(true, cancel);
            try
            {
                var progress = new Progress<string>(SetStatus);
                var session = _session;
                (fork, commit, previous) = await Task.Run(() => session.SyncToServerAsync(choice.Address, progress, cancel.Token));
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                SetStatus("Stopped.");
                return false;
            }
            catch (Exception ex)
            {
                SetStatus($"Could not match {choice.Name}: {ex.Message}");
                return false;
            }
            finally
            {
                SetBusy(false);
            }
        }
        // A server version that cannot be loaded leaves the fork as it was.
        if (await LoadAsync(fork, (session, source, progress, ct) => session.PrepareSyncedForkAsync(fork, previous, source, progress, ct)))
        {
            var (kept, status) = Matched(fork, choice.Name, commit);
            _settings = _settings with { MatchedServers = new(_settings.MatchedServers) { [fork.Id] = kept } };
            SaveSettings();
            RefreshAll();
            SetStatus(status);
            return true;
        }
        return false;
    }

    /// <summary>
    /// What is kept for a fork matched to a server, and what is said, from the version the store
    /// gave it: a commit for a download, or a launcher copy's version, which holds the commit.
    /// </summary>
    public static (MatchedServer Kept, string Status) Matched(ForkInfo fork, string server, string version) =>
        (new MatchedServer(server, ForkVersions.Commit(version) ?? version),
            $"{fork.Name} now matches {server} ({ForkVersions.Short(version)}). Fork > Update goes back to the newest version.");

    private async void OnUpdateFork(object? sender, RoutedEventArgs e)
    {
        if (_session?.Fork is not { } fork)
            return;
        // A copy from the launcher is updated by copying the newest build the launcher holds.
        if (_session.SourceOf(fork.Id) is { Kind: ForkSourceKind.Launcher } launcher)
            await LoadFromSourceAsync(fork, launcher);
        else
            await LoadForkAsync(fork, update: true);
    }

    private async void OnForks(object? sender, RoutedEventArgs e)
    {
        if (!_loading)
            await ShowForksAsync();
    }

    /// <summary>Shows the Forks window on a tab and does what it was closed with. True if a fork loaded.</summary>
    private async Task<bool> ShowForksAsync(ForksTab tab = ForksTab.Forks)
    {
        if (_session == null)
            return false;
        // A server is matched on the character as it is now.
        if (tab == ForksTab.Servers)
            CommitTyping();
        var result = await new ForksWindow(_session, ShowFilesAsync, LauncherFolders, _settings.ShowAdultForks, show =>
        {
            _settings = _settings with { ShowAdultForks = show };
            SaveSettings();
        }, PickFolder, SaveSources, ShowTechnicalDetails, tab, _settings.MatchedServers).ShowDialog<ForksResult?>(this);
        try
        {
            await RefreshForkBoxAsync();
        }
        catch (Exception e)
        {
            SetStatus($"Could not list the downloaded forks: {e.Message}");
        }
        if (result?.Server is { } server)
            return await MatchServerAsync(server);
        if (result?.Fork is not { } choice)
            return false;
        return choice.Source is { } source
            ? await LoadFromSourceAsync(choice.Fork, source)
            : await LoadForkAsync(choice.Fork, choice.Update);
    }

    // Loads a fork from a new source, which is kept only if the fork loads from it.
    private async Task<bool> LoadFromSourceAsync(ForkInfo fork, ForkSource source)
    {
        var loaded = await LoadAsync(fork, (session, character, progress, ct) => session.PrepareFromSourceAsync(fork, source, character, progress, ct));
        SaveSources();
        return loaded;
    }

    /// <summary>Asks for a game folder; the system's folder picker unless replaced.</summary>
    public Func<Window, Task<string?>> PickFolder { get; set; } = GameFolderChoice.PickAsync;

    /// <summary>
    /// Where the SS14 launcher may keep its content.db: the one folder PAPERDOLL_LAUNCHER names,
    /// so tests never read the real one, or where the launcher keeps it on this computer.
    /// </summary>
    public IReadOnlyList<string> LauncherFolders { get; set; } =
        Environment.GetEnvironmentVariable("PAPERDOLL_LAUNCHER") is { } folder ? [folder] : LauncherForks.CandidateFolders();

    // Keeps where each fork's files come from.
    private void SaveSources()
    {
        if (_session == null)
            return;
        _settings = _settings with { Sources = new Dictionary<string, ForkSource>(_session.Sources()) };
        SaveSettings();
    }

    /// <summary>
    /// Asks where forks are to come from, when none has a source yet: Download goes on to the
    /// Forks window, Match a server to its second tab, Game folder to a folder and the fork it holds, SS14 launcher to the forks
    /// the launcher holds; the fork chosen then loads. Cancelling the launcher's list asks again.
    /// </summary>
    private async Task ShowFirstRunAsync()
    {
        if (_session == null)
            return;
        // Only whether the launcher's file is there: it is not opened until the launcher is chosen.
        var launcherFolders = LauncherFolders;
        var hasLauncher = await Task.Run(() => launcherFolders.Any(f =>
        {
            try
            {
                return File.Exists(Path.Combine(f, LauncherForks.ContentDb));
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }));
        // With the launcher there, whether it holds a build to edit, which makes it the quickest way in.
        var launcherReady = hasLauncher && await Task.Run(() =>
        {
            try
            {
                return LauncherCache.Scan(launcherFolders).Builds.Any(b => new ForkStatus(b.Fork, null).Editable);
            }
            catch (Exception)
            {
                return false;
            }
        });
        while (true)
        {
            var choice = await new SourceWindow(hasLauncher ? null : "No SS14 launcher was found on this computer.", launcherReady).ShowDialog<SourceChoice?>(this);
            if (choice == SourceChoice.Server)
            {
                if (!await ShowForksAsync(ForksTab.Servers))
                    continue;
            }
            else if (choice == SourceChoice.Download)
                await ShowForksAsync();
            else if (choice == SourceChoice.Folder && await GameFolderChoice.ChooseAsync(this, PickFolder, null, SetStatus) is { } chosen)
                await LoadFromSourceAsync(chosen.Fork, ForkSource.FromFolder(chosen.Folder));
            else if (choice == SourceChoice.Launcher)
            {
                var scan = await Task.Run(() => LauncherCache.Scan(launcherFolders));
                if (await new LauncherBuildsWindow(scan, null).ShowDialog<LauncherBuild?>(this) is not { } build)
                    continue;
                await LoadFromSourceAsync(build.Fork, ForkSource.FromLauncher(build.Launcher));
            }
            return;
        }
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        if (_loading || _session?.Look == null || !await MayReplaceCharacterAsync("starting a new one"))
            return;
        _tab = EditorTab.Appearance;
        _picking = false;
        _lastNode.Clear();
        _selected = new Node(NodeKind.Character);
        ForgetWorkingFile();
        KeepPreviousWorkingCopy();
        Apply(s =>
        {
            s.NewCharacter(s.Look!.Species);
            return s.LastFixes;
        });
        // A new character has nothing to lose until it is edited.
        _dirty = false;
        UpdateTitle();
        SetStatus("New character. Give it a name on Appearance.");
    }

    private void OnRandom(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        CommitTyping();
        if (_session?.File == null)
            return;
        var parts = _settings.RandomParts;
        if (parts == Core.Characters.RandomParts.None)
        {
            SetStatus("Nothing to randomise: choose what Random changes with the arrow next to it.");
            return;
        }
        _selected = TopNode(_tab);
        Apply(s => s.Randomize(parts, strength: Math.Clamp(_settings.RandomStrength, 0, 100) / 100f));
        SetStatus($"Randomised {_session.File.Name}. Jobs, loadouts, traits and records were kept.");
    }

    // The check boxes under Random's arrow: what it changes, kept between runs.
    private void BuildRandomParts()
    {
        RandomPartsPanel.Children.Clear();
        RandomPartsPanel.Children.Add(new TextBlock { Text = "Random changes:", Classes = { "hint" }, Margin = new Avalonia.Thickness(2, 0, 2, 2) });
        (Core.Characters.RandomParts Part, string Label)[] parts =
        [
            (Core.Characters.RandomParts.Species, "Species"),
            (Core.Characters.RandomParts.Sex, "Sex"),
            (Core.Characters.RandomParts.Pronouns, "Pronouns"),
            (Core.Characters.RandomParts.Name, "Name"),
            (Core.Characters.RandomParts.Age, "Age"),
            (Core.Characters.RandomParts.Skin, "Skin colour"),
            (Core.Characters.RandomParts.Eyes, "Eye colour"),
            (Core.Characters.RandomParts.Markings, "Markings, hair included"),
            (Core.Characters.RandomParts.Size, "Height and width (Goob)"),
        ];
        foreach (var (part, label) in parts)
        {
            var box = new CheckBox { Content = label, IsChecked = _settings.RandomParts.HasFlag(part) };
            box.IsCheckedChanged += (_, _) =>
            {
                _settings = _settings with { RandomParts = box.IsChecked == true ? _settings.RandomParts | part : _settings.RandomParts & ~part };
                SaveSettings();
            };
            RandomPartsPanel.Children.Add(box);
        }

        // How many markings Random adds, as a share of what upstream's lobby randomiser would.
        var value = new TextBlock { Classes = { "mono" }, Width = 34, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(4, 0, 0, 0) };
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = Math.Clamp(_settings.RandomStrength, 0, 100),
            SmallChange = 5,
            LargeChange = 10,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            MinHeight = 18,
            Width = 140,
        };
        value.Text = $"{slider.Value:0}%";
        slider.ValueChanged += (_, e) =>
        {
            value.Text = $"{e.NewValue:0}%";
            _settings = _settings with { RandomStrength = (int)Math.Round(e.NewValue) };
            SaveSettings();
        };
        var row = new DockPanel { Margin = new Avalonia.Thickness(2, 6, 2, 0) };
        var caption = new TextBlock { Text = "Markings:", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(caption, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(caption);
        row.Children.Add(value);
        row.Children.Add(slider);
        ToolTip.SetTip(row, "How busy random markings get. At 100% every place a layer takes is rolled, as upstream's lobby does; on Euphoria that is dozens of markings. Delta-V's and Euphoria's own lobbies add none. Hair is rolled either way.");
        RandomPartsPanel.Children.Add(row);
        RandomPartsPanel.Children.Add(new TextBlock { Text = "100% is upstream's lobby randomiser.", Classes = { "hint" }, Margin = new Avalonia.Thickness(2, 0, 2, 0) });
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    private async void OnAbout(object? sender, RoutedEventArgs e) => await new AboutWindow().ShowDialog(this);
}

public sealed record CreditRow(string Rsi, string LicenseText, string Copyright)
{
    public CreditRow(CreditLine line)
        : this(line.Rsi, (line.License ?? "unknown") + (line.NonCommercial ? " (non-commercial)" : ""), line.Copyright ?? "")
    {
    }
}

public sealed record SpeciesRow(string Id, string Name, string Sexes, string Ages, string SkinRule, int Layers, string Size, string Source)
{
    /// <summary>Draws the portrait when the table first shows the row.</summary>
    public Lazy<Bitmap?>? PortraitSource { get; init; }

    public Bitmap? Portrait => PortraitSource?.Value;
}

public sealed record TraitRow(string Id, string Name, string Category, int Cost, string Picked, string Status, string Source);

public sealed record GearRow(string Where, string Item, string From, string Id, string? Group);

public sealed record JobRow(string Id, string Name, string Department, string Priority, int Groups);

public sealed record MarkingRow(string Id, string Name, string Layer, int Sprites, string Coloring, string Restriction,
    string License, string Source, string OrganCategory, string LayerKey)
{
    /// <summary>Draws the row's picture when the table first shows the row.</summary>
    public Lazy<Avalonia.Media.Imaging.Bitmap?>? PictureSource { get; init; }

    public Avalonia.Media.Imaging.Bitmap? Picture => PictureSource?.Value;
}
