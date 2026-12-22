using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Paperdoll.Core.Characters;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.App;

public partial class MainWindow
{
    private List<SpeciesRow> _speciesRows = [];
    private List<MarkingRow> _markingRows = [];
    private List<JobRow> _jobRows = [];

    private void SetUpTables()
    {
        SpeciesFilter.TextChanged += (_, _) => FilterSpecies();
        MarkingFilter.TextChanged += (_, _) => FilterMarkings();
        JobFilter.TextChanged += (_, _) => FilterJobs();
        TraitFilter.TextChanged += (_, _) => FilterTraits();
        WardrobeFilter.TextChanged += (_, _) =>
        {
            // A new search is a new view: the pictures fetched for the old one are not wanted.
            CancelWardrobeIcons();
            FilterWardrobe();
        };
        // The buttons that act on the chosen row do nothing without one.
        SpeciesGrid.SelectionChanged += (_, _) => UpdateRowActions();
        MarkingGrid.SelectionChanged += (_, _) => UpdateRowActions();
        JobGrid.SelectionChanged += (_, _) => UpdateRowActions();
        SetUpJobColumns();
        TraitGrid.SelectionChanged += (_, _) => UpdateRowActions();
        UpdateRowActions();
        SetUpMarkingTiles();
        SetUpWardrobeTiles();
        SetUpWardrobePresets();
        SetUpSpeciesTiles();

        // These hints are cut with an ellipsis when the bar is narrow; their tip says all of it.
        foreach (var hint in new[] { MarkingScope, TraitTotals, WardrobeCount })
        {
            var block = hint;
            block.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.TextProperty)
                    ToolTip.SetTip(block, string.IsNullOrEmpty(block.Text) ? null : block.Text);
            };
        }
        // The id of each item, on hovering its row.
        WardrobeGrid.LoadingRow += (_, e) => ToolTip.SetTip(e.Row, (e.Row.DataContext as WardrobeRow)?.Id is { Length: > 0 } id ? id : null);

        // Hovering a marking shows the character wearing it, drawn when the tip opens.
        MarkingGrid.LoadingRow += (_, e) =>
        {
            var row = e.Row;
            ToolTip.SetTip(row, MarkingTip(() => row.DataContext as MarkingRow));
        };
    }

    private void UpdateRowActions()
    {
        ShowSpeciesChoice();
        AddMarkingButton.IsEnabled = ChosenMarking() != null;
        ShowAddButtons();
        PickTraitButton.IsEnabled = TraitGrid.SelectedItem != null;
        foreach (var button in JobActions.Children.OfType<Button>())
            button.IsEnabled = JobGrid.SelectedItem != null;
    }

    // With pictures on a one-marking layer a click swaps, so the buttons that add have no use.
    private void ShowAddButtons()
    {
        var hidden = MarkingsAsGrid && _markingsOneSlot;
        AddMarkingButton.IsVisible = !hidden;
        if (_addToLayer != null)
            _addToLayer.IsVisible = !hidden;
    }

    // Pixel art scaled up stays square-edged, as in the preview.
    private static Image Crisp(Image image)
    {
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        return image;
    }

    private Avalonia.Media.Imaging.Bitmap? MarkingPreview(MarkingRow row)
    {
        try
        {
            using var sprite = _session!.RenderWithMarking(row.OrganCategory, row.LayerKey, row.Id);
            using var canvas = Preview.FloorCanvas.Compose(96, 96, 3, sprite, _session.SpriteScale());
            return Preview.FloorCanvas.ToAvalonia(canvas);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private List<TraitRow> _traitRows = [];

    private void BuildTraitTable()
    {
        var session = _session!;
        var strings = session.Content!.Strings;
        var catalog = session.Content.Traits;
        var picked = session.SelectedTraits();
        var context = session.TraitContext();
        var rules = session.Fork!.TraitRules;
        _traitRows = catalog.Traits.Values.Select(t =>
        {
            var isPicked = picked.Contains(t.Id);
            var status = catalog.Evaluate(t, context);
            var text = isPicked ? "" : catalog.WhyNot(t, context, rules)
                ?? (status.Availability == Core.Traits.TraitAvailability.Depends ? char.ToUpperInvariant(status.Reason![0]) + status.Reason[1..] + "." : "");
            var category = t.Category != null && catalog.Categories.TryGetValue(t.Category, out var c) ? strings.Get(c.NameKey) : "";
            return new TraitRow(t.Id, strings.Get(t.NameKey), category, t.Cost, isPicked ? "Yes" : "", text, t.Source);
        })
        .OrderBy(r => r.Picked == "Yes" ? 0 : 1).ThenBy(r => r.Category, StringComparer.CurrentCulture).ThenBy(r => r.Name, StringComparer.CurrentCulture)
        .ToList();

        var used = picked.Where(catalog.Traits.ContainsKey).Select(id => catalog.Traits[id]).ToList();
        TraitTotals.Text = $"{used.Count} picked" + (rules.MaxCount is { } maxCount ? $" of {maxCount}" : "")
            + (rules.MaxPoints is { } maxPoints ? $", {used.Sum(t => t.Cost)} of {maxPoints} points" : "");
        FilterTraits();
    }

    private void FilterTraits()
    {
        var filter = TraitFilter.Text?.Trim() ?? "";
        var selected = (TraitGrid.SelectedItem as TraitRow)?.Id;
        var rows = _traitRows.Where(r => filter.Length == 0
            || r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Category.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        TraitGrid.ItemsSource = rows;
        TraitGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
    }

    private void OnToggleTrait(object? sender, RoutedEventArgs e) => ToggleSelectedTrait();

    private void OnTraitDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TableRows.Tapped(e) is TraitRow)
            ToggleSelectedTrait();
    }

    private void ToggleSelectedTrait()
    {
        if (TraitGrid.SelectedItem is TraitRow row)
            Apply(s => s.ToggleTrait(row.Id));
    }

    private void BuildJobTable()
    {
        var session = _session!;
        var outfits = session.Content!.Outfits;
        _jobRows = outfits.SelectableJobs().Select(job =>
        {
            var department = outfits.Departments.FirstOrDefault(d => d.Roles.Contains(job.Id));
            var groups = outfits.RoleLoadouts.TryGetValue(Core.Outfits.OutfitCatalog.RoleFor(job.Id), out var g) ? g.Count : 0;
            return new JobRow(job.Id, session.Content.Strings.Get(job.NameKey),
                department != null ? session.Content.Strings.Get(department.NameKey) : "", session.JobPriority(job.Id), groups);
        })
        .OrderBy(r => r.Priority switch { "High" => 0, "Medium" => 1, "Low" => 2, _ => 3 })
        .ThenBy(r => r.Department, StringComparer.CurrentCulture)
        .ThenBy(r => r.Name, StringComparer.CurrentCulture)
        .ToList();
        FilterJobs();
    }

    private void FilterJobs()
    {
        var filter = JobFilter.Text?.Trim() ?? "";
        var selected = (JobGrid.SelectedItem as JobRow)?.Id;
        var rows = _jobRows.Where(r => filter.Length == 0
            || r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Department.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        JobGrid.ItemsSource = rows;
        JobGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
    }

    private void OnSetPriority(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string priority } && JobGrid.SelectedItem is JobRow row)
        {
            Apply(s => s.SetJobPriority(row.Id, priority));
            SetStatus($"{row.Name}: {priority}.");
        }
    }

    private void OnPreviewJob(object? sender, RoutedEventArgs e) => PreviewSelectedJob();

    private void OnJobDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TableRows.Tapped(e) is JobRow)
            PreviewSelectedJob();
    }

    private void PreviewSelectedJob()
    {
        if (JobGrid.SelectedItem is not JobRow row || _session == null)
            return;
        _session.PreviewJob = row.Id;
        _refreshing = true;
        SelectDressedJob();
        _refreshing = false;
        // The user stays on Jobs; Loadout opens on this job's outfit.
        _lastNode[EditorTab.Loadout] = new Node(NodeKind.Outfit);
        RefreshAll();
    }

    // Tabs whose table is out of date. Only the tab on show is filled after an edit; the others
    // when they are next shown, as laying out a big table takes long.
    private readonly HashSet<EditorTab> _staleTabs = [];

    private void RefreshTables()
    {
        ShowMessageCount();
        // Marked like an unsaved file: the preview is not what the game would show.
        if (_tabButtons.TryGetValue(EditorTab.Wardrobe, out var wardrobe))
            wardrobe.Content = _session!.HasDressUp ? "Wardrobe *" : "Wardrobe";
        ShowWardrobeCount();
        UpdateWardrobeBox();
        ShowPresetsButton();
        // The species table shows the fork's species, which no edit changes.
        foreach (var tab in Enum.GetValues<EditorTab>().Where(t => t != EditorTab.Appearance))
            _staleTabs.Add(tab);
        RefreshShownTab();
    }

    // The character's messages, and why the floor could not be shown.
    private void ShowMessageCount()
    {
        var count = _session!.LastFixes.Count + RoomProblems().Count;
        if (_tabButtons.TryGetValue(EditorTab.Messages, out var messages))
        {
            messages.Content = count == 0 ? "Messages" : $"Messages ({count})";
            // Fork-switch changes and room problems stand out without a pop-up.
            messages.Classes.Set("alert", count > 0);
        }
    }

    // The marking and wardrobe tables also follow the part picked in the side list.
    private void RefreshMarkingTableSoon()
    {
        _staleTabs.Add(EditorTab.Markings);
        _staleTabs.Add(EditorTab.Wardrobe);
        RefreshShownTab();
    }

    private void RefreshShownTab()
    {
        if (_session?.Look == null)
            return;
        var tab = _tab;
        // Only the species row highlighted follows the character, when its species changed: a
        // row the user picked stays picked through other edits.
        if (tab == EditorTab.Appearance && !_staleTabs.Contains(tab) && _session.Look.Species != _highlightedSpecies)
            SelectCurrentSpecies();
        if (!_staleTabs.Remove(tab))
            return;
        var session = _session;
        switch (tab)
        {
            case EditorTab.Appearance:
                BuildSpeciesTable();
                break;
            case EditorTab.Markings:
                RefreshMarkingTable();
                break;
            case EditorTab.Jobs:
                BuildJobTable();
                break;
            case EditorTab.Loadout:
                BuildGearTable();
                break;
            case EditorTab.Traits:
                BuildTraitTable();
                break;
            case EditorTab.Wardrobe:
                BuildWardrobeTable();
                break;
            case EditorTab.Credits:
                CreditsGrid.ItemsSource = session.Credits().Concat(RoomCredits()).Select(c => new CreditRow(c)).ToList();
                break;
            case EditorTab.Messages:
                var fixes = session.LastFixes;
                List<string> lines = fixes.Count == 0
                    ? ["The character passes the game's checks as it is."]
                    : fixes.Select(f => $"{f.Field}: {f.Message}").ToList();
                lines.AddRange(RoomProblems());
                MessagesList.ItemsSource = lines;
                break;
            case EditorTab.Source:
                SourceText.Text = session.File!.ToYaml();
                break;
        }
    }

    private void BuildSpeciesTable()
    {
        var session = _session!;
        _speciesRows = session.Selectable().Select(s => new SpeciesRow(
            s.Id,
            session.DisplayName(s),
            string.Join(", ", s.Sexes),
            $"{s.MinAge} to {s.MaxAge}",
            s.SkinColoration ?? "",
            s.Organs.Sum(o => o.MarkingLayers.Count),
            session.Fork!.SizeRule switch
            {
                Core.Forks.SizeRule.SpeciesScaleTimesHeight => $"{s.BaseScale.Y:0.##}x",
                // Goob: the height range, in centimetres.
                Core.Forks.SizeRule.HeightAndWidth => $"{Core.Profiles.CharacterSize.Centimetres(s, s.MinHeight, 1).Height}–{Core.Profiles.CharacterSize.Centimetres(s, s.MaxHeight, 1).Height} cm",
                _ => "1x",
            },
            session.SourceOf("species", s.Id) ?? "")
        {
            // The list shows the portraits the grid draws, so each species is drawn once.
            PortraitSource = new(() => SpeciesPortrait(s.Id)),
        }).ToList();
        FilterSpecies();
    }

    private void FilterSpecies()
    {
        var filter = SpeciesFilter.Text?.Trim() ?? "";
        var rows = _speciesRows.Where(r => filter.Length == 0
            || r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        var wasRefreshing = _refreshing;
        _refreshing = true;
        SpeciesGrid.ItemsSource = rows;
        ShowSpeciesTiles(rows);
        _refreshing = wasRefreshing;
        SelectCurrentSpecies();
    }

    // The character's species when its row was last highlighted.
    private string? _highlightedSpecies;

    private void SelectCurrentSpecies()
    {
        if (SpeciesGrid.ItemsSource is not IEnumerable<SpeciesRow> rows)
            return;
        var wasRefreshing = _refreshing;
        _refreshing = true;
        _highlightedSpecies = _session?.Look?.Species;
        SpeciesGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == _highlightedSpecies);
        _refreshing = wasRefreshing;
        _speciesChoice = _highlightedSpecies;
        ShowSpeciesChoice();
    }

    private void OnUseSpecies(object? sender, RoutedEventArgs e) => UseSelectedSpecies();

    private void OnSpeciesBack(object? sender, RoutedEventArgs e) => EndSpeciesPicker();

    private void OnSpeciesDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TableRows.Tapped(e) is SpeciesRow)
            UseSelectedSpecies();
    }

    private void UseSelectedSpecies()
    {
        if (ChosenSpecies() is not { } row)
            return;
        EndSpeciesPicker();
        if (row.Id == _session?.Look?.Species)
            return;
        _selected = new Node(NodeKind.Character);
        Apply(s => s.ChangeSpecies(row.Id));
        SetStatus($"Species changed to {row.Name}. Markings it cannot have were removed; see Messages.");
    }

    /// <summary>
    /// The markings that can be added: to the selected layer, or to every layer of the species when
    /// the character or an organ is selected.
    /// </summary>
    private void RefreshMarkingTable()
    {
        var session = _session!;
        var species = session.Content!.Characters.Species[session.Look!.Species];
        var scope = species.Organs.Where(o => o.MarkingGroup != null)
            .SelectMany(o => o.MarkingLayers.Select(layer => (Organ: o, Layer: layer)))
            .Where(p => _selected.Layer == null
                ? _selected.Organ == null || p.Organ.Category == _selected.Organ
                : p.Organ.Category == _selected.Organ && p.Layer == _selected.Layer)
            .ToList();

        var oldRows = _markingRows;
        _markingRows = scope
            .SelectMany(p => session.AvailableMarkings(p.Organ, p.Layer).Select(m => Row(m, p.Organ, p.Layer)))
            .ToList();

        MarkingScope.Text = _selected.Layer != null
            ? $"For {LayerPath(_selected.Organ!, _selected.Layer)}"
            : _selected.Organ != null
                ? $"For every layer of {Words(_selected.Organ)}"
                : $"For every layer of {session.DisplayName(species)}; pick a layer on the left to narrow";
        FilterMarkings();
        // The old rows are out of the table now; the pictures they drew are let go.
        DisposeLater(oldRows.Select(r => r.PictureSource is { IsValueCreated: true } lazy ? lazy.Value : null));
    }

    private MarkingRow Row(MarkingInfo marking, OrganInfo organ, string layer)
    {
        var session = _session!;
        var license = marking.Sprites.Count > 0 ? session.Renderer!.Meta(marking.Sprites[0].Rsi)?.License ?? "" : "";
        return new MarkingRow(
            marking.Id,
            session.MarkingName(marking.Id),
            Words(layer),
            marking.Sprites.Count,
            DescribeColoring(marking),
            marking.SexRestriction ?? "",
            license,
            session.SourceOf("marking", marking.Id) ?? "",
            organ.Category,
            layer)
        {
            PictureSource = new(() => MarkingPicture(organ.Category, layer, marking.Id, 32)),
        };
    }

    private void FilterMarkings()
    {
        var filter = MarkingFilter.Text?.Trim() ?? "";
        var rows = _markingRows.Where(r => filter.Length == 0
            || r.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || r.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || r.Layer.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
        MarkingGrid.ItemsSource = rows;
        ShowMarkingTiles(rows);
    }

    private void OnAddMarking(object? sender, RoutedEventArgs e) => AddSelectedMarking();

    private void OnMarkingDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (TableRows.Tapped(e) is MarkingRow)
            AddSelectedMarking();
    }

    private void AddSelectedMarking()
    {
        if (ChosenMarking() is { } row)
            AddMarkingRow(row);
    }

    private void AddMarkingRow(MarkingRow row)
    {
        _markingChoice = null;
        var session = _session!;
        var organ = session.Content!.Characters.Species[session.Look!.Species].Organs.First(o => o.Category == row.OrganCategory);
        var applied = Applied(session.Look, row.OrganCategory, row.LayerKey);
        var limit = session.LayerLimit(organ, row.LayerKey);
        var counted = session.LimitCount(organ, row.LayerKey);
        if (limit is { } max && counted >= max && max != 1)
        {
            SetStatus(session.SharesLimit(organ)
                ? $"{Words(row.OrganCategory)} already holds {max}; remove one first."
                : $"{Words(row.OrganCategory)} › {row.Layer} already holds {max}; remove one first.");
            return;
        }
        // One-marking layers swap instead of refusing, like the lobby picker.
        // The marking swapped out is the one on this layer, unless the organ's layers share the limit.
        var replacedEntry = limit == 1 && counted == 1
            ? session.SharesLimit(organ) ? session.Look.Markings[row.OrganCategory].Values.SelectMany(l => l).FirstOrDefault() : applied.FirstOrDefault()
            : null;
        var replaced = replacedEntry != null ? session.MarkingName(replacedEntry.Id) : null;
        _selected = new Node(NodeKind.Marking, row.OrganCategory, row.LayerKey, replaced != null ? 0 : applied.Count);
        Apply(s => s.AddMarking(row.OrganCategory, row.LayerKey, row.Id));
        SetStatus(replaced != null
            ? $"Replaced {replaced} with {row.Name} on {Words(row.OrganCategory)} › {row.Layer}."
            : $"Added {row.Name} to {Words(row.OrganCategory)} › {row.Layer}.");
    }

    // How a marking is coloured by default, from its coloring block.
    private static string DescribeColoring(MarkingInfo marking)
    {
        var type = marking.Node.Children.TryGetValue(new YamlScalarNode("coloring"), out var coloring)
            && coloring is YamlMappingNode map
            && map.Children.TryGetValue(new YamlScalarNode("default"), out var def) && def is YamlMappingNode defMap
            && defMap.Children.TryGetValue(new YamlScalarNode("type"), out var typeNode) && !typeNode.Tag.IsEmpty
                ? typeNode.Tag.Value
                : "";
        var text = type switch
        {
            "!type:SkinColoring" or "" => "Skin",
            "!type:EyeColoring" => "Eyes",
            "!type:TattooColoring" => "Darker skin",
            "!type:SimpleColoring" => "Fixed",
            "!type:CategoryColoring" => "Like hair",
            _ => type.Replace("!type:", ""),
        };
        return marking.ForcedColoring ? text + ", forced" : text;
    }
}
