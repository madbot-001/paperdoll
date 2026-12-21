using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;

namespace Paperdoll.App;

/// <summary>A character file in the roster, as the list and the pictures show it.</summary>
public sealed class RosterRow : INotifyPropertyChanged
{
    private int _issues = -1;
    private string? _fitError;

    public RosterRow(RosterEntry entry, string species)
    {
        Entry = entry;
        Species = entry.IsCharacter ? species : "";
        Name = !entry.IsCharacter ? entry.FileName
            : !string.IsNullOrEmpty(entry.Name) ? entry.Name
            : Path.GetFileNameWithoutExtension(entry.FileName);
        Text = entry.Text;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public RosterEntry Entry { get; }

    public string Name { get; }

    /// <summary>The species as the loaded fork names it, else as the file writes it.</summary>
    public string Species { get; }

    public string Format => !Entry.IsCharacter ? "" : Entry.OldModel ? "Old" : "New";

    public string ModifiedText => Entry.Modified.ToString("yyyy-MM-dd HH:mm");

    /// <summary>The text still to be fitted to the fork; let go once it is.</summary>
    public string? Text { get; private set; }

    /// <summary>The character fitted to the loaded fork, as a group picture holds it; null until fitted, or with no fork.</summary>
    public CastMember? Member { get; private set; }

    /// <summary>How many of the fork's rules changed the character; -1 until known.</summary>
    public int IssueCount => _issues;

    public string IssuesText => !Entry.IsCharacter ? "Unreadable" : _fitError != null ? "Not fitted" : _issues < 0 ? "-" : _issues.ToString();

    public bool HasIssues => !Entry.IsCharacter || _fitError != null || _issues > 0;

    /// <summary>What the Issues column sorts by: the count, with files that could not be read last.</summary>
    public int IssueSort => !Entry.IsCharacter ? int.MaxValue : _fitError != null ? int.MaxValue - 1 : _issues;

    public string Tip
    {
        get
        {
            var fixes = Member?.Fixes.Count > 0
                ? Environment.NewLine + "Fitted to the fork:" + Environment.NewLine + string.Join(Environment.NewLine, Member.Fixes.Select(f => "- " + f.Message))
                : "";
            return !Entry.IsCharacter ? $"{Entry.FileName}: {Entry.Error}"
                : _fitError != null ? $"{Entry.FileName}: could not be fitted to the fork ({_fitError})"
                : Entry.FileName + fixes;
        }
    }

    /// <summary>Fits the character to the fork on the session, which is left as it is: only a copy is changed.</summary>
    public void Fit(EditorSession session)
    {
        if (Text == null)
            return;
        try
        {
            Member = session.CastFromText(Text, Entry.FileName);
            _issues = Member.Fixes.Count;
        }
        // A file that parses but that the fork cannot take stays listed, marked, and can still be opened.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _fitError = e.Message;
        }
        Text = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <summary>
/// The characters in a folder the user chose: a list or pictures of the .yml files there, to open,
/// copy, or put in a group picture. Nothing is read but that folder's own files.
/// </summary>
public partial class RosterWindow : Window
{
    // How long one turn of fitting or drawing may run before the window gets its turn.
    private const int TurnMilliseconds = 20;

    private readonly EditorSession? _session;
    private readonly Action<string?> _folderChosen = _ => { };
    private readonly Action<string> _open = _ => { };
    private readonly Action<IReadOnlyList<string>> _addToGroup = _ => { };
    private readonly ObservableCollection<RosterRow> _listed = [];
    private readonly Dictionary<string, Bitmap?> _thumbs = [];
    private readonly Queue<(Border Box, RosterRow Row, int Generation)> _drawQueue = [];
    private List<RosterRow> _all = [];
    private List<RosterRow> _shown = [];
    private List<string> _chosen = [];
    private CancellationTokenSource _cancel = new();
    private string? _folder;
    private object? _content;
    private string _notes = "";
    private int _generation;
    private bool _fitted, _reading, _closed, _syncing, _pumpPosted;

    public RosterWindow() => InitializeComponent();

    /// <param name="session">The editor, whose fork the characters are fitted to; none leaves them unfitted.</param>
    /// <param name="folder">The folder to show; null until one is chosen.</param>
    /// <param name="folderChosen">Told the folder the user chose, to be remembered.</param>
    /// <param name="open">Told the character to open; the window closes and the caller opens it.</param>
    /// <param name="addToGroup">Told the characters to put in a group picture; the window closes and the caller makes it.</param>
    public RosterWindow(EditorSession? session, string? folder, Action<string?> folderChosen, Action<string> open, Action<IReadOnlyList<string>> addToGroup) : this()
    {
        _session = session;
        _folder = folder;
        _folderChosen = folderChosen;
        _open = open;
        _addToGroup = addToGroup;

        RosterGrid.ItemsSource = _listed;
        RosterGrid.SelectionChanged += OnListSelection;
        SearchBox.TextChanged += (_, _) => ShowRows();
        RosterTiles.TileWidth = 130;
        RosterTiles.TileHeight = 108;
        RosterTiles.Build = BuildTile;
        RosterTiles.NameOf = key => _all.FirstOrDefault(r => r.Entry.Path == key)?.Name ?? key;
        RosterTiles.ActivateOnEnter = true;
        RosterTiles.Clicked += key =>
        {
            Choose([key]);
            SyncList();
        };
        RosterTiles.Activated += key => OpenPath(key);
        Closed += (_, _) =>
        {
            _closed = true;
            _cancel.Cancel();
            _drawQueue.Clear();
            DisposeThumbs(now: true);
        };
        ShowFolder();
        Ready = LoadAsync();
    }

    /// <summary>Completes when the folder has been read and its characters fitted to the fork (or when it was cancelled).</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    /// <summary>The folder shown; null until one is chosen.</summary>
    public string? Folder => _folder;

    /// <summary>Every file read from the folder, by name.</summary>
    public IReadOnlyList<RosterRow> AllRows => _all;

    /// <summary>The rows the search lets through, as the list and the pictures show them.</summary>
    public IReadOnlyList<RosterRow> ShownRows => _shown;

    /// <summary>The files chosen, by path.</summary>
    public IReadOnlyList<string> Chosen => _chosen;

    /// <summary>Whether the pictures show rather than the table.</summary>
    public bool GridShown => RosterTiles.IsVisible;

    /// <summary>Reads the folder again.</summary>
    public Task RefreshAsync() => Ready = LoadAsync();

    /// <summary>Shows another folder, and tells the caller to remember it.</summary>
    public Task SetFolderAsync(string folder)
    {
        _folder = folder;
        _folderChosen(folder);
        ShowFolder();
        return Ready = LoadAsync();
    }

    private void ShowFolder()
    {
        FolderText.Text = _folder ?? "No folder chosen";
        ToolTip.SetTip(FolderText, _folder);
        RefreshButton.IsEnabled = _folder != null;
    }

    // ----- Reading the folder -----

    private async Task LoadAsync()
    {
        var generation = ++_generation;
        // What was chosen stays chosen, if it is still there once the folder is read.
        var keep = _chosen.ToList();
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        var cancel = _cancel.Token;
        DisposeThumbs(now: false);
        _drawQueue.Clear();
        _fitted = false;
        _notes = "";
        _all = [];
        _reading = _folder != null;
        ShowRows();
        if (_folder == null || _closed)
            return;

        StatusText.Text = "Reading the folder...";
        var folder = _folder;
        RosterScanResult result;
        try
        {
            result = await Task.Run(() => RosterScan.ScanAsync(folder, cancel), cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // Closed, or another folder asked for, while it was read.
        if (_closed || generation != _generation)
            return;

        _reading = false;
        _content = _session?.Content;
        _chosen = keep;
        _all = result.Entries.Select(e => new RosterRow(e, SpeciesName(e))).ToList();
        var unreadable = _all.Count(r => !r.Entry.IsCharacter);
        _notes = string.Join(" ", new[]
        {
            result.Error != null ? $"Could not read the folder: {result.Error}" : null,
            result.Oversized > 0 ? $"{result.Oversized} over 1 MB skipped." : null,
            unreadable > 0 ? $"{unreadable} could not be read." : null,
            result.Beyond > 0 ? $"{result.Beyond} more than the first {RosterScan.MaxFiles} left out." : null,
        }.OfType<string>());
        StatusText.Text = _notes;
        ShowRows();
        await FitAsync(generation);
    }

    private string SpeciesName(RosterEntry entry)
    {
        var id = entry.Species ?? "";
        return _session?.Content?.Characters.Species.TryGetValue(id, out var species) == true ? _session.DisplayName(species) : id;
    }

    // Fits each character to the fork a little at a time, so a large folder never holds the window up.
    private async Task FitAsync(int generation)
    {
        var clock = Stopwatch.StartNew();
        foreach (var row in _all.ToList())
        {
            if (_closed || generation != _generation)
                return;
            if (ForkMoved())
            {
                Ready = LoadAsync();
                return;
            }
            if (_session?.Content != null && row.Entry.IsCharacter)
                row.Fit(_session);
            if (clock.ElapsedMilliseconds >= TurnMilliseconds)
            {
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                clock.Restart();
            }
        }
        if (_closed || generation != _generation)
            return;
        // Now the pictures can be drawn, and the tiles take the fitted names.
        _fitted = true;
        ShowRows();
    }

    // The fork changed since the characters were fitted: what was drawn for the old one is not wanted.
    private bool ForkMoved() => !ReferenceEquals(_session?.Content, _content);

    // ----- What is shown -----

    private void ShowRows()
    {
        var words = (SearchBox.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _shown = _all
            .Where(r => words.All(w => r.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                || r.Species.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                || r.Entry.FileName.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Entry.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // The table keeps its sort, so it is changed in place rather than replaced.
        if (!_shown.SequenceEqual(_listed))
        {
            _syncing = true;
            _listed.Clear();
            foreach (var row in _shown)
                _listed.Add(row);
            _syncing = false;
        }
        RosterTiles.SetKeys(_shown.Select(r => r.Entry.Path), $"{_generation}|{_fitted}");

        _chosen = _chosen.Where(p => _shown.Any(r => r.Entry.Path == p)).ToList();
        SyncList();
        ShowChoice();

        var all = _all.Count;
        CountText.Text = _shown.Count == all ? $"{all} {(all == 1 ? "character" : "characters")}" : $"{_shown.Count} of {all}";
        EmptyText.Text = _folder == null ? "Choose the folder your exported characters are in."
            : _reading ? ""
            : _all.Count == 0 ? "There are no character .yml files in this folder."
            : _shown.Count == 0 ? "Nothing matches the search."
            : "";
        EmptyText.IsVisible = EmptyText.Text.Length > 0;
    }

    private void OnView(object? sender, RoutedEventArgs e)
    {
        var grid = (sender as Button)?.Tag as string != "List";
        RosterTiles.IsVisible = grid;
        RosterGrid.IsVisible = !grid;
        GridButton.Classes.Set("on", grid);
        ListButton.Classes.Set("on", !grid);
        SyncList();
    }

    // ----- Choosing -----

    private void Choose(IEnumerable<string> paths)
    {
        _chosen = paths.ToList();
        ShowChoice();
    }

    // The table's selection follows the choice, which either view may have made.
    private void SyncList()
    {
        var rows = _chosen.Select(p => _shown.FirstOrDefault(r => r.Entry.Path == p)).OfType<RosterRow>().ToList();
        if (rows.SequenceEqual(RosterGrid.SelectedItems.OfType<RosterRow>()))
            return;
        _syncing = true;
        RosterGrid.SelectedItems.Clear();
        foreach (var row in rows)
            RosterGrid.SelectedItems.Add(row);
        _syncing = false;
    }

    private void OnListSelection(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing)
            return;
        Choose(RosterGrid.SelectedItems.OfType<RosterRow>().Select(r => r.Entry.Path));
    }

    private IReadOnlyList<RosterRow> ChosenCharacters() =>
        _chosen.Select(p => _shown.FirstOrDefault(r => r.Entry.Path == p)).OfType<RosterRow>().Where(r => r.Entry.IsCharacter).ToList();

    private void ShowChoice()
    {
        var characters = ChosenCharacters();
        OpenButton.IsEnabled = characters.Count == 1 && _chosen.Count == 1;
        DuplicateButton.IsEnabled = OpenButton.IsEnabled;
        GroupButton.IsEnabled = characters.Count > 0;
        RosterTiles.SelectedKey = _chosen.FirstOrDefault();
    }

    // ----- Actions -----

    private async void OnChooseFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var start = _folder != null && Directory.Exists(_folder) ? await StorageProvider.TryGetFolderFromPathAsync(_folder) : null;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Choose the folder your characters are in",
                AllowMultiple = false,
                SuggestedStartLocation = start,
            });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
                await SetFolderAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            StatusText.Text = $"Could not choose that folder: {ex.Message}";
        }
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (ChosenCharacters() is [var only] && _chosen.Count == 1)
            OpenPath(only.Entry.Path);
    }

    private void OpenPath(string path)
    {
        if (_all.FirstOrDefault(r => r.Entry.Path == path) is not { Entry.IsCharacter: true })
            return;
        _open(path);
        Close();
    }

    private void OnRowDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        // Only a row opens: not the header, nor the bar beside it.
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<DataGridRow>().FirstOrDefault()?.DataContext is RosterRow row)
            OpenPath(row.Entry.Path);
    }

