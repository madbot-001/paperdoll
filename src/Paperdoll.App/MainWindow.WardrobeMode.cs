using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Paperdoll.App;

/// <summary>
/// The Wardrobe workspace and the dress-up apart: whether the Wardrobe is open (the window's
/// state, which swaps the character's tabs for the Wardrobe) is not whether the preview and
/// pictures wear what was tried on (the session's DressUpShown, the Wardrobe box in the preview
/// header). Closing the Wardrobe keeps the outfit on, so hair and markings can be edited in it.
/// </summary>
public partial class MainWindow
{
    private bool _wardrobeOpen;

    // The tab that was open when the Wardrobe took the tabs' place, to go back to.
    private EditorTab _tabBeforeWardrobe = EditorTab.Appearance;

    /// <summary>Whether the Wardrobe is open in place of the character's tabs.</summary>
    public bool WardrobeOpen => _wardrobeOpen && _session?.Content != null && _session.DressedJob() != null;

    // Whether the Wardrobe is open; it closes by itself when the preview has no job to dress.
    private bool WardrobeIsOpen()
    {
        if (_wardrobeOpen && _session?.DressedJob() == null)
            _wardrobeOpen = false;
        return _wardrobeOpen;
    }

    /// <summary>Opens the Wardrobe, wearing what was tried on, or closes it and goes back to the tab that was open before.</summary>
    public void ShowWardrobe(bool open)
    {
        if (_session?.Content == null || _session.Look == null || open == WardrobeIsOpen())
            return;
        if (open && _session.DressedJob() == null)
            return;
        CommitTyping();
        _wardrobeOpen = open;
        if (open)
        {
            _tabBeforeWardrobe = _tab;
            // Looking at the picks in the list while the preview does not wear them would mislead.
            _session.DressUpShown = true;
        }
        RefreshAll();
        ShowTab(open ? EditorTab.Wardrobe : _tabBeforeWardrobe);
    }

    // The toolbar's Wardrobe button and the strip's Back to editor.
    private void OnWardrobeMode(object? sender, RoutedEventArgs e) => ShowWardrobe(!WardrobeIsOpen());

    // The Wardrobe box in the preview header: whether the preview and pictures wear the dress-up.
    private void OnWardrobeBoxToggled(object? sender, RoutedEventArgs e)
    {
        if (_session == null || (WardrobeBox.IsChecked == true) == _session.DressUpShown)
            return;
        _session.DressUpShown = WardrobeBox.IsChecked == true;
        if (!_refreshing)
            RefreshAll();
    }

    // The box shows while something is tried on, and is ticked while the preview wears it; with
    // clothes off nothing is worn, so it cannot be changed.
    private void UpdateWardrobeBox()
    {
        var session = _session;
        WardrobeBox.IsVisible = session?.HasDressUp == true;
        WardrobeBox.IsChecked = session?.DressUpShown == true;
        WardrobeBox.IsEnabled = session?.ShowClothes == true;
    }

    // Trying something on wears the dress-up in the preview, if the box was unticked.
    private void TurnDressUpOn()
    {
        if (_session!.DressUpShown)
            return;
        _session.DressUpShown = true;
        UpdateWardrobeBox();
    }

    // Stops the download waiting or running for a slot.
    private void StopPending(string slot)
    {
        if (_pending.Remove(slot, out var running))
            running.Cancel.Cancel();
    }

    private void OnTakeAllOff(object? sender, RoutedEventArgs e)
    {
        var session = _session;
        if (session?.Look == null)
            return;
        foreach (var slot in WardrobeSlots())
        {
            StopPending(slot);
            session.WearNothing(slot);
        }
        TurnDressUpOn();
        RefreshAll();
        SetStatus("Every slot wears nothing.");
    }

    private void OnResetToJob(object? sender, RoutedEventArgs e)
    {
        var session = _session;
        if (session?.Look == null)
            return;
        // Stops the picks still downloading too.
        session.ResetDressUp();
        RefreshAll();
        SetStatus("Every slot shows the job's outfit again.");
    }

    // The right-click menu of a slot in the side list: quick clearing without opening the slot.
    private void AttachWardrobeSlotMenu(Panel row, string slot)
    {
        // A row with no fill is not hit by the mouse where it holds no text.
        row.Background = Brushes.Transparent;
        // The side list is rebuilt after every change, so this is up to date when the menu opens.
        var fromJob = new MenuItem { Header = "Reset to job", IsEnabled = _session?.DressUp.ContainsKey(slot) == true };
        var nothing = new MenuItem { Header = "Wear nothing" };
        fromJob.Click += (_, _) => WearSlot(slot, nothing: false);
        nothing.Click += (_, _) => WearSlot(slot, nothing: true);
        var menu = new ContextMenu { Items = { fromJob, nothing } };
        row.ContextMenu = menu;
    }

