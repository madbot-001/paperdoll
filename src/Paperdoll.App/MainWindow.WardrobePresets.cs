using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Outfits;

namespace Paperdoll.App;

/// <summary>
/// The Presets menu of the Wardrobe: the outfits the user saved (kept in Paperdoll's own settings, never
/// in a character file) and the fork's starting gear, each put on in one click.
/// </summary>
public partial class MainWindow
{
    private Button _presetsButton = null!;
    private Flyout _presetsFlyout = null!;

    // The menu's parts, each filled again when what it shows changes.
    private readonly StackPanel _presetsSave = new() { Spacing = 3 };
    private readonly StackPanel _presetsSaved = new() { Spacing = 2 };
    private readonly StackPanel _presetsOutfits = new() { Spacing = 2 };
    private readonly TextBox _presetsSearch = new() { PlaceholderText = "Search outfits", MinHeight = 20 };

    // The outfit being put on, so another pick of one stops it.
    private CancellationTokenSource? _outfitCancel;

    /// <summary>The Presets button of the Wardrobe's top strip.</summary>
    public Button WardrobePresets => _presetsButton;

    private void SetUpWardrobePresets()
    {
        var root = new StackPanel { Spacing = 6, Width = 340 };
        root.Children.Add(_presetsSave);
        root.Children.Add(Heading("Saved sets"));
        root.Children.Add(_presetsSaved);
        root.Children.Add(Heading("Fork outfits"));
        root.Children.Add(_presetsSearch);
        root.Children.Add(new ScrollViewer
        {
            MaxHeight = 280,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _presetsOutfits,
        });
        _presetsSearch.TextChanged += (_, _) => ShowPresetOutfits();
        _presetsFlyout = new Flyout { Content = root, Placement = PlacementMode.BottomEdgeAlignedRight };
        _presetsFlyout.Opening += (_, _) => ShowPresetsMenu();
        _presetsButton = new Button
        {
            Classes = { "small" },
            Content = "Presets ▾",
            Flyout = _presetsFlyout,
            IsEnabled = false,
        };
        ToolTip.SetTip(_presetsButton, "Put on a saved set or one of the fork's outfits, or save what is worn now");
        WardrobePresetsHost.Children.Add(_presetsButton);
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) };

    // The menu opens on its saved sets and the fork's outfits, with nothing being saved.
    private void ShowPresetsMenu()
    {
        ShowPresetSave();
        ShowSavedSets();
        if (_presetsSearch.Text is { Length: > 0 })
            _presetsSearch.Text = "";
        else
            ShowPresetOutfits();
    }

    // Save current outfit..., or the name asked for, or the question when the name is in use.
    private void ShowPresetSave(string? naming = null, bool overwrite = false)
    {
        _presetsSave.Children.Clear();
        if (naming == null)
        {
            var save = new Button { Classes = { "small" }, Content = "Save current outfit...", HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(save, "Keep what the character wears now under a name, to put on again in any fork");
            save.Click += (_, _) => ShowPresetSave("");
            _presetsSave.Children.Add(save);
            return;
        }
        var name = new TextBox { Text = naming, PlaceholderText = "Name for this outfit", MinHeight = 20, MaxLength = 60 };
        var ok = new Button { Classes = { "small", "primary" }, Content = overwrite ? "Replace" : "Save" };
        var cancel = new Button { Classes = { "small" }, Content = "Cancel" };
        void Confirm()
        {
            var text = name.Text?.Trim() ?? "";
            if (text.Length == 0)
                return;
            // A name in use is asked about before it is replaced.
            if (!overwrite && SavedSetNamed(text) != null)
                ShowPresetSave(text, overwrite: true);
            else
                SaveWardrobeSet(text);
        }
        ok.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => ShowPresetSave();
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Confirm();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ShowPresetSave();
                e.Handled = true;
            }
        };
        if (overwrite)
        {
            _presetsSave.Children.Add(new TextBlock { Text = $"A set named '{naming}' exists. Replace it with what is worn now?", TextWrapping = TextWrapping.Wrap, Classes = { "warning" } });
            name.IsReadOnly = true;
        }
        var line = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(4, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Right);
        line.Children.Add(buttons);
        line.Children.Add(name);
        _presetsSave.Children.Add(line);
        if (!overwrite)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => name.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private SavedWardrobeSet? SavedSetNamed(string name) =>
        _settings.WardrobeSets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase));

    // Keeps the outfit worn now under the name, in the settings: a set of that name is replaced.
    private void SaveWardrobeSet(string name)
    {
        if (_session?.Look == null)
            return;
        var set = _session.CaptureWardrobeSet(name);
        var sets = _settings.WardrobeSets.ToList();
        var at = sets.FindIndex(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (at >= 0)
            sets[at] = set;
        else
            sets.Add(set);
        _settings = _settings with { WardrobeSets = sets };
        SaveSettings();
        ShowPresetSave();
        ShowSavedSets();
        SetStatus($"Saved the outfit as '{name}'.");
    }

    private void RemoveWardrobeSet(SavedWardrobeSet set)
    {
        _settings = _settings with { WardrobeSets = _settings.WardrobeSets.Where(s => s != set).ToList() };
        SaveSettings();
        ShowSavedSets();
        SetStatus($"Removed the saved set '{set.Name}'.");
    }

    private void ShowSavedSets()
    {
        _presetsSaved.Children.Clear();
        if (_settings.WardrobeSets.Count == 0)
        {
            _presetsSaved.Children.Add(new TextBlock { Text = "None yet. Save what is worn to keep it here.", Classes = { "hint" }, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var set in _settings.WardrobeSets)
        {
            var row = new DockPanel { LastChildFill = true };
            var remove = new Button { Classes = { "small" }, Content = "Remove", Margin = new Thickness(4, 0, 0, 0) };
            ToolTip.SetTip(remove, $"Delete the saved set '{set.Name}'");
            var captured = set;
            remove.Click += (_, _) => RemoveWardrobeSet(captured);
            DockPanel.SetDock(remove, Dock.Right);
            var apply = new Button { Classes = { "small" }, Content = set.Name, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(apply, $"Put on '{set.Name}': {set.Slots.Count(s => s.Value != null)} items" + (set.ForkId != null && set.ForkId != _session?.Fork?.Id ? $", saved in fork {set.ForkId}" : ""));
            apply.Click += (_, _) => _ = ApplyOutfit(captured.Name, (round, ct) => _session!.WearSavedSetAsync(captured, round, ct));
            row.Children.Add(remove);
            row.Children.Add(apply);
            _presetsSaved.Children.Add(row);
        }
    }

    private void ShowPresetOutfits()
    {
        _presetsOutfits.Children.Clear();
        if (_session?.Look == null || _session.Content == null)
            return;
        var presets = _session.OutfitPresets();
        var filter = _presetsSearch.Text?.Trim() ?? "";
        bool Matches(WardrobePreset p) => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || p.Id.Contains(filter, StringComparison.OrdinalIgnoreCase);
        var jobs = presets.Jobs.Where(Matches).ToList();
        var other = presets.Other.Where(Matches).ToList();
        if (presets.Count == 0 || jobs.Count + other.Count == 0)
        {
            _presetsOutfits.Children.Add(new TextBlock
            {
                Text = presets.Count == 0 ? "This fork has no outfits to offer." : "No outfit matches.",
                Classes = { "hint" },
            });
            return;
        }
        AddOutfitSection("Jobs", jobs);
        AddOutfitSection("Other outfits", other);
    }

    private void AddOutfitSection(string title, List<WardrobePreset> presets)
    {
        if (presets.Count == 0)
            return;
        _presetsOutfits.Children.Add(new TextBlock { Text = $"{title} ({presets.Count})", Classes = { "hint" }, Margin = new Thickness(0, 4, 0, 0) });
        foreach (var preset in presets)
        {
            var captured = preset;
            var button = new Button { Classes = { "small" }, Content = preset.Name, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(button, string.Join(", ", preset.Slots.Select(s => $"{SlotName(s.Key)}: {_session!.EntityName(s.Value)}")));
            button.Click += (_, _) => _ = ApplyOutfit(captured.Name, (round, ct) => _session!.WearPresetAsync(captured, round, ct));
            _presetsOutfits.Children.Add(button);
        }
    }

    // Puts a whole outfit on, after fetching what it still lacks in one go, and says how it went.
    private async Task ApplyOutfit(string name, Func<int, CancellationToken, Task<OutfitResult>> wear)
    {
        var session = _session;
        if (session?.Look == null)
            return;
        _presetsFlyout.Hide();
        foreach (var slot in WardrobeSlots())
            StopPending(slot);
        _outfitCancel?.Cancel();
        var cancel = _outfitCancel = CancellationTokenSource.CreateLinkedTokenSource(session.DressUpToken);
        var round = session.DressUpCleared;
        // The pictures of the tiles in view must not hold this up.
        CancelWardrobeIcons();
        TurnDressUpOn();
        SetStatus($"Putting on '{name}'...");
        try
        {
            var result = await wear(round, cancel.Token);
            if (!_closed && round == session.DressUpCleared && session == _session)
            {
                SetStatus(result.Result switch
                {
                    WearResult.Worn => $"Applied '{name}'" + (result.Skipped > 0 ? $" ({result.Skipped} {(result.Skipped == 1 ? "item" : "items")} not in this fork)." : "."),
                    WearResult.Stopped => $"Stopped downloading the pictures of '{name}'.",
                    _ => $"'{name}' was not put on.",
                });
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (!_closed && round == session.DressUpCleared && session == _session)
                SetStatus($"Could not put on '{name}': {ex.Message}");
        }
        finally
        {
            if (_outfitCancel == cancel)
                _outfitCancel = null;
            cancel.Dispose();
        }
        if (!_closed && session == _session)
        {
            // The user may be typing on another tab by now, whose page this does not change.
            RefreshAll(keepInspector: _tab != EditorTab.Wardrobe);
            ScheduleWardrobeIcons();
        }
    }

    // The Presets button works while there is a character to dress.
    private void ShowPresetsButton() => _presetsButton.IsEnabled = _session?.Look != null && _session.Content != null;

    private Control WardrobeAllSlotsRow(int changed)
    {
        var row = new DockPanel { LastChildFill = false };
        var note = new TextBlock
        {
            Text = changed > 0 ? $"{changed} changed" : "search every slot",
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (changed > 0)
            note.Classes.Add("warning");
        else
            note.Opacity = 0.6;
        DockPanel.SetDock(note, Dock.Right);
        row.Children.Add(new TextBlock { Text = WardrobeSlotName(AllSlots), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(note);
        row.Background = Brushes.Transparent;
        return row;
    }
}
