using Avalonia.Interactivity;
using Paperdoll.Core.Editing;
using Paperdoll.Core.Outfits;

namespace Paperdoll.App;

/// <summary>Edit &gt; Jump to... (Ctrl+K): quick keyboard jump to tabs, actions, character parts and wardrobe items.</summary>
public partial class MainWindow
{
    private async void OnQuickJump(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        CommitTyping();
        try
        {
            var chosen = await MakeQuickJumpWindow(executeOnClose: false).ShowDialog<QuickJumpItem?>(this);
            chosen?.Execute();
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open Jump to: {ex.Message}");
        }
    }

    /// <summary>Builds the quick-jump dialog for the window's current state.</summary>
    internal QuickJumpWindow MakeQuickJumpWindow(bool executeOnClose = true)
    {
        CommitTyping();
        var items = BuildQuickJumpItems();
        Func<IReadOnlyList<QuickJumpItem>>? wardrobeLoader = _session?.Content != null && _session.Look != null && _session.DressedJob() != null
            ? BuildQuickJumpWardrobeItems
            : null;
        return new QuickJumpWindow(items, wardrobeLoader, executeOnClose ? item => item.Execute() : null);
    }

    internal List<QuickJumpItem> BuildQuickJumpItems()
    {
        var items = new List<QuickJumpItem>();
        var session = _session;
        var hasFork = session?.Content != null && session.Fork != null;
        var hasCharacter = hasFork && session!.Look != null && session.File != null;

        if (hasCharacter)
            AddQuickJumpTabs(items, session!);

        AddQuickJumpActions(items, hasFork, hasCharacter);

        if (!hasCharacter)
            return items;

        AddQuickJumpWardrobeSets(items, session!);
        AddQuickJumpColorPalettes(items);
        AddQuickJumpSpecies(items, session!);
        AddQuickJumpJobs(items, session!);
        AddQuickJumpTraits(items, session!);
        AddQuickJumpMarkings(items, session!);
        return items;
    }

    private void AddQuickJumpTabs(List<QuickJumpItem> items, EditorSession session)
    {
        var visible = EditorTabs.Visible(session, ShowTechnicalDetails, WardrobeIsOpen()).ToList();
        if (WardrobeIsOpen())
        {
            foreach (var tab in EditorTabs.Visible(session, ShowTechnicalDetails, wardrobeOpen: false))
            {
                if (!visible.Contains(tab))
                    visible.Add(tab);
            }
        }
        else if (session.DressedJob() != null && !visible.Contains(EditorTab.Wardrobe))
        {
            var at = visible.IndexOf(EditorTab.Loadout);
            if (at >= 0)
                visible.Insert(at + 1, EditorTab.Wardrobe);
            else
                visible.Add(EditorTab.Wardrobe);
        }

        foreach (var tab in visible)
        {
            var target = tab;
            var subtitle = target == _tab ? "Current tab" : "Switch tab";
            items.Add(new QuickJumpItem(
                EditorTabs.Title(target),
                subtitle,
                QuickJumpKind.Tab,
                () => JumpToTab(target),
                SearchId: target.ToString(),
                MinQueryLength: 0));
        }
    }

