using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>
/// The markings as a grid of pictures (the default) or as the table. On a layer that takes one
/// marking, a click on a picture puts that marking on, in place of the one there, or takes it
/// off with the None picture.
/// </summary>
public partial class MainWindow
{
    // What a picture stands for: a marking, or None. A layer's pictures do not name the layer.
    private sealed record MarkingTile(string Key, MarkingRow? Row, string Organ, string Layer, bool OneSlot);

    private readonly Dictionary<string, MarkingTile> _markingTiles = [];

    // The picture chosen on a layer that takes several markings, for Add to layer.
    private string? _markingChoice;

    // Whether the layer shown takes one marking: its pictures swap on a click, so there is nothing to add.
    private bool _markingsOneSlot;

    // The marking chosen to add: the table's row, or the picture.
    private MarkingRow? ChosenMarking() =>
        MarkingGrid.IsVisible ? MarkingGrid.SelectedItem as MarkingRow
            : _markingChoice != null && _markingTiles.TryGetValue(_markingChoice, out var tile) ? tile.Row : null;

    // The pictures drawn so far at the look they were drawn for; a different look starts afresh.
    private readonly Dictionary<string, Bitmap?> _tilePictures = [];
    private string _tilePicturesFor = "";

    /// <summary>Whether the markings show as a grid of pictures rather than the table.</summary>
    public bool MarkingsAsGrid => MarkingTiles.IsVisible;

    private void SetUpMarkingTiles()
    {
        MarkingTiles.TileWidth = 80;
        MarkingTiles.TileHeight = 88;
        MarkingTiles.Build = BuildMarkingTile;
        MarkingTiles.NameOf = key => _markingTiles.TryGetValue(key, out var tile) ? tile.Row?.Name ?? "None" : key;
        MarkingTiles.IsInUse = key => _markingTiles.TryGetValue(key, out var tile) && tile.Row is { } row && InUse(row);
        MarkingTiles.Clicked += OnMarkingTileClicked;
        MarkingTiles.Activated += key =>
        {
            // On a layer that takes several, a double click adds, as in the table.
            if (_markingTiles.TryGetValue(key, out var tile) && tile is { Row: { } row, OneSlot: false })
                AddMarkingRow(row);
        };
        SetMarkingsView(grid: true);
    }

    // The choice is kept for the next start.
    private void OnMarkingsView(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var grid = (sender as Button)?.Tag as string != "List";
        SetMarkingsView(grid);
        if (_settings.MarkingsAsList == grid)
        {
            _settings = _settings with { MarkingsAsList = !grid };
            SaveSettings();
        }
    }

    private void SetMarkingsView(bool grid)
    {
        MarkingTiles.IsVisible = grid;
        MarkingGrid.IsVisible = !grid;
        MarkingsGridButton.Classes.Set("on", grid);
        MarkingsListButton.Classes.Set("on", !grid);
        UpdateRowActions();
    }

    // The markings on a layer the character wears, and the one in a one-marking layer.
    private bool InUse(MarkingRow row) => Applied(_session!.Look!, row.OrganCategory, row.LayerKey).Any(e => e.Id == row.Id);

    // Everything that changes how a picture is drawn: the species, sex, skin, the eyes where a marking
    // here follows them, and the colours of the markings on the organs shown.
    private string LookStamp()
    {
        var look = _session!.Look!;
        var shows = new System.Text.StringBuilder().Append(_session.Content!.Commit).Append(look.Species).Append(look.Sex).Append(look.SkinColor.ToHex());
        // The eyes' colour matters only to a marking coloured like the eyes, so nudging it leaves the other pictures be.
        if (_markingRows.Any(r => r.Coloring.StartsWith("Eyes", StringComparison.Ordinal)))
            shows.Append(look.EyeColor.ToHex());
        foreach (var (organ, layers) in look.Markings.Where(kv => _selected.Organ == null || kv.Key == _selected.Organ))
        {
            foreach (var (layer, entries) in layers)
            {
                shows.Append('|').Append(organ).Append('/').Append(layer);
                foreach (var entry in entries)
                    shows.Append(':').AppendJoin(',', entry.Colors.Select(c => c.ToHex()));
            }
        }
        return shows.ToString();
    }

    // The pictures for the table's rows, and the None picture first on a layer that takes one
    // marking and does not need it.
    private void ShowMarkingTiles(List<MarkingRow> rows)
    {
        var session = _session!;
        var species = session.Content!.Characters.Species[session.Look!.Species];
        _markingTiles.Clear();
        var oneLayer = _selected.Layer != null;
        var layerLimit = oneLayer && species.Organs.FirstOrDefault(o => o.Category == _selected.Organ) is { } organ ? session.LimitFor(organ, _selected.Layer!) : null;
        var oneSlot = oneLayer && layerLimit is { Limit: 1 };
        _markingsOneSlot = oneSlot;

        var keys = new List<string>();
        if (oneSlot && layerLimit is { Required: false })
        {
            var none = new MarkingTile($"none/{_selected.Organ}/{_selected.Layer}", null, _selected.Organ!, _selected.Layer!, true);
            _markingTiles[none.Key] = none;
            keys.Add(none.Key);
        }
        foreach (var row in rows)
        {
            var tile = new MarkingTile($"{row.OrganCategory}/{row.LayerKey}/{row.Id}", row, row.OrganCategory, row.LayerKey, oneSlot);
            _markingTiles[tile.Key] = tile;
            keys.Add(tile.Key);
        }

        // A layer's name goes under each picture only where the pictures are of several layers.
        MarkingTiles.TileHeight = oneLayer ? 88 : 100;
        var stamp = LookStamp();
        var old = new List<Bitmap?>();
        if (stamp != _tilePicturesFor)
        {
            old.AddRange(_tilePictures.Values);
            _tilePictures.Clear();
            _tilePicturesFor = stamp;
        }
        MarkingTiles.SetKeys(keys, stamp + "|" + (oneLayer ? "layer" : "many"));
        // The old pictures go once the tiles that showed them have been replaced.
        DisposeLater(old);
        if (_markingChoice != null && !_markingTiles.ContainsKey(_markingChoice))
            _markingChoice = null;
        MarkingTiles.SelectedKey = oneSlot ? OneSlotChoice(keys) : _markingChoice;
        UpdateRowActions();
    }