    private void OnAddToGroup(object? sender, RoutedEventArgs e)
    {
        var paths = ChosenCharacters().Select(r => r.Entry.Path).ToList();
        if (paths.Count == 0)
            return;
        _addToGroup(paths);
        Close();
    }

    private async void OnDuplicate(object? sender, RoutedEventArgs e) => await DuplicateAsync();

    /// <summary>Copies the chosen character beside its file, lists the copy and chooses it; done once the list is read again.</summary>
    public async Task DuplicateAsync()
    {
        if (ChosenCharacters() is not [var only] || _chosen.Count != 1)
            return;
        DuplicateButton.IsEnabled = false;
        string copy;
        try
        {
            var path = only.Entry.Path;
            copy = await Task.Run(() => RosterScan.Duplicate(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            StatusText.Text = $"Could not copy {only.Entry.FileName}: {ex.Message}";
            ShowChoice();
            return;
        }
        if (_closed)
            return;
        // The copy is listed and chosen, so it can be opened or copied again at once.
        _chosen = [copy];
        await RefreshAsync();
        if (!_closed)
            StatusText.Text = $"Copied {only.Entry.FileName} to {Path.GetFileName(copy)}. {_notes}".Trim();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    // ----- Pictures -----

    private Control BuildTile(string path)
    {
        var row = _all.FirstOrDefault(r => r.Entry.Path == path);
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(box);
        if (row == null)
            return stack;
        if (!row.Entry.IsCharacter)
            box.Child = new TextBlock { Text = "⚠", Classes = { "warning" }, FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        else if (_thumbs.TryGetValue(path, out var picture))
        {
            if (picture != null)
                box.Child = Crisp(new Image { Source = picture, Width = 64, Height = 64 });
        }
        else if (row.Member != null)
        {
            _drawQueue.Enqueue((box, row, _generation));
            if (!_pumpPosted)
            {
                _pumpPosted = true;
                Dispatcher.UIThread.Post(PumpPictures, DispatcherPriority.Background);
            }
        }
        stack.Children.Add(new TextBlock { Text = row.Name, FontWeight = FontWeight.SemiBold, MaxHeight = 15, MaxWidth = 122, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock
        {
            Text = row.Entry.IsCharacter ? row.Species : "Unreadable",
            Classes = { row.HasIssues ? "warning" : "hint" },
            MaxHeight = 15,
            MaxWidth = 122,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        ToolTip.SetTip(stack, row.Tip);
        return stack;
    }

    private static Image Crisp(Image image)
    {
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        return image;
    }

    // Draws the pictures of the tiles in view a few at a time, between turns of the window.
    private void PumpPictures()
    {
        _pumpPosted = false;
        if (_closed)
            return;
        if (ForkMoved())
        {
            _drawQueue.Clear();
            Ready = LoadAsync();
            return;
        }
        var clock = Stopwatch.StartNew();
        while (_drawQueue.Count > 0 && clock.ElapsedMilliseconds < TurnMilliseconds)
        {
            var (box, row, generation) = _drawQueue.Dequeue();
            // A tile scrolled away or replaced meanwhile is drawn when it next shows.
            if (generation != _generation || TopLevel.GetTopLevel(box) == null)
                continue;
            if (Thumbnail(row) is { } picture)
                box.Child = Crisp(new Image { Source = picture, Width = 64, Height = 64 });
        }
        if (_drawQueue.Count > 0)
        {
            _pumpPosted = true;
            Dispatcher.UIThread.Post(PumpPictures, DispatcherPriority.Background);
        }
    }

    // The character on floor plates, enlarged in whole steps; null for one that cannot be drawn.
    private Bitmap? Thumbnail(RosterRow row)
    {
        if (_thumbs.TryGetValue(row.Entry.Path, out var cached))
            return cached;
        Bitmap? picture = null;
        try
        {
            using var sprite = _session!.RenderCast(row.Member!);
            using var canvas = FloorCanvas.Compose(64, 64, 2, sprite, _session.CastScale(row.Member!));
            picture = FloorCanvas.ToAvalonia(canvas);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A character that cannot be drawn simply has no picture.
        }
        return _thumbs[row.Entry.Path] = picture;
    }

    // Pictures of tiles still on show are let go a moment later, once the tiles are gone.
    private void DisposeThumbs(bool now)
    {
        var old = _thumbs.Values.OfType<Bitmap>().ToList();
        _thumbs.Clear();
        if (old.Count == 0)
            return;
        if (now)
            old.ForEach(b => b.Dispose());
        else
            Dispatcher.UIThread.Post(() => old.ForEach(b => b.Dispose()), DispatcherPriority.Background);
    }
}
