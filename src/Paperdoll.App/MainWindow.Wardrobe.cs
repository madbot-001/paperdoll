using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using Paperdoll.Core.Outfits;

namespace Paperdoll.App;

/// <summary>
/// The Wardrobe tab: any of the fork's clothing tried on in the preview, slot by slot. It changes
/// the preview and pictures only, never the character.
/// </summary>
public partial class MainWindow
{
    /// <summary>The side list's row that searches every slot at once; it stands for no slot in the session.</summary>
    internal const string AllSlots = "*";

    // A slot with fewer real clothing items than this lists its props too: it holds almost
    // nothing else (the ID and suit storage slots, and mostly belts and bags).
    private const int FewRealItems = 10;

    // Every choice the open slot (or All slots) offers, before the search and the category narrow them.
    private List<WardrobeRow> _wardrobeRows = [];

    // How many props and novelty items the open slot (or every slot) holds that are not listed, and
    // whether a slot lists its props only because it has so few real items.
    private int _wardrobePropsHidden;
    private bool _wardrobePropsForced;

    // Whether the list shows every slot's items (the All slots row), which then each carry their slot.
    private bool _wardrobeAll;

    // The rows the table shows now: those of the slot that pass the search.
    private System.Collections.ObjectModel.ObservableCollection<WardrobeRow> _wardrobeShown = [];

    // Downloads under way, by slot: the item, the dress-up it was picked in (see
    // EditorSession.DressUpCleared), and what stops it. A new pick stops only its own slot's.
    private readonly Dictionary<string, (string Entity, int Round, CancellationTokenSource Cancel)> _pending = [];

    // What the page says about the last pick in each slot (downloading, or why it could not be
    // worn), for the dress-up it was picked in.
    private readonly Dictionary<string, (string Text, int Round)> _wardrobeNotes = [];

    // The pause after a pick before its download starts, so arrowing down the list does not
    // download every row passed. Items already here are put on at once.
    private Func<CancellationToken, Task> _downloadPause = ct => Task.Delay(300, ct);

    // The row the table itself selected when it was filled, which the grid selects again later:
    // not a pick. Null once the user picks.
    private WardrobeRow? _wardrobeSelectedByTable;

    // The item being downloaded for a slot, in the current dress-up.
    private string? PendingIn(string slot) =>
        _pending.TryGetValue(slot, out var pending) && pending.Round == _session!.DressUpCleared ? pending.Entity : null;

    // The slots dress-up offers, in the order the inventory shows them.
    private List<string> WardrobeSlots() => _session!.WardrobeSlots().OrderBy(SlotOrder).ToList();

    internal static string SlotLabel(string slot) => WardrobeSlotName(slot);

    // The two pockets share a name in the spawn list; here each has a row.
    private static string WardrobeSlotName(string slot) => slot switch
    {
        AllSlots => "All slots",
        "pocket1" => "Pocket 1",
        "pocket2" => "Pocket 2",
        _ => SlotName(slot),
    };