    private void AddQuickJumpActions(List<QuickJumpItem> items, bool hasFork, bool hasCharacter)
    {
        if (hasCharacter)
        {
            items.Add(new QuickJumpItem("New character", "File › New Character (Ctrl+N)", QuickJumpKind.Action,
                () => OnNew(null, new RoutedEventArgs())));
        }

        items.Add(new QuickJumpItem("Open...", "File › Open... (Ctrl+O)", QuickJumpKind.Action, () =>
        {
            if (_session?.Content == null)
                SetStatus("Load a fork first before opening a character.");
            else
                OnOpen(null, new RoutedEventArgs());
        }));

        if (hasCharacter)
        {
            items.Add(new QuickJumpItem("Save", "File › Save (Ctrl+S)", QuickJumpKind.Action,
                () => OnSave(null, new RoutedEventArgs())));
            items.Add(new QuickJumpItem("Export...", "File › Export... (Ctrl+E)", QuickJumpKind.Action,
                () => OnExport(null, new RoutedEventArgs())));
            items.Add(new QuickJumpItem("Share Picture...", "File › Share Picture... (Ctrl+P)", QuickJumpKind.Action,
                () => OnShare(null, new RoutedEventArgs())));
        }

        if (hasFork)
        {
            items.Add(new QuickJumpItem("Group Picture...", "File › Group Picture... (Ctrl+Shift+P)", QuickJumpKind.Action,
                () => OnGroupPicture(null, new RoutedEventArgs())));
        }

        items.Add(new QuickJumpItem("Forks...", "Fork › Forks...", QuickJumpKind.Action,
            () => OnForks(null, new RoutedEventArgs())));
        items.Add(new QuickJumpItem("Match a server...", "Fork › Match a Server...", QuickJumpKind.Action,
            () => OnMatchServer(null, new RoutedEventArgs())));

        if (hasCharacter)
        {
            items.Add(new QuickJumpItem("Replace colour...", "Edit › Replace colour...", QuickJumpKind.Action,
                () => OnReplaceColor(null, new RoutedEventArgs())));
            if (_session!.CanUndo)
            {
                var subtitle = _session.UndoLabel is { } label ? $"Edit › Undo {label} (Ctrl+Z)" : "Edit › Undo (Ctrl+Z)";
                items.Add(new QuickJumpItem("Undo", subtitle, QuickJumpKind.Action, () => StepHistory(redo: false)));
            }
            if (_session.CanRedo)
            {
                var subtitle = _session.RedoLabel is { } label ? $"Edit › Redo {label} (Ctrl+Y)" : "Edit › Redo (Ctrl+Y)";
                items.Add(new QuickJumpItem("Redo", subtitle, QuickJumpKind.Action, () => StepHistory(redo: true)));
            }
            items.Add(new QuickJumpItem("Randomise", "File › Randomise (Ctrl+R)", QuickJumpKind.Action,
                () => OnRandom(null, new RoutedEventArgs())));
        }
    }

    private void AddQuickJumpWardrobeSets(List<QuickJumpItem> items, EditorSession session)
    {
        if (session.DressedJob() == null || _settings.WardrobeSets.Count == 0)
            return;
        foreach (var set in _settings.WardrobeSets)
        {
            var captured = set;
            var count = captured.Slots.Count(s => s.Value != null);
            items.Add(new QuickJumpItem(
                captured.Name,
                $"Wardrobe › Saved set ({count} {(count == 1 ? "item" : "items")})",
                QuickJumpKind.WardrobeSet,
                () => JumpToWardrobeSet(captured),
                MinQueryLength: 0));
        }
    }

    private void AddQuickJumpColorPalettes(List<QuickJumpItem> items)
    {
        var palettes = SavedPalettes();
        if (palettes.Count == 0)
            return;
        foreach (var palette in palettes)
        {
            var captured = palette;
            var preview = captured.Colors.Count > 0
                ? string.Join(", ", captured.Colors.Take(4)) + (captured.Colors.Count > 4 ? $" (+{captured.Colors.Count - 4})" : "")
                : "Saved palette";
            items.Add(new QuickJumpItem(
                captured.Name,
                $"Appearance › {preview}",
                QuickJumpKind.ColorPalette,
                () => JumpToColorPalette(captured),
                MinQueryLength: 0));
        }
    }

    private void AddQuickJumpSpecies(List<QuickJumpItem> items, EditorSession session)
    {
        var current = session.Look!.Species;
        foreach (var species in session.Selectable())
        {
            var id = species.Id;
            var name = session.DisplayName(species);
            items.Add(new QuickJumpItem(
                name,
                id == current ? "Appearance › Current species" : "Appearance › Species",
                QuickJumpKind.Species,
                () => JumpToSpecies(id),
                SearchId: id,
                MinQueryLength: 1));
        }
    }

    private void AddQuickJumpJobs(List<QuickJumpItem> items, EditorSession session)
    {
        var outfits = session.Content!.Outfits;
        var strings = session.Content.Strings;
        foreach (var job in outfits.SelectableJobs())
        {
            var id = job.Id;
            var name = strings.Get(job.NameKey);
            var dept = outfits.Departments.FirstOrDefault(d => d.Roles.Contains(id));
            var deptName = dept != null ? strings.Get(dept.NameKey) : "";
            items.Add(new QuickJumpItem(
                name,
                deptName.Length > 0 ? $"Jobs › {deptName}" : "Jobs",
                QuickJumpKind.Job,
                () => JumpToJob(id, name),
                SearchId: id,
                MinQueryLength: 1));
        }
    }

