using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Paperdoll.App.Controls;

/// <summary>
/// A wrapped grid of tiles, each a button, of which only the ones in view are built, so a long
/// list opens at once. One tile can be chosen; the arrow keys, Home, End and Page keys move
/// between tiles, and Enter or Space clicks the tile that has the focus (Enter double-clicks it
/// where <see cref="ActivateOnEnter"/> is set). Tiles are named by
/// keys: the owner builds what a tile shows from its key.
/// </summary>
public sealed class TileGrid : ScrollViewer
{
    private const double Gap = 3;

    // Looks as a scroll viewer does, bar and all.
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    private readonly TilePanel _panel;
    private string _stamp = "";
    private string? _selected;

    // The one tile Tab stops on; the arrow keys go on from it. Else Tab would walk every tile in view.
    private string? _tabStop;

    public TileGrid()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null) { Source = new Uri("avares://Paperdoll/Styles/Tiles.axaml") });

        _panel = new TilePanel { Owner = this };
        Content = _panel;
        // The tiles in view are the ones built: follow the scroll bar.
        ScrollChanged += (_, _) =>
        {
            _panel.Show(Offset.Y, Viewport.Height);
            ViewChanged?.Invoke();
        };
        // A tile is a button, which takes Enter for a click before the key gets this far.
        AddHandler(KeyDownEvent, OnEnter, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Whether Enter on a tile does what a double-click does, as well as choosing it.</summary>
    public bool ActivateOnEnter { get; set; }

    private void OnEnter(object? sender, KeyEventArgs e)
    {
        if (!ActivateOnEnter || e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || FocusedKey() is not { } key)
            return;
        SelectedKey = key;
        Clicked?.Invoke(key);
        Activated?.Invoke(key);
        e.Handled = true;
    }

    /// <summary>The width every tile is given.</summary>
    public double TileWidth
    {
        get => _panel.TileWidth;
        set { _panel.TileWidth = value; _panel.InvalidateMeasure(); }
    }

    /// <summary>The height every tile is given.</summary>
    public double TileHeight
    {
        get => _panel.TileHeight;
        set { _panel.TileHeight = value; _panel.InvalidateMeasure(); }
    }

    /// <summary>What a tile shows, built when the tile first comes into view.</summary>
    public Func<string, Control>? Build { get; set; }

    /// <summary>The name a screen reader hears for a tile.</summary>
    public Func<string, string>? NameOf { get; set; }

    /// <summary>Whether a tile is one in use, which is drawn with a light edge.</summary>
    public Func<string, bool>? IsInUse { get; set; }

    /// <summary>A tile was clicked, or chosen with Enter or Space.</summary>
    public event Action<string>? Clicked;

    /// <summary>A tile was double-clicked.</summary>
    public event Action<string>? Activated;

    /// <summary>The tiles in view moved: scrolled, resized or replaced. The built tiles follow at the next layout.</summary>
    public event Action? ViewChanged;

    /// <summary>The keys of the tiles built at the moment: those in view and a row below.</summary>
    public IReadOnlyList<string> RealizedKeys => _panel.Children.Select(c => c.DataContext).OfType<string>().ToList();

    /// <summary>The tiles, in order.</summary>
    public IReadOnlyList<string> Keys => _panel.Keys;

    /// <summary>The tile for a key, if it is built (that is, in or near view).</summary>
    public Control? TileFor(string key) => _panel.Realized(_panel.Keys.IndexOf(key));

    /// <summary>How many tiles are built at the moment.</summary>
    public int BuiltCount => _panel.Children.Count;

    /// <summary>The key of the chosen tile.</summary>
    public string? SelectedKey
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            ShowStates();
        }
    }

    /// <summary>
    /// Shows these tiles. The same tiles under the same stamp are left as they are, with the
    /// scroll position and the focus; the stamp changes when what a tile draws does.
    /// </summary>
    public void SetKeys(IEnumerable<string> shown, string stamp = "")
    {
        var keys = shown.ToList();
        if (stamp == _stamp && keys.SequenceEqual(_panel.Keys))
        {
            ShowStates();
            return;
        }
        var focused = FocusedKey();
        _stamp = stamp;
        _panel.Reset(keys, Offset.Y, Viewport.Height);
        ViewChanged?.Invoke();
        // The scroll position stays where it was (the view holds it to the new length); the
        // tile that had the focus gets it back once the new ones are in place.
        if (focused != null && keys.IndexOf(focused) is var at and >= 0)
            Dispatcher.UIThread.Post(() => FocusTile(at), DispatcherPriority.Loaded);
    }

    /// <summary>Draws the tiles in view again for the chosen and in-use states.</summary>
    public void ShowStates()
    {
        // The tile last focused, else the chosen one, else the first in view.
        var shown = _panel.Children.Select(c => c.DataContext as string).ToList();
        var stop = shown.Contains(_tabStop) ? _tabStop : shown.Contains(_selected) ? _selected : shown.FirstOrDefault();
        foreach (var tile in _panel.Children)
        {
            ShowState(tile);
            tile.IsTabStop = tile.DataContext as string == stop;
        }
    }

    private Control MakeTile(string key)
    {
        var tile = new Button
        {
            Classes = { "tile" },
            Width = TileWidth,
            Height = TileHeight,
            Content = Build?.Invoke(key),
            DataContext = key,
        };
        if (NameOf?.Invoke(key) is { } name)
            AutomationProperties.SetName(tile, name);
        tile.Click += (_, _) =>
        {
            SelectedKey = key;
            Clicked?.Invoke(key);
        };
        tile.DoubleTapped += (_, _) => Activated?.Invoke(key);
        tile.GotFocus += (_, _) =>
        {
            if (_tabStop != key)
            {
                _tabStop = key;
                ShowStates();
            }
        };
        ShowState(tile);
        return tile;
    }

    private void ShowState(Control tile)
    {
        if (tile.DataContext is not string key)
            return;
        tile.Classes.Set("chosen", key == _selected);
        tile.Classes.Set("marked", IsInUse?.Invoke(key) == true);
    }

    private string? FocusedKey()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        return focused?.GetSelfAndVisualAncestors().OfType<Button>().Select(c => c.DataContext).OfType<string>().FirstOrDefault();
    }

    /// <summary>Scrolls the tile into view and gives it the focus.</summary>
    public void FocusTile(int index)
    {
        if (index < 0 || index >= _panel.Keys.Count)
            return;
        var (top, bottom) = _panel.RowOf(index);
        var offset = Offset.Y;
        if (top < offset)
            offset = top;
        else if (bottom > offset + Viewport.Height)
            offset = bottom - Viewport.Height;
        if (offset != Offset.Y)
            Offset = new Vector(Offset.X, offset);
        _panel.Show(offset, Viewport.Height);
        _panel.UpdateLayout();
        _panel.Realized(index)?.Focus(NavigationMethod.Directional);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var keys = _panel.Keys;
        if (e.KeyModifiers == KeyModifiers.None && FocusedKey() is { } key && keys.IndexOf(key) is var at and >= 0)
        {
            var columns = _panel.Columns;
            var pageRows = Math.Max(1, (int)(Viewport.Height / (TileHeight + Gap)) - 1);
            int? next = e.Key switch
            {
                Key.Left => at - 1,
                Key.Right => at + 1,
                Key.Up => at - columns,
                Key.Down => at + columns,
                Key.Home => 0,
                Key.End => keys.Count - 1,
                Key.PageUp => Math.Max(0, at - columns * pageRows),
                Key.PageDown => Math.Min(keys.Count - 1, at + columns * pageRows),
                _ => null,
            };
            if (next is { } to)
            {
                // Past an end the focus stays on its tile instead of the view scrolling away from it.
                FocusTile(to < 0 || to >= keys.Count ? at : to);
                e.Handled = true;
                return;
            }
        }
        base.OnKeyDown(e);
    }

    /// <summary>Lays the tiles out in rows, and builds the ones that show.</summary>
    private sealed class TilePanel : Panel
    {
        private readonly SortedDictionary<int, Control> _built = [];
        private double _top, _height;

        public required TileGrid Owner { get; init; }
        public List<string> Keys { get; private set; } = [];
        public double TileWidth { get; set; } = 76;
        public double TileHeight { get; set; } = 84;
        public int Columns { get; private set; } = 1;

        public Control? Realized(int index) => _built.GetValueOrDefault(index);

        // Where the tile's row starts and ends, down the grid.
        public (double Top, double Bottom) RowOf(int index)
        {
            var row = index / Columns;
            return (row * (TileHeight + Gap), Gap + (row + 1) * (TileHeight + Gap));
        }

        public void Reset(List<string> keys, double top, double height)
        {
            Keys = keys;
            _built.Clear();
            Children.Clear();
            _top = top;
            _height = height;
            InvalidateMeasure();
        }

        public void Show(double top, double height)
        {
            if (top == _top && height == _height)
                return;
            _top = top;
            _height = height;
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size available)
        {
            var width = double.IsInfinity(available.Width) ? TileWidth + Gap * 2 : available.Width;
            Columns = Math.Max(1, (int)((width - Gap) / (TileWidth + Gap)));
            var rows = (Keys.Count + Columns - 1) / Columns;
            var rowHeight = TileHeight + Gap;

            // The rows in view, and one more below so a scroll step shows built tiles.
            var viewHeight = _height > 0 ? _height : 600;
            var first = Math.Max(0, (int)((_top - Gap) / rowHeight));
            var last = Math.Min(rows - 1, (int)((_top + viewHeight) / rowHeight) + 1);
            BuildTiles(first * Columns, Math.Min(Keys.Count - 1, (last + 1) * Columns - 1));

            Owner.ShowStates();
            foreach (var tile in Children)
                tile.Measure(new Size(TileWidth, TileHeight));
            return new Size(width, rows * rowHeight + Gap);
        }

        private void BuildTiles(int from, int to)
        {
            foreach (var index in _built.Keys.Where(i => i < from || i > to).ToList())
            {
                Children.Remove(_built[index]);
                _built.Remove(index);
            }
            for (var index = from; index <= to; index++)
            {
                if (_built.ContainsKey(index))
                    continue;
                var tile = Owner.MakeTile(Keys[index]);
                _built[index] = tile;
                // Kept in order, so Tab goes along the rows.
                Children.Insert(_built.Keys.TakeWhile(i => i < index).Count(), tile);
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var (index, tile) in _built)
            {
                var (row, column) = (index / Columns, index % Columns);
                tile.Arrange(new Rect(Gap + column * (TileWidth + Gap), Gap + row * (TileHeight + Gap), TileWidth, TileHeight));
            }
            return finalSize;
        }
    }
}

internal static class ListExtensions
{
    public static int IndexOf(this IReadOnlyList<string> list, string item)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == item)
                return i;
        }
        return -1;
    }
}