    // The side list's row for a slot: the job's item at the right, muted, or the item tried on, in amber.
    private Control WardrobeSideRow(string slot)
    {
        var session = _session!;
        if (slot == AllSlots)
            return WardrobeAllSlotsRow(session.DressUp.Count);
        var overridden = session.DressUp.TryGetValue(slot, out var item);
        var text = overridden ? (item == null ? "nothing" : session.EntityName(item))
            : session.JobOutfit().GetValueOrDefault(slot) is { } job ? session.EntityName(job) : "nothing";
        var row = new DockPanel { LastChildFill = false };
        var worn = new TextBlock
        {
            Text = text,
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        if (overridden)
            worn.Classes.Add("warning");
        else
            worn.Opacity = 0.6;
        DockPanel.SetDock(worn, Dock.Right);
        row.Children.Add(new TextBlock { Text = WardrobeSlotName(slot), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(worn);
        AttachWardrobeSlotMenu(row, slot);
        return row;
    }

    // The toolbar button says how many slots wear something other than the job's outfit.
    private void ShowWardrobeCount()
    {
        var count = _session?.DressUp.Count ?? 0;
        WardrobeButton.Content = count > 0 ? $"Wardrobe ({count})" : "Wardrobe";
        WardrobeButton.Classes.Set("overridden", count > 0);
    }

    private void BuildWardrobeTable()
    {
        // What was being fetched for the last list is not needed for this one.
        CancelWardrobeIcons();
        var session = _session!;
        RetireWardrobePictures();
        if (_selected is not { Kind: NodeKind.WardrobeSlot, Group: { } slot })
        {
            _wardrobeRows = [];
            _wardrobePropsHidden = 0;
            _wardrobePropsForced = false;
            FilterWardrobe();
            return;
        }
        var wardrobe = session.Content!.Wardrobe;
        var technical = ShowTechnicalDetails;
        var props = WardrobePropsBox.IsChecked == true;
        _wardrobeAll = slot == AllSlots;
        var slots = _wardrobeAll ? WardrobeSlots() : [slot];

        // Real clothing, with props where asked for or where the slot has next to no clothing, and
        // hidden items with Technical details.
        var items = new List<WardrobeItem>();
        _wardrobePropsHidden = 0;
        _wardrobePropsForced = false;
        foreach (var one in slots)
        {
            var real = wardrobe.Visible(one, false, technical).Count();
            var all = wardrobe.Visible(one, true, technical).Count();
            var few = !props && real < FewRealItems && all > real;
            var shown = wardrobe.Visible(one, props || few, technical).ToList();
            _wardrobePropsForced |= few;
            _wardrobePropsHidden += all - shown.Count;
            items.AddRange(shown);
        }
        FillWardrobeCategories(slot, props || _wardrobePropsForced, technical);
        var labels = WardrobeNames.Labels(items);
        var worn = _wardrobeAll ? session.WornOutfit() : null;
        var ordered = items
            .Select(i => (Item: i, Label: labels.GetValueOrDefault(i.Id, i.Name)))
            .OrderBy(i => _wardrobeAll ? SlotOrder(i.Item.Slot) : 0)
            .ThenBy(i => i.Label, StringComparer.CurrentCulture)
            .ThenBy(i => i.Item.Id, StringComparer.Ordinal);

        var rows = new List<WardrobeRow>();
        if (!_wardrobeAll)
        {
            var job = session.JobOutfit().GetValueOrDefault(slot);
            // Null for the job's item, "" for nothing, else the item tried on.
            var choice = session.DressUp.TryGetValue(slot, out var chosen) ? chosen ?? "" : null;
            rows.Add(new(choice == null ? "Yes" : "", job == null ? "From the job (nothing)" : $"From the job ({session.EntityName(job)})", "", null, true, slot, Shows: job));
            rows.Add(new(choice == "" ? "Yes" : "", "Nothing", "", null, false, slot));
            rows.AddRange(ordered.Select(i => ItemRow(i.Item, i.Label, choice == i.Item.Id)));
        }
        else
        {
            rows.AddRange(ordered.Select(i => ItemRow(i.Item, i.Label, worn!.GetValueOrDefault(i.Item.Slot) == i.Item.Id)));
        }
        _wardrobeRows = rows;
        FilterWardrobe();
    }

    private static WardrobeRow ItemRow(WardrobeItem item, string label, bool worn) =>
        new(worn ? "Yes" : "", label, item.Id, item.Id, false, item.Slot, item.Category, item.Description, Shows: item.Id);

    private string _wardrobeCategory = "";

    // The Category box lists the categories among the slot's listed items, and shows only where there is
    // a choice to make: not for All slots, nor for a slot of one kind of item.
    private void FillWardrobeCategories(string slot, bool props, bool technical)
    {
        var categories = slot == AllSlots ? [] : _session!.Content!.Wardrobe.Categories(slot, props, technical);
        var box = WardrobeCategory;
        var wasRefreshing = _refreshing;
        _refreshing = true;
        var names = new List<string> { "All" };
        names.AddRange(categories);
        if (!names.SequenceEqual(box.Items.OfType<string>()))
            box.ItemsSource = names;
        if (!categories.Contains(_wardrobeCategory))
            _wardrobeCategory = "";
        box.SelectedItem = _wardrobeCategory.Length == 0 ? "All" : _wardrobeCategory;
        box.IsVisible = categories.Count > 1;
        _refreshing = wasRefreshing;
    }

    private void OnWardrobeCategoryChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _session?.Look == null)
            return;
        _wardrobeCategory = WardrobeCategory.SelectedItem is string and not "All" ? (string)WardrobeCategory.SelectedItem : "";
        CancelWardrobeIcons();
        FilterWardrobe();
    }

    // Ticking Show props & novelty lists more (or fewer) items.
    private void OnWardrobePropsToggled(object? sender, RoutedEventArgs e)
    {
        if (_session?.Look == null || _refreshing)
            return;
        BuildWardrobeTable();
    }

    // The job's item and nothing stay at the top whatever the search.
    private void FilterWardrobe()
    {
        var filter = WardrobeFilter.Text?.Trim() ?? "";
        var category = _wardrobeAll || _wardrobeCategory.Length == 0 ? null : _wardrobeCategory;
        var rows = _wardrobeRows.Where(r => r.Entity == null && !_wardrobeAll
            || (category == null || r.Category == category) && (filter.Length == 0
                || r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || r.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || _wardrobeAll && WardrobeSlotName(r.Slot).Contains(filter, StringComparison.CurrentCultureIgnoreCase))).ToList();
        var items = _wardrobeRows.Count(r => r.Entity != null);
        var found = rows.Count(r => r.Entity != null);
        var count = filter.Length == 0 && category == null ? $"{items} {(items == 1 ? "item" : "items")}" : $"{found} of {items} items";
        if (_wardrobePropsHidden > 0)
            count += $", {_wardrobePropsHidden} props hidden";
        else if (_wardrobePropsForced)
            count += ", props shown as few clothes fit here";
        WardrobeCount.Text = count;
        var wasRefreshing = _refreshing;
        _refreshing = true;
        // The same items as before (a pick only moved the "Yes"): change those rows in place, so
        // the list stays where it was scrolled to. A new list starts at its top.
        var sameItems = _wardrobeShown.Count == rows.Count && ReferenceEquals(WardrobeGrid.ItemsSource, _wardrobeShown)
            && _wardrobeShown.Zip(rows).All(p => p.First.Entity == p.Second.Entity && p.First.FromJob == p.Second.FromJob && p.First.Slot == p.Second.Slot);
        if (sameItems)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (_wardrobeShown[i] != rows[i])
                    _wardrobeShown[i] = rows[i];
            }
        }
        else
        {
            _wardrobeShown = new(rows);
            WardrobeGrid.ItemsSource = _wardrobeShown;
        }
        // The item being downloaded (none when the search hides it), else the one worn.
        var pending = !_wardrobeAll && _selected.Group is { } slot ? PendingIn(slot) : null;
        var worn = _wardrobeAll ? null : pending != null ? rows.FirstOrDefault(r => r.Entity == pending) : rows.FirstOrDefault(r => r.Worn == "Yes");
        WardrobeGrid.SelectedItem = _wardrobeSelectedByTable = worn;
        if (worn != null && !sameItems)
            WardrobeGrid.ScrollIntoView(worn, null);
        ShowWardrobeColumns();
        _refreshing = wasRefreshing;
        ShowWardrobeTiles(rows, worn, filter, category);
    }

    // The pointer chose the row in the table, not the arrow keys: no pause before its download.
    private bool _wardrobePointerPick;

    // Picking a row puts it on: at once when its pictures are here, else after a short pause (while
    // arrowing down the list) and a download.
    private async void OnWardrobePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _loading || _session?.Look == null || WardrobeGrid.SelectedItem is not WardrobeRow row
            || _selected is not { Kind: NodeKind.WardrobeSlot })
            return;
        // Filling or filtering the table picks nothing.
        if (row == _wardrobeSelectedByTable)
            return;
        _wardrobeSelectedByTable = null;
        var pause = !_wardrobePointerPick;
        _wardrobePointerPick = false;
        await PickWardrobeRow(row, pause);
    }

    // Puts a choice on in its slot: the job's item, nothing, or an item (in All slots, each item's own slot).
    // With `pause` a download waits a moment first, so arrowing down a list does not download every row passed.
    private async Task PickWardrobeRow(WardrobeRow row, bool pause)
    {
        var slot = row.Slot;
        var session = _session!;
        var round = session.DressUpCleared;
        if (row.Entity != null && row.Entity == PendingIn(slot))
            return;
        if (row.Worn == "Yes")
        {
            // Picking what the slot wears while another item downloads keeps what it wears.
            if (!_pending.Remove(slot, out var running))
                return;
            running.Cancel.Cancel();
            ShowWardrobeNote(slot, null, round);
            RefreshAll();
            return;
        }
        if (_pending.Remove(slot, out var earlier))
            earlier.Cancel.Cancel();
        ShowWardrobeNote(slot, null, round);
        // Trying something on puts the dress-up on in the preview, if it was taken off.
        TurnDressUpOn();
        if (row.Entity == null)
        {
            if (row.FromJob)
                session.WearFromJob(slot);
            else
                session.WearNothing(slot);
            RefreshAll();
            return;
        }

        // The pick belongs to this dress-up: clearing it (another character or fork) stops the pick.
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(session.DressUpToken);
        try
        {
            if (session.MissingSprites(row.Entity).Count > 0)
            {
                // The pictures of the tiles in view must not hold up this download.
                CancelWardrobeIcons();
                _pending[slot] = (row.Entity, round, cancel);
                ShowWardrobeNote(slot, $"Downloading the pictures of the {row.Name}...", round);
                if (pause)
                    await _downloadPause(cancel.Token);
            }
            var result = await session.WearAsync(slot, row.Entity, round, cancel.Token);
            if (!_closed)
            {
                ShowWardrobeNote(slot, null, round);
                // Stopped by a fork load, update, removal or clean-up: not a failure.
                if (result == Core.Editing.WearResult.Stopped && round == session.DressUpCleared)
                    SetStatus($"Stopped downloading the pictures of the {row.Name}.");
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (!_closed && session == _session)
            {
                ShowWardrobeNote(slot, $"The pictures of the {row.Name} could not be downloaded, so the slot is as it was. {ex.Message}", round);
                if (round == session.DressUpCleared)
                    SetStatus($"Could not download the pictures of the {row.Name}: {ex.Message}");
            }
        }
        finally
        {
            if (_pending.TryGetValue(slot, out var mine) && mine.Cancel == cancel)
                _pending.Remove(slot);
            cancel.Dispose();
        }
        if (!_closed && session == _session)
        {
            // The user may be typing on another tab by now, whose page this does not change.
            RefreshAll(keepInspector: _tab != EditorTab.Wardrobe);
            ScheduleWardrobeIcons();
        }
    }
}

/// <summary>A choice for a slot in the Wardrobe tab: the job's item, nothing, or an item (<see cref="Entity"/>).</summary>
/// <param name="Slot">The slot the choice is for (an item's own slot, which All slots lists it under).</param>
/// <param name="Shows">The item whose picture the choice's tile draws (for the job's choice, the job's item).</param>
public sealed record WardrobeRow(string Worn, string Name, string Id, string? Entity, bool FromJob, string Slot = "", string Category = "",
    string? Description = null, string? Shows = null)
{
    /// <summary>The slot's name, for the table's Slot column and the tiles of All slots.</summary>
    public string SlotText => Entity == null ? "" : MainWindow.SlotLabel(Slot);
}