    private void WearSlot(string slot, bool nothing)
    {
        var session = _session;
        if (session?.Look == null)
            return;
        StopPending(slot);
        if (nothing)
        {
            session.WearNothing(slot);
            TurnDressUpOn();
        }
        else
        {
            session.WearFromJob(slot);
        }
        RefreshAll();
    }

    // What the page says about the last pick in each slot (downloading, or why it could not be
    // worn), for the dress-up it was picked in. Shown in the strip while that slot is open.
    private string? StripNote(out bool warning)
    {
        var session = _session!;
        warning = true;
        if (_selected.Group is not { } slot)
            return null;
        // Where every slot is listed, the latest word on any of them.
        if (slot == AllSlots)
        {
            var latest = _wardrobeNotes.Where(n => n.Value.Round == session.DressUpCleared).Select(n => n.Value.Text).LastOrDefault();
            if (latest != null)
            {
                warning = !latest.StartsWith("Downloading", StringComparison.Ordinal);
                return latest;
            }
            if (!session.ShowClothes)
            {
                warning = false;
                return "Clothes are hidden in the preview; tick Clothes to see them.";
            }
            return null;
        }
        if (_wardrobeNotes.TryGetValue(slot, out var note) && note.Round == session.DressUpCleared)
        {
            warning = !note.Text.StartsWith("Downloading", StringComparison.Ordinal);
            return note.Text;
        }
        if (session.DressUp.GetValueOrDefault(slot) is { } item && !session.Draws(item, slot))
            return $"No picture of the {session.EntityName(item)} for this body, so nothing is drawn.";
        if (!session.ShowClothes)
        {
            warning = false;
            return "Clothes are hidden in the preview; tick Clothes to see them.";
        }
        return null;
    }

    // The buttons sit at the right of the words when both fit on one line, else on a line of their
    // own under them, so nothing is cut off in a narrow pane.
    private void OnWardrobeStripResized(object? sender, SizeChangedEventArgs e)
    {
        WardrobeStripButtons.Measure(Size.Infinity);
        WardrobeStripText.Measure(Size.Infinity);
        var oneLine = WardrobeStripText.DesiredSize.Width + WardrobeStripButtons.DesiredSize.Width + 40 <= e.NewSize.Width;
        Grid.SetRow(WardrobeStripButtons, oneLine ? 0 : 1);
        Grid.SetColumn(WardrobeStripButtons, oneLine ? 1 : 0);
        Grid.SetColumnSpan(WardrobeStripButtons, oneLine ? 1 : 2);
        WardrobeStripButtons.Margin = oneLine ? new Thickness(8, 0, 0, 0) : new Thickness(0, 3, 0, 0);
        WardrobeStripButtons.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
    }

    // Brings the strip up to date: the count on Reset to job, and the note for the open slot.
    private void ShowWardrobeStrip()
    {
        var session = _session;
        if (session?.Look == null)
            return;
        var count = session.DressUp.Count;
        ResetToJobButton.Content = count > 0 ? $"Reset to job ({count})" : "Reset to job";
        ResetToJobButton.IsEnabled = session.HasDressUp;
        var warning = false;
        var note = _wardrobeOpen ? StripNote(out warning) : null;
        WardrobeStripNote.Text = note ?? "";
        WardrobeStripNote.IsVisible = note != null;
        WardrobeStripNote.Classes.Set("warning", warning);
        WardrobeStripNote.Classes.Set("hint", !warning);
        ToolTip.SetTip(WardrobeStripNote, note);
    }

    // Shows what is happening with a pick, made in dress-up round `round`, in the strip, where it
    // stays until the next pick in the slot or until dress-up is cleared.
    private void ShowWardrobeNote(string slot, string? text, int round)
    {
        if (round != _session!.DressUpCleared)
            return;
        if (text == null)
            _wardrobeNotes.Remove(slot);
        else
            _wardrobeNotes[slot] = (text, round);
        if (_selected.Group == slot || _selected.Group == AllSlots)
            ShowWardrobeStrip();
    }

    private void InspectWardrobeSlot(string? slot)
    {
        InspectorTitle.Text = slot == null ? "Wardrobe" : $"Wardrobe: {WardrobeSlotName(slot)}";
        ShowWardrobeStrip();
        if (slot != null)
            return;
        // The strip lives with the list of items, which a body with no slot does not show.
        AddWide(Text("This body has no slot to try clothing on."));
        var back = new Button { Classes = { "small", "primary" }, Content = "Back to editor", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(4, 4) };
        back.Click += OnWardrobeMode;
        AddWide(back);
    }
}
