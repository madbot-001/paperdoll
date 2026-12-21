using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Paperdoll.App.Preview;

namespace Paperdoll.App;

/// <summary>
/// The Wardrobe's items as pictures (the default) or as the table. Each tile draws its item's
/// picture; the pictures a fork has not downloaded yet are fetched, only for the tiles in view,
/// a moment after the view settles.
/// </summary>
public partial class MainWindow
{
    // The choices the tiles show, by tile key.
    private readonly Dictionary<string, WardrobeRow> _wardrobeTiles = [];

    // The pictures drawn so far, by item, for the fork's content they were drawn for.
    private readonly Dictionary<string, Bitmap?> _wardrobePictures = [];
    private object? _wardrobePicturesFor;

    // What the tiles were last laid out for, so a new slot, search or category starts at the top.
    private string _wardrobeTilesFor = "";

    private const string JobKey = "*job";
    private const string NothingKey = "*nothing";

    private static readonly IBrush PlaceholderBrush = new SolidColorBrush(Color.Parse("#2A3038"));

    /// <summary>Whether the Wardrobe lists its items as pictures rather than the table.</summary>
    public bool WardrobeAsGrid => WardrobeTiles.IsVisible;

    private void SetUpWardrobeTiles()
    {
        WardrobeTiles.TileWidth = 88;
        WardrobeTiles.TileHeight = 96;
        WardrobeTiles.Build = BuildWardrobeTile;
        WardrobeTiles.NameOf = key => _wardrobeTiles.TryGetValue(key, out var row) ? row.Name : key;
        // Where every slot is listed, the item worn in each is marked; in a slot, the chosen tile is.
        WardrobeTiles.IsInUse = key => _wardrobeAll && _wardrobeTiles.TryGetValue(key, out var row) && row.Worn == "Yes";
        WardrobeTiles.Clicked += OnWardrobeTileClicked;
        WardrobeTiles.ViewChanged += ScheduleWardrobeIcons;
        WardrobeCategory.SelectionChanged += OnWardrobeCategoryChanged;
        WardrobePropsBox.IsCheckedChanged += OnWardrobePropsToggled;
        // A click in the table picks at once; its arrow keys wait a moment before a download.
        WardrobeGrid.AddHandler(PointerPressedEvent, (_, _) => _wardrobePointerPick = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        WardrobeGrid.AddHandler(KeyDownEvent, (_, _) => _wardrobePointerPick = false, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SetWardrobeView(grid: true);
    }

    // The choice is kept for the next start.
    private void OnWardrobeView(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var grid = (sender as Button)?.Tag as string != "List";
        SetWardrobeView(grid);
        if (_settings.WardrobeAsList == grid)
        {
            _settings = _settings with { WardrobeAsList = !grid };
            SaveSettings();
        }
    }

    private void SetWardrobeView(bool grid)
    {
        WardrobeTiles.IsVisible = grid;
        WardrobeGrid.IsVisible = !grid;
        WardrobeGridButton.Classes.Set("on", grid);
        WardrobeListButton.Classes.Set("on", !grid);
        CancelWardrobeIcons();
        // The view not showing keeps no selection of its own: fill it from the list again.
        if (_session?.Look != null && _tab == EditorTab.Wardrobe)
            FilterWardrobe();
    }

    private static string KeyOf(WardrobeRow row, bool all) =>
        row.FromJob ? JobKey : row.Entity == null ? NothingKey : all ? $"{row.Slot}\t{row.Entity}" : row.Entity;

    // The tiles for the rows (the pinned two first, then the items), and the one chosen.
    private void ShowWardrobeTiles(List<WardrobeRow> rows, WardrobeRow? chosen, string filter, string? category)
    {
        _wardrobeTiles.Clear();
        var keys = new List<string>(rows.Count);
        var names = 0;
        foreach (var row in rows)
        {
            var key = KeyOf(row, _wardrobeAll);
            if (_wardrobeTiles.TryAdd(key, row))
            {
                keys.Add(key);
                names = HashCode.Combine(names, row.Name);
            }
        }
        // Another slot, search or category starts at the top of the list.
        var layout = $"{_selected.Group}|{filter}|{category}";
        var changed = layout != _wardrobeTilesFor;
        _wardrobeTilesFor = layout;
        WardrobeTiles.TileHeight = _wardrobeAll ? 108 : 96;
        WardrobeTiles.SetKeys(keys, $"{_session?.Content?.Commit}|{_wardrobeAll}|{ShowTechnicalDetails}|{names}");
        if (changed)
            WardrobeTiles.ScrollToHome();
        WardrobeTiles.SelectedKey = chosen == null ? null : KeyOf(chosen, _wardrobeAll);
        WardrobeTiles.ShowStates();
        ScheduleWardrobeIcons();
    }

    private async void OnWardrobeTileClicked(string key)
    {
        if (!_wardrobeTiles.TryGetValue(key, out var row) || _session?.Look == null)
            return;
        // A click starts the item on at once: only the arrow keys in the table wait.
        await PickWardrobeRow(row, pause: false);
        // Whatever came of it, the chosen tile is the one worn (or being downloaded).
        if (_session?.Look != null && _tab == EditorTab.Wardrobe)
            WardrobeTiles.SelectedKey = _wardrobeAll ? null : WardrobeChosenKey();
    }

    private string? WardrobeChosenKey()
    {
        var pending = _selected.Group is { } slot ? PendingIn(slot) : null;
        var row = pending != null ? _wardrobeTiles.Values.FirstOrDefault(r => r.Entity == pending) : _wardrobeTiles.Values.FirstOrDefault(r => r.Worn == "Yes");
        return row == null ? null : KeyOf(row, _wardrobeAll);
    }

    private Control BuildWardrobeTile(string key)
    {
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center, Background = PlaceholderBrush };
        stack.Children.Add(box);
        if (!_wardrobeTiles.TryGetValue(key, out var row))
            return stack;
        stack.Children.Add(new TextBlock
        {
            Text = row.Name,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            MaxWidth = 80,
            MaxHeight = 30,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        if (_wardrobeAll)
            stack.Children.Add(new TextBlock { Text = row.SlotText, Classes = { "hint" }, MaxHeight = 14, MaxWidth = 80, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center });
        if (row.Entity == null && !row.FromJob)
            box.Background = null;
        ShowWardrobePicture(box, row);
        ToolTip.SetTip(stack, WardrobeTip(row));
        return stack;
    }

    // The tooltip: the name as the tile has it, what the item is, the slot where every slot is listed, and the id with Technical details.
    private Control WardrobeTip(WardrobeRow row)
    {
        var tip = new StackPanel { Spacing = 3, MaxWidth = 320 };
        tip.Children.Add(new TextBlock { Text = row.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (row.Entity == null)
        {
            tip.Children.Add(new TextBlock
            {
                Text = row.FromJob ? "Wear what the job's outfit puts in this slot." : "Wear nothing in this slot.",
                Classes = { "hint" },
                TextWrapping = TextWrapping.Wrap,
            });
            return tip;
        }
        if (!string.IsNullOrWhiteSpace(row.Description))
            tip.Children.Add(new TextBlock { Text = row.Description, TextWrapping = TextWrapping.Wrap });
        if (_wardrobeAll)
            tip.Children.Add(new TextBlock { Text = $"Slot: {row.SlotText}", Classes = { "hint" } });
        if (ShowTechnicalDetails)
            tip.Children.Add(new TextBlock { Text = row.Id, FontFamily = (FontFamily)this.FindResource("MonoFont")!, Classes = { "hint" }, TextWrapping = TextWrapping.Wrap });
        return tip;
    }

    // Draws the tile's picture a moment after the tile shows, when its files are here; until then (or
    // without a picture) the frame stays.
    private void ShowWardrobePicture(Border box, WardrobeRow row)
    {
        if (row.Shows is not { } id || _session?.Look == null)
            return;
        RetireWardrobePictures();
        if (_wardrobePictures.TryGetValue(id, out var picture))
        {
            if (picture != null)
                box.Child = Crisp(new Image { Source = picture, Width = 48, Height = 48 });
            return;
        }
        if (_session.MissingWardrobeIcons([id]).Count > 0 || box.Tag != null)
            return;
        box.Tag = "queued";
        DrawLater(box, () => WardrobePicture(id), _ => { });
    }

    // The item's picture, kept for the fork in use. Not kept while its files are still to come.
    private Bitmap? WardrobePicture(string id)
    {
        var session = _session;
        if (session?.Look == null)
            return null;
        RetireWardrobePictures();
        if (_wardrobePictures.TryGetValue(id, out var cached))
            return cached;
        Bitmap? picture = null;
        try
        {
            using var icon = session.WardrobeIcon(id);
            if (icon != null)
                picture = FloorCanvas.ToAvalonia(icon);
        }
        catch (Exception)
        {
            // An item whose picture cannot be drawn keeps its frame.
        }
        if (picture != null || session.MissingWardrobeIcons([id]).Count == 0)
            _wardrobePictures[id] = picture;
        return picture;
    }

    // Another fork's pictures are let go once its tiles replace the old ones.
    private void RetireWardrobePictures()
    {
        if (ReferenceEquals(_wardrobePicturesFor, _session?.Content))
            return;
        DisposeLater(_wardrobePictures.Values);
        _wardrobePictures.Clear();
        _wardrobePicturesFor = _session?.Content;
    }

    // Fetching the pictures of the tiles in view: a short wait after the view settles, then one batch.
    private CancellationTokenSource? _iconWait;
    private CancellationTokenSource? _iconCancel;
    private bool _iconsBusy, _iconsAgain;

    // Each call starts the wait afresh, so a scroll in motion fetches nothing until it rests.
    private async void ScheduleWardrobeIcons()
    {
        if (_closed || _session?.Look == null || !WardrobeTiles.IsVisible || _tab != EditorTab.Wardrobe)
            return;
        _iconWait?.Cancel();
        var wait = _iconWait = new CancellationTokenSource();
        try
        {
            await Task.Delay(100, wait.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (_iconWait == wait)
                _iconWait = null;
            wait.Dispose();
        }
        RunWardrobeIcons();
    }

    /// <summary>Stops the pictures being fetched and the wait before they are: the slot, search or view changed.</summary>
    private void CancelWardrobeIcons()
    {
        _iconWait?.Cancel();
        _iconCancel?.Cancel();
    }

    // The items the tiles in view draw.
    private List<string> RealizedWardrobeItems() =>
        WardrobeTiles.RealizedKeys.Select(k => _wardrobeTiles.GetValueOrDefault(k)?.Shows).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    private async void RunWardrobeIcons()
    {
        var session = _session;
        if (_closed || session?.Look == null || !WardrobeTiles.IsVisible || _tab != EditorTab.Wardrobe)
            return;
        if (_iconsBusy)
        {
            // Done with what is being fetched, the view is looked at again.
            _iconsAgain = true;
            return;
        }
        DrawWardrobePictures();
        var missing = session.MissingWardrobeIcons(RealizedWardrobeItems());
        if (missing.Count == 0)
            return;
        var cancel = _iconCancel = new CancellationTokenSource();
        var cancelled = false;
        _iconsBusy = true;
        try
        {
            await session.FetchWardrobeIconsAsync(missing, cancel.Token);
        }
        catch (Exception)
        {
            // Cancelled by a change of view, or offline: the tiles keep their frames and names.
            cancelled = cancel.IsCancellationRequested;
        }
        finally
        {
            _iconsBusy = false;
            cancelled |= cancel.IsCancellationRequested;
            if (_iconCancel == cancel)
                _iconCancel = null;
            cancel.Dispose();
        }
        if (_closed || cancelled || session != _session || !WardrobeTiles.IsVisible || _tab != EditorTab.Wardrobe)
            return;
        DrawWardrobePictures();
        if (_iconsAgain)
        {
            _iconsAgain = false;
            ScheduleWardrobeIcons();
        }
    }

    // Puts the pictures whose files are here on the tiles in view that have none yet.
    private void DrawWardrobePictures()
    {
        foreach (var key in WardrobeTiles.RealizedKeys)
        {
            if (WardrobeTiles.TileFor(key) is Button { Content: StackPanel { Children: [Border box, ..] } } && _wardrobeTiles.TryGetValue(key, out var row)
                && box.Child == null && box.Tag == null)
            {
                ShowWardrobePicture(box, row);
            }
        }
    }

    // The table shows the slot of an item only where every slot is listed.
    private void ShowWardrobeColumns()
    {
        if (WardrobeGrid.Columns.FirstOrDefault(c => c.Header as string == "Slot") is { } column)
            column.IsVisible = _wardrobeAll;
    }
}