    private void AddQuickJumpTraits(List<QuickJumpItem> items, EditorSession session)
    {
        var catalog = session.Content!.Traits;
        if (catalog.Traits.Count == 0)
            return;
        var strings = session.Content.Strings;
        foreach (var trait in catalog.Traits.Values)
        {
            var id = trait.Id;
            var name = strings.Get(trait.NameKey);
            var categoryId = trait.Category;
            var categoryName = categoryId != null && catalog.Categories.TryGetValue(categoryId, out var cat)
                ? strings.Get(cat.NameKey)
                : "";
            items.Add(new QuickJumpItem(
                name,
                categoryName.Length > 0 ? $"Traits › {categoryName}" : "Traits",
                QuickJumpKind.Trait,
                () => JumpToTrait(id, categoryId, name),
                SearchId: id,
                MinQueryLength: 1));
        }
    }

    private void AddQuickJumpMarkings(List<QuickJumpItem> items, EditorSession session)
    {
        var look = session.Look!;
        var species = session.Content!.Characters.Species[look.Species];
        foreach (var organ in species.Organs.Where(o => o.MarkingGroup != null))
        {
            foreach (var layer in organ.MarkingLayers)
            {
                if (!LayerShown(session, look, organ, layer))
                    continue;
                var organCategory = organ.Category;
                var layerKey = layer;
                var location = SameName(organCategory, layerKey)
                    ? $"Markings › {Words(layerKey)}"
                    : $"Markings › {Words(organCategory)} › {Words(layerKey)}";
                foreach (var marking in session.AvailableMarkings(organ, layerKey))
                {
                    var markingId = marking.Id;
                    var markingName = session.MarkingName(markingId);
                    items.Add(new QuickJumpItem(
                        markingName,
                        location,
                        QuickJumpKind.Marking,
                        () => JumpToMarking(organCategory, layerKey, markingId, markingName),
                        SearchId: markingId,
                        MinQueryLength: 1));
                }
            }
        }
    }

    private IReadOnlyList<QuickJumpItem> BuildQuickJumpWardrobeItems()
    {
        var session = _session;
        if (session?.Content == null || session.Look == null || session.DressedJob() == null)
            return [];

        var wardrobe = session.Content.Wardrobe;
        var technical = ShowTechnicalDetails;
        var props = WardrobePropsBox.IsChecked == true;
        var items = new List<WardrobeItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in WardrobeSlots())
        {
            var real = wardrobe.Visible(slot, false, technical).Count();
            var all = wardrobe.Visible(slot, true, technical).Count();
            var few = !props && real < FewRealItems && all > real;
            foreach (var item in wardrobe.Visible(slot, props || few, technical))
            {
                if (seen.Add(item.Id))
                    items.Add(item);
            }
        }

