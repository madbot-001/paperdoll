using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Paperdoll.App.Preview;
using Paperdoll.Core.Characters;
using Paperdoll.Core.Rendering;

namespace Paperdoll.App;

/// <summary>The species as portraits (the default) or as the table.</summary>
public partial class MainWindow
{
    private List<SpeciesRow> _speciesShown = [];

    // The species chosen, in either view: the table that is not showing keeps no selection of its own.
    private string? _speciesChoice;

    private SpeciesRow? ChosenSpecies() => _speciesShown.FirstOrDefault(r => r.Id == _speciesChoice);

    // Portraits drawn so far, for the fork they were drawn for. Each is drawn when its tile first
    // shows, not all at once, so the picker opens at once however many species there are.
    private readonly Dictionary<string, Bitmap?> _speciesPictures = [];
    private object? _speciesPicturesFor;
    private int _speciesPictureSet;

    /// <summary>Whether the species show as portraits rather than the table.</summary>
    public bool SpeciesAsGrid => SpeciesTiles.IsVisible;

    private void SetUpSpeciesTiles()
    {
        SpeciesTiles.TileWidth = 150;
        SpeciesTiles.TileHeight = 124;
        SpeciesTiles.Build = BuildSpeciesTile;
        SpeciesTiles.NameOf = key => _speciesShown.FirstOrDefault(r => r.Id == key)?.Name ?? key;
        // A click chooses (the table's row follows); a double click uses it, as in the table.
        SpeciesTiles.ActivateOnEnter = true;
        SpeciesTiles.Clicked += key => ChooseSpecies(key);
        SpeciesTiles.Activated += key =>
        {
            if (ChooseSpecies(key))
                UseSelectedSpecies();
        };
        // In the table, its rows choose.
        SpeciesGrid.SelectionChanged += (_, _) =>
        {
            if (SpeciesGrid.IsVisible)
            {
                _speciesChoice = (SpeciesGrid.SelectedItem as SpeciesRow)?.Id;
                UpdateRowActions();
            }
        };
        SetSpeciesView(grid: true);
    }

    private bool ChooseSpecies(string id)
    {
        if (_speciesShown.FirstOrDefault(r => r.Id == id) is not { } row)
            return false;
        _speciesChoice = id;
        UpdateRowActions();
        return true;
    }

    // While the species are being chosen from, the preview shows the character as the one chosen;
    // nothing is changed until it is used. Leaving the choice puts the character's own back.
    private void ShowTrialSpecies()
    {
        if (_session?.Look == null)
            return;
        var wanted = _picking && ChosenSpecies() is { } row && row.Id != _session.Look.Species ? row.Id : null;
        if (wanted == _session.TrialSpecies)
            return;
        _session.TrySpecies(wanted);
        RefreshPreview();
        SetStatus(wanted != null ? $"Previewing as {ChosenSpecies()!.Name}. Nothing is changed until you use it."
            : "The character is shown as its own species again.");
    }

    // The choice is kept for the next start.
    private void OnSpeciesView(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var grid = (sender as Button)?.Tag as string != "List";
        SetSpeciesView(grid);
        if (_settings.SpeciesAsList == grid)
        {
            _settings = _settings with { SpeciesAsList = !grid };
            SaveSettings();
        }
    }

    private void SetSpeciesView(bool grid)
    {
        SpeciesTiles.IsVisible = grid;
        SpeciesGrid.IsVisible = !grid;
        SpeciesGridButton.Classes.Set("on", grid);
        SpeciesListButton.Classes.Set("on", !grid);
        if (!grid)
            SpeciesGrid.SelectedItem = ChosenSpecies();
    }

    private void ShowSpeciesTiles(List<SpeciesRow> rows)
    {
        _speciesShown = rows;
        // Another fork's portraits are let go once its tiles replace the old ones.
        var old = RetireSpeciesPictures();
        SpeciesTiles.SetKeys(rows.Select(r => r.Id), $"{_session?.Content?.Commit}|{_speciesPictureSet}");
        DisposeLater(old);
    }

    // The button says which species it takes, and the tile chosen follows the row.
    private void ShowSpeciesChoice()
    {
        ShowTrialSpecies();
        var row = ChosenSpecies();
        UseSpeciesButton.IsEnabled = row != null;
        UseSpeciesButton.Content = row != null ? $"Use {row.Name}" : "Use this species";
        SpeciesTiles.SelectedKey = row?.Id;
    }

    // Starts a new set of portraits when the fork's content is not the one they were drawn for; returns the old ones.
    private List<Bitmap?> RetireSpeciesPictures()
    {
        if (ReferenceEquals(_speciesPicturesFor, _session?.Content))
            return [];
        var old = _speciesPictures.Values.ToList();
        _speciesPictures.Clear();
        _speciesPicturesFor = _session?.Content;
        _speciesPictureSet++;
        return old;
    }

    private Control BuildSpeciesTile(string id)
    {
        var row = _speciesShown.FirstOrDefault(r => r.Id == id);
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(box);
        // Drawn already, or a moment after the tile shows.
        if (_speciesPictures.TryGetValue(id, out var portrait) && ReferenceEquals(_speciesPicturesFor, _session?.Content))
        {
            if (portrait != null)
                box.Child = Crisp(new Image { Source = portrait, Width = 64, Height = 64 });
        }
        else
            DrawLater(box, () => SpeciesPortrait(id), _ => { });
        if (row == null)
            return stack;
        stack.Children.Add(new TextBlock { Text = row.Name, FontWeight = FontWeight.SemiBold, MaxHeight = 15 });
        stack.Children.Add(new TextBlock { Text = SpeciesSummary(row), Classes = { "hint" }, MaxHeight = 26 });
        ToolTip.SetTip(stack, $"{row.Name}: {SpeciesSummary(row)}. Skin: {(row.SkinRule.Length > 0 ? row.SkinRule : "free")}; {row.Layers} marking layers.");
        return stack;
    }

    // Sexes, ages and size, as plainly as the table has them.
    private static string SpeciesSummary(SpeciesRow row) =>
        $"{row.Sexes.Replace(", ", "/")}, ages {row.Ages}" + (row.Size is "1x" or "" ? "" : $", size {row.Size}");

    // The species as a new character, on floor plates and enlarged in whole steps.
    private Bitmap? SpeciesPortrait(string id)
    {
        var session = _session!;
        DisposeLater(RetireSpeciesPictures());
        if (_speciesPictures.TryGetValue(id, out var cached))
            return cached;
        Bitmap? portrait = null;
        try
        {
            var catalog = session.Content!.Characters;
            var species = catalog.Species[id];
            var look = LookDefaults.Create(catalog, id, species.Sexes[0], catalog.DefaultSkin(species), Rgba.Parse("#000000"));
            using var sprite = session.Renderer!.Render(look);
            using var canvas = FloorCanvas.Compose(64, 64, 2, sprite, Core.Profiles.CharacterSize.DefaultScale(session.Fork!, species));
            portrait = FloorCanvas.ToAvalonia(canvas);
        }
        catch (Exception)
        {
            // A species that cannot be drawn simply has no portrait.
        }
        return _speciesPictures[id] = portrait;
    }
}
