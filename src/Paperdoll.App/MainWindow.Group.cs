using Avalonia.Interactivity;

namespace Paperdoll.App;

public partial class MainWindow
{
    private async void OnGroupPicture(object? sender, RoutedEventArgs e) => await ShowGroupPictureAsync([]);

    // The group picture, with these character files added to it once it shows.
    private async Task ShowGroupPictureAsync(IReadOnlyList<string> paths)
    {
        if (_loading || _session?.Content == null)
            return;
        CommitTyping();
        if (_picking)
            EndSpeciesPicker();
        try
        {
            // The open character as the preview shows it, copied: the group picture never changes it.
            var first = _session.Look != null && _session.File != null ? _session.CastFromOpen() : null;
            var window = new GroupPictureWindow(_session, first, _settings.GroupPicture ?? new(), options =>
            {
                _settings = _settings with { GroupPicture = options };
                SaveSettings();
            }, Core.Rooms.RoomCatalog.Load(_roomsFolder));
            if (paths.Count > 0)
                window.Opened += async (_, _) => await window.AddPathsAsync(paths);
            await window.ShowDialog(this);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not make a group picture: {ex.Message}");
        }
    }
}
