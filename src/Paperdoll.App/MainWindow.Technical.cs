using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Paperdoll.App;

/// <summary>View > Technical details: the ids, file paths and other details for modders, hidden unless asked for.</summary>
public partial class MainWindow
{
    private readonly MenuItem _technicalItem = new() { Header = "Technical _details", ToggleType = MenuItemToggleType.CheckBox };
    private readonly MenuItem _sourceItem = new() { Header = "_Source" };

    /// <summary>Whether ids, file paths and the Source tab are shown. Changing it redraws the window at once.</summary>
    public bool ShowTechnicalDetails
    {
        get => _settings.ShowTechnicalDetails;
        set
        {
            if (value == _settings.ShowTechnicalDetails)
                return;
            CommitTyping();
            _settings = _settings with { ShowTechnicalDetails = value };
            SaveSettings();
            ApplyTechnicalDetails();
        }
    }

    private void SetUpTechnicalDetails()
    {
        _technicalItem.PropertyChanged += (_, e) =>
        {
            if (e.Property == MenuItem.IsCheckedProperty && _technicalItem.IsChecked != ShowTechnicalDetails)
                ShowTechnicalDetails = _technicalItem.IsChecked;
        };
        // Source is a tab with technical details on; without them this opens it, turning them on.
        _sourceItem.Click += (_, _) =>
        {
            ShowTechnicalDetails = true;
            ShowTab(EditorTab.Source);
        };
        ApplyTechnicalColumns();
    }

    // Puts the technical toggle at the end of the View menu, with Source before it while that tab is hidden.
    private void AddTechnicalMenuItems(HashSet<char> accessKeys)
    {
        if (!ShowTechnicalDetails)
        {
            _sourceItem.Header = AccessKey("Source", accessKeys);
            ViewMenu.Items.Add(_sourceItem);
        }
        ViewMenu.Items.Add(new Separator());
        _technicalItem.Header = AccessKey("Technical details", accessKeys);
        ViewMenu.Items.Add(_technicalItem);
    }

    // The first letter of the title no other item has taken is the access key.
    private static string AccessKey(string title, HashSet<char> accessKeys)
    {
        var key = title.ToList().FindIndex(c => char.IsLetter(c) && accessKeys.Add(char.ToUpperInvariant(c)));
        return key < 0 ? title : title.Insert(key, "_");
    }

    // Shows the choice in the menu, without applying it again; used after the settings are read.
    private void ShowTechnicalChoice()
    {
        _technicalItem.IsChecked = ShowTechnicalDetails;
        ApplyTechnicalColumns();
        if (_session?.Look != null)
            RefreshAll();
    }

    private void ApplyTechnicalDetails()
    {
        _technicalItem.IsChecked = ShowTechnicalDetails;
        ApplyTechnicalColumns();
        if (_session?.Look != null)
            RefreshAll();
    }

    private void ApplyTechnicalColumns()
    {
        var show = ShowTechnicalDetails;
        TechnicalColumns.Apply(SpeciesGrid, show, "Skin rule", "Marking layers", "Id", "Defined in");
        TechnicalColumns.Apply(MarkingGrid, show, "Licence", "Id", "Defined in");
        TechnicalColumns.Apply(JobGrid, show, "Id");
        TechnicalColumns.Apply(TraitGrid, show, "Id", "Defined in");
        TechnicalColumns.Apply(WardrobeGrid, show, "Id");
        ShowWardrobeColumns();
        TechnicalColumns.Apply(GearGrid, show, "Id");
    }
}
