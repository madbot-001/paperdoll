using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Paperdoll.App.Preview;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Forks;
using Paperdoll.Core.Profiles;
using Paperdoll.Core.Rendering;
using SkiaSharp;

namespace Paperdoll.App;

/// <summary>What the open character is compared with.</summary>
public enum CompareMode
{
    /// <summary>The file it was last saved to or opened from.</summary>
    SavedFile,

    /// <summary>A character file the user picks.</summary>
    OtherFile,

    /// <summary>The character as switching to another downloaded fork would leave it.</summary>
    Fork,
}

/// <summary>One row of the comparison as the table shows it.</summary>
/// <param name="Mark">A sign for the kind, so the kind reads without its colour: + added, − removed, ~ changed, ! rule fix.</param>
public sealed record CompareRow(string Mark, string Area, string Field, string Before, string After, string Note, CharacterDiffKind Kind)
{
    public static CompareRow From(CharacterDiffRow row) => new(row.Kind switch
    {
        CharacterDiffKind.Added => "+",
        CharacterDiffKind.Removed => "−",
        CharacterDiffKind.RuleFix => "!",
        _ => "~",
    }, row.Area, row.Field, row.Before, row.After, row.Note ?? "", row.Kind);
}

/// <summary>
/// Lists what differs between the open character and its saved file, another file, or itself
/// fitted to another downloaded fork, with a picture of each. Only reads: the character, its
/// file and the session's fork stay as they are. Closes with the fork to switch to, or null.
/// </summary>
public partial class CompareWindow : Window
{
    private readonly EditorSession? _session;
    private readonly string? _savedPath;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ForkInfo>>>? _forks;

    // Stops the load under way when another starts or the window closes.
    private CancellationTokenSource _work = new();
    private bool _closed;
    private string? _otherPath;
    private ForkPreview? _preview;
    private Bitmap? _beforePicture;
    private Bitmap? _afterPicture;
    private IReadOnlyList<CharacterDiffRow> _rows = [];
    private bool _forksListed;

    public CompareWindow() => InitializeComponent();

    /// <param name="savedPath">The file the character was last saved to or opened from; null when it has none.</param>
    /// <param name="forks">The downloaded forks it can be previewed on, the loaded one left out.</param>
    public CompareWindow(EditorSession session, CompareMode mode, string? savedPath, Func<CancellationToken, Task<IReadOnlyList<ForkInfo>>> forks) : this()
    {
        _session = session;
        _savedPath = savedPath;
        _forks = forks;
        DiffGrid.LoadingRow += (_, e) =>
        {
            var kind = (e.Row.DataContext as CompareRow)?.Kind;
            e.Row.Classes.Set("fix", kind == CharacterDiffKind.RuleFix);
            e.Row.Classes.Set("added", kind == CharacterDiffKind.Added);
            e.Row.Classes.Set("removed", kind == CharacterDiffKind.Removed);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _work.Cancel();
            ShowPictures(null, null);
        };
        ModeBox.SelectedIndex = (int)mode;
    }

    /// <summary>The comparison under way or last made; it never fails, but reports in the status line.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Every difference found.</summary>
    public IReadOnlyList<CharacterDiffRow> Rows => _rows;

    /// <summary>The differences the filters leave in the table.</summary>
    public IReadOnlyList<CharacterDiffRow> ShownRows { get; private set; } = [];

    public CompareMode Mode => (CompareMode)Math.Max(0, ModeBox.SelectedIndex);

    /// <summary>The fork chosen with Switch to this fork; null until then.</summary>
    public ForkInfo? Choice { get; private set; }

    public bool HasBeforePicture => _beforePicture != null;

    public bool HasAfterPicture => _afterPicture != null;

    /// <summary>Compares with a character file on this computer.</summary>
    public Task CompareWithFileAsync(string path)
    {
        _otherPath = path;
        if (Mode != CompareMode.OtherFile)
            ModeBox.SelectedIndex = (int)CompareMode.OtherFile;
        else
            Start(token => CompareFileAsync(path, token));
        return Pending;
    }