    // On a layer that takes one marking the picture chosen is the marking worn, or None.
    private string? OneSlotChoice(List<string> keys)
    {
        var worn = Applied(_session!.Look!, _selected.Organ!, _selected.Layer!).FirstOrDefault();
        var key = worn != null ? $"{_selected.Organ}/{_selected.Layer}/{worn.Id}" : $"none/{_selected.Organ}/{_selected.Layer}";
        return keys.Contains(key) ? key : null;
    }

    private Control BuildMarkingTile(string key)
    {
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center };
        var name = new TextBlock { MaxHeight = 28 };
        stack.Children.Add(box);
        stack.Children.Add(name);
        if (!_markingTiles.TryGetValue(key, out var tile))
            return stack;
        if (tile.Row is not { } row)
        {
            box.BorderBrush = new SolidColorBrush(Color.Parse("#4A535E"));
            box.BorderThickness = new Thickness(1);
            name.Text = "None";
            ToolTip.SetTip(stack, "Take the marking off this layer");
            return stack;
        }

        name.Text = row.Name;
        if (_tilePictures.TryGetValue(key, out var picture))
        {
            if (picture != null)
                box.Child = Crisp(new Image { Source = picture, Width = 48, Height = 48 });
        }
        else
            DrawLater(box, () => MarkingPicture(row.OrganCategory, row.LayerKey, row.Id, 48), drawn => _tilePictures[key] = drawn);
        if (!tile.OneSlot && _selected.Layer == null)
            stack.Children.Add(new TextBlock { Text = row.Layer, Classes = { "hint" }, MaxHeight = 14 });
        ToolTip.SetTip(stack, MarkingTip(() => row));
        return stack;
    }

    // The character wearing the marking, drawn when the tip opens.
    private Control MarkingTip(Func<MarkingRow?> row)
    {
        var image = new Image { Width = 96, Height = 96 };
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        var caption = new TextBlock { Classes = { "hint" }, HorizontalAlignment = HorizontalAlignment.Center };
        var tip = new StackPanel { Spacing = 2 };
        tip.Children.Add(image);
        tip.Children.Add(caption);
        tip.AttachedToVisualTree += (_, _) =>
        {
            if (row() is { } marking && _session?.Renderer != null)
            {
                caption.Text = marking.Name;
                if (MarkingPreview(marking) is { } preview)
                    Replace(image, preview);
            }
        };
        // Each showing draws its own picture, so the one shown is let go when the tip closes.
        tip.DetachedFromVisualTree += (_, _) =>
        {
            var shown = image.Source as IDisposable;
            image.Source = null;
            shown?.Dispose();
        };
        return tip;
    }

    private void OnMarkingTileClicked(string key)
    {
        if (!_markingTiles.TryGetValue(key, out var tile) || _session?.Look == null)
            return;
        if (tile.OneSlot)
        {
            PutOnOneSlot(tile);
            return;
        }
        // Where there are several to choose from, a click chooses and Add to layer (or a double click) adds.
        _markingChoice = key;
        UpdateRowActions();
    }

    // A click on a layer that takes one marking: that marking on, or none.
    private void PutOnOneSlot(MarkingTile tile)
    {
        var session = _session!;
        var look = session.Look!;
        var organ = session.Content!.Characters.Species[look.Species].Organs.First(o => o.Category == tile.Organ);

        if (tile.Row is { } row)
        {
            // The marking already there: its page opens, for its colours.
            if (Applied(look, tile.Organ, tile.Layer).FindIndex(e => e.Id == row.Id) is var at and >= 0)
                Select(new Node(NodeKind.Marking, tile.Organ, tile.Layer, at));
            else
                AddMarkingRow(row);
            return;
        }

        // None: take off the marking counted against the limit, on this layer or (where the layers share it) another.
        var layer = Applied(look, tile.Organ, tile.Layer).Count > 0 ? tile.Layer
            : session.SharesLimit(organ) ? organ.MarkingLayers.FirstOrDefault(l => Applied(look, tile.Organ, l).Count > 0) : null;
        if (layer == null)
            return;
        var name = session.MarkingName(Applied(look, tile.Organ, layer)[0].Id);
        _selected = new Node(NodeKind.Layer, tile.Organ, tile.Layer);
        Apply(s => s.RemoveMarking(tile.Organ, layer, 0));
        SetStatus($"Took {name} off {LayerPath(tile.Organ, tile.Layer)}.");
    }

    // A fresh arrangement of Markings gives the table most of the height; one the user has resized stays as left.
    private void ArrangeMarkingsSplit(Control? table)
    {
        if (_tab != EditorTab.Markings || table != MarkingsPanel || !TableSplitter.IsVisible || _splits.ContainsKey((_tab, table)))
            return;
        PageArea.RowDefinitions[0].Height = new GridLength(2, GridUnitType.Star);
        PageArea.RowDefinitions[2].Height = new GridLength(3, GridUnitType.Star);
    }
}