        var labels = WardrobeNames.Labels(items);
        var results = new List<QuickJumpItem>(items.Count);
        foreach (var item in items)
        {
            var label = labels.GetValueOrDefault(item.Id, item.Name);
            var slotName = WardrobeSlotName(item.Slot);
            var subtitle = string.IsNullOrEmpty(item.Category)
                ? $"Wardrobe › {slotName}"
                : $"Wardrobe › {slotName} › {item.Category}";
            var searchText = label;
            results.Add(new QuickJumpItem(
                label,
                subtitle,
                QuickJumpKind.WardrobeItem,
                () => JumpToWardrobeItem(searchText),
                SearchId: item.Id,
                MinQueryLength: 2));
        }
        return results;
    }

    private void JumpToTab(EditorTab tab)
    {
        if (_session?.Content == null || _session.Look == null)
            return;
        if (tab == EditorTab.Wardrobe)
        {
            if (!WardrobeIsOpen())
                ShowWardrobe(true);
            else
                ShowTab(EditorTab.Wardrobe);
            return;
        }
        if (WardrobeIsOpen() && !EditorTabs.IsUtility(tab))
            ShowWardrobe(false);
        ShowTab(tab);
    }

    private void JumpToSpecies(string speciesId)
    {
        if (_session?.Look == null)
            return;
        if (WardrobeIsOpen())
            ShowWardrobe(false);
        ShowTab(EditorTab.Appearance);
        if (!string.IsNullOrEmpty(SpeciesFilter.Text))
            SpeciesFilter.Text = "";
        if (_speciesRows.Count == 0)
            BuildSpeciesTable();
        ShowSpeciesPicker();
        if (ChooseSpecies(speciesId) && ChosenSpecies() is { } row)
        {
            var wasRefreshing = _refreshing;
            _refreshing = true;
            SpeciesGrid.SelectedItem = row;
            _refreshing = wasRefreshing;
            if (!SpeciesAsGrid)
                SpeciesGrid.ScrollIntoView(row, null);
        }
    }

    private void JumpToJob(string jobId, string jobName)
    {
        if (_session?.Content == null || _session.Look == null)
            return;
        if (WardrobeIsOpen())
            ShowWardrobe(false);
        _session.PreviewJob = jobId;
        _refreshing = true;
        SelectDressedJob();
        _refreshing = false;
        _lastNode[EditorTab.Loadout] = new Node(NodeKind.Outfit);
        RefreshAll();
        ShowTab(EditorTab.Jobs);
        if (!string.IsNullOrEmpty(JobFilter.Text))
            JobFilter.Text = "";
        if (_jobRows.FirstOrDefault(r => r.Id == jobId) is { } row)
        {
            JobGrid.SelectedItem = row;
            JobGrid.ScrollIntoView(row, null);
        }
        SetStatus($"Previewing {jobName} outfit.");
    }

    private void JumpToTrait(string traitId, string? categoryId, string traitName)
    {
        if (_session?.Content == null || _session.Look == null)
            return;
        if (WardrobeIsOpen())
            ShowWardrobe(false);
        if (!_tabsShown.Contains(EditorTab.Traits))
            return;
        if (categoryId != null && _session.Content.Traits.Categories.ContainsKey(categoryId))
        {
            Open(EditorTab.Traits, new Node(NodeKind.TraitCategory, Group: categoryId));
            return;
        }
        Open(EditorTab.Traits, new Node(NodeKind.Traits));
        TraitFilter.Text = traitName;
        if (TraitGrid.ItemsSource is IEnumerable<TraitRow> rows && rows.FirstOrDefault(r => r.Id == traitId) is { } row)
        {
            TraitGrid.SelectedItem = row;
            TraitGrid.ScrollIntoView(row, null);
        }
    }

    private void JumpToMarking(string organCategory, string layer, string markingId, string markingName)
    {
        if (_session?.Content == null || _session.Look == null)
            return;
        if (WardrobeIsOpen())
            ShowWardrobe(false);
        if (!_tabsShown.Contains(EditorTab.Markings))
            return;
        Open(EditorTab.Markings, new Node(NodeKind.Layer, organCategory, layer));
        MarkingFilter.Text = markingName;
        if (MarkingGrid.ItemsSource is IEnumerable<MarkingRow> rows && rows.FirstOrDefault(r => r.Id == markingId) is { } row)
        {
            MarkingGrid.SelectedItem = row;
            if (!MarkingsAsGrid)
                MarkingGrid.ScrollIntoView(row, null);
        }
        var tileKey = $"{organCategory}/{layer}/{markingId}";
        if (_markingTiles.ContainsKey(tileKey) && !_markingsOneSlot)
        {
            _markingChoice = tileKey;
            MarkingTiles.SelectedKey = tileKey;
            UpdateRowActions();
        }
    }

    private void JumpToWardrobeSet(SavedWardrobeSet set)
    {
        if (_session?.Look == null || _session.Content == null || _session.DressedJob() == null)
            return;
        if (!WardrobeIsOpen())
            ShowWardrobe(true);
        else
            ShowTab(EditorTab.Wardrobe);
        _ = ApplyOutfit(set.Name, (round, ct) => _session!.WearSavedSetAsync(set, round, ct));
    }

    private void JumpToColorPalette(SavedColorPalette palette)
    {
        if (_session?.Look == null)
            return;
        if (WardrobeIsOpen())
            ShowWardrobe(false);
        ShowTab(EditorTab.Appearance);
        var colors = palette.Colors.Count > 0 ? string.Join(", ", palette.Colors) : "no colours";
        SetStatus($"Palette '{palette.Name}': {colors} — open Palettes... under any colour slider to pick from it.");
    }

    private void JumpToWardrobeItem(string searchText)
    {
        if (_session?.Content == null || _session.Look == null || _session.DressedJob() == null)
            return;
        if (!WardrobeIsOpen())
            ShowWardrobe(true);
        Open(EditorTab.Wardrobe, new Node(NodeKind.WardrobeSlot, Group: AllSlots));
        WardrobeFilter.Text = searchText;
    }
}