    /// <summary>Previews the character on a fork of the list.</summary>
    public Task PreviewOnAsync(ForkInfo fork)
    {
        ForkPicker.SelectedItem = ForkPicker.Items.OfType<ForkInfo>().FirstOrDefault(f => f.Id == fork.Id);
        return Pending;
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_session == null)
            return;
        var mode = Mode;
        ChooseFileButton.IsVisible = mode == CompareMode.OtherFile;
        ForkPicker.IsVisible = SwitchButton.IsVisible = mode == CompareMode.Fork;
        SwitchButton.IsEnabled = false;
        _preview = null;
        BeforeLabel.Text = mode == CompareMode.Fork ? $"Before: {_session.Fork?.Name}" : "Before: the file";
        AfterLabel.Text = mode == CompareMode.Fork ? "After: the other fork" : "After: as open now";
        switch (mode)
        {
            case CompareMode.SavedFile when _savedPath != null && File.Exists(_savedPath):
                SourceText.Text = Path.GetFileName(_savedPath);
                ToolTip.SetTip(SourceText, _savedPath);
                Start(token => CompareFileAsync(_savedPath, token));
                break;
            case CompareMode.SavedFile:
                Clear("This character has not been saved to a file yet. Choose Other .yml file... to compare with another.");
                break;
            case CompareMode.OtherFile when _otherPath != null:
                SourceText.Text = Path.GetFileName(_otherPath);
                ToolTip.SetTip(SourceText, _otherPath);
                Start(token => CompareFileAsync(_otherPath, token));
                break;
            case CompareMode.OtherFile:
                Clear("Choose a character file to compare with.");
                break;
            case CompareMode.Fork:
                Clear("");
                SourceText.Text = "";
                Start(ListForksAsync);
                break;
        }
    }

    // Empties the table and pictures, and says why.
    private void Clear(string status)
    {
        _work.Cancel();
        SourceText.Text = "";
        ToolTip.SetTip(SourceText, null);
        _rows = [];
        ShowRows();
        ShowPictures(null, null);
        StatusText.Text = status;
    }

    // Starts a comparison in place of the one under way. The one before is only cancelled, not
    // disposed: its work may still be looking at its token.
    private void Start(Func<CancellationToken, Task> work)
    {
        _work.Cancel();
        var current = _work = new CancellationTokenSource();
        var task = Run(work, current.Token);
        // Work that started another as it ran (a fork list picking its first fork) leaves that one pending.
        if (_work == current)
            Pending = task;
    }

    private async Task Run(Func<CancellationToken, Task> work, CancellationToken token)
    {
        try
        {
            await work(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_closed && !token.IsCancellationRequested)
                StatusText.Text = e.Message;
        }
    }

    private async Task CompareFileAsync(string path, CancellationToken token)
    {
        var session = _session!;
        StatusText.Text = $"Reading {Path.GetFileName(path)}";
        string text;
        try
        {
            text = await CharacterFile.ReadTextAsync(path, token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            Clear($"Could not read {Path.GetFileName(path)}: {e.Message}");
            return;
        }
        token.ThrowIfCancellationRequested();
        if (_closed)
            return;
        CharacterFile before;
        CharacterLook beforeLook;
        try
        {
            (before, beforeLook) = session.ReadAsWritten(text);
        }
        catch (FormatException e)
        {
            Clear($"{Path.GetFileName(path)} is not a character file: {e.Message}");
            return;
        }
        _rows = CharacterDiff.Compare(before, beforeLook, session.File!, session.Look);
        ShowRows();
        ShowPictures(Picture(() =>
        {
            var (file, look) = session.CheckedCopy(text);
            return session.RenderForCompare(file, look);
        }), Picture(() => session.RenderForCompare(session.File!, session.Look!)));
        StatusText.Text = $"{Path.GetFileName(path)} (before) against the character as open now (after).";
    }

    private async Task ListForksAsync(CancellationToken token)
    {
        StatusText.Text = "Listing downloaded forks";
        var forks = await _forks!(token);
        token.ThrowIfCancellationRequested();
        if (_closed)
            return;
        _forksListed = false;
        ForkPicker.ItemsSource = forks;
        ForkPicker.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ForkInfo.Name));
        _forksListed = true;
        if (forks.Count == 0)
        {
            StatusText.Text = "No other downloaded fork to preview on. Download one from Fork > Forks... first.";
            return;
        }
        StatusText.Text = "Choose a fork to see the character as switching to it would leave it.";
        // Picking it starts the preview, which becomes what is pending.
        ForkPicker.SelectedIndex = 0;
    }

    private void OnForkPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_session == null || !_forksListed || ForkPicker.SelectedItem is not ForkInfo fork)
            return;
        SwitchButton.IsEnabled = false;
        _preview = null;
        AfterLabel.Text = $"After: {fork.Name}";
        Start(token => PreviewAsync(fork, token));
    }

    private async Task PreviewAsync(ForkInfo fork, CancellationToken token)
    {
        var session = _session!;
        // What switching would fit: the character from before any earlier switch changed it.
        var source = session.CharacterSource() ?? session.File!.ToYaml();
        var progress = new Progress<string>(text =>
        {
            if (!_closed && !token.IsCancellationRequested)
                StatusText.Text = text;
        });
        StatusText.Text = $"Reading {fork.Name}";
        var preview = await Task.Run(() => session.PreviewOnForkAsync(fork, source, progress, token), token);
        token.ThrowIfCancellationRequested();
        if (_closed)
            return;
        _preview = preview;
        _rows = CharacterDiff.Compare(session.File!, session.Look, preview.File, preview.Look, preview.Fixes);
        ShowRows();
        ShowPictures(Picture(() => session.RenderForCompare(session.File!, session.Look!)), Picture(() => EditorSession.RenderForCompare(preview)));
        SwitchButton.IsEnabled = true;
        StatusText.Text = $"The character on {session.Fork?.Name} (before) and as switching to {fork.Name} would leave it (after). Nothing has changed yet.";
    }

    // A picture for the window, or null when it cannot be drawn (a sprite the fork lacks).
    private static Bitmap? Picture(Func<SKBitmap> render)
    {
        try
        {
            using var bitmap = render();
            return FloorCanvas.ToAvalonia(bitmap);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    // Shows two pictures in place of the last two, which are let go.
    private void ShowPictures(Bitmap? before, Bitmap? after)
    {
        if (_closed && (before != null || after != null))
        {
            before?.Dispose();
            after?.Dispose();
            before = after = null;
        }
        BeforeImage.Source = before;
        AfterImage.Source = after;
        _beforePicture?.Dispose();
        _afterPicture?.Dispose();
        (_beforePicture, _afterPicture) = (before, after);
    }

    private void OnFilterChanged(object? sender, RoutedEventArgs e) => ShowRows();

    private void ShowRows()
    {
        var search = SearchBox.Text?.Trim() ?? "";
        var onlyChanges = OnlyChangesBox.IsChecked == true;
        ShownRows = _rows
            .Where(r => !onlyChanges || r.Kind != CharacterDiffKind.RuleFix)
            .Where(r => search.Length == 0 || new[] { r.Area, r.Field, r.Before, r.After, r.Note ?? "" }.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        DiffGrid.ItemsSource = ShownRows.Select(CompareRow.From).ToList();
        var summary = CharacterDiff.Summary(_rows);
        SummaryText.Text = ShownRows.Count == _rows.Count ? summary : $"{summary} ({ShownRows.Count} shown)";
    }

    private static readonly FilePickerFileType CharacterFiles = new("Character files") { Patterns = ["*.yml"] };

    private async void OnChooseFile(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a character file to compare with",
                FileTypeFilter = [CharacterFiles],
            });
            if (files.Count == 0 || _closed)
                return;
            if (files[0].TryGetLocalPath() is not { } path)
            {
                StatusText.Text = "Only files on this computer can be compared.";
                return;
            }
            await CompareWithFileAsync(path);
        }
        catch (Exception ex)
        {
            if (!_closed)
                StatusText.Text = $"Could not choose a file: {ex.Message}";
        }
    }

    private void OnSwitch(object? sender, RoutedEventArgs e)
    {
        if (_preview == null)
            return;
        Choice = _preview.Fork;
        Close(Choice);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(null);

    /// <summary>
    /// The downloaded forks the character can be previewed on: editable ones other than the loaded
    /// one, in name order, 18+ ones only when shown.
    /// </summary>
    public static IReadOnlyList<ForkInfo> Choosable(IEnumerable<ForkStatus> statuses, ForkInfo? loaded, bool showAdult) =>
        statuses.Where(s => s.Downloaded && s.Editable && s.Fork.Id != loaded?.Id && (showAdult || !s.Fork.Adult))
            .Select(s => s.Fork)
            .OrderBy(f => f.Name, StringComparer.CurrentCulture)
            .ToList();
}
