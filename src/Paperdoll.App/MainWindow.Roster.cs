using Avalonia.Interactivity;

namespace Paperdoll.App;

/// <summary>File > Character Roster: the characters in a folder the user chose.</summary>
public partial class MainWindow
{
    private async void OnRoster(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;
        CommitTyping();
        string? open = null;
        IReadOnlyList<string> group = [];
        try
        {
            await new RosterWindow(_session, _settings.RosterFolder, folder =>
            {
                _settings = _settings with { RosterFolder = folder };
                SaveSettings();
            }, path => open = path, paths => group = paths).ShowDialog(this);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not show the roster: {ex.Message}");
            return;
        }
        // Once the roster has closed, as if the files were chosen from File > Open or Group Picture.
        if (open != null)
            await OpenRecentAsync(open);
        else if (group.Count > 0)
            await ShowGroupPictureAsync(group);
    }
}
